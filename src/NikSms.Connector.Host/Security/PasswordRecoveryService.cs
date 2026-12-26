using System.Security.Cryptography;
using System.Text;
using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Security;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.Validation;

namespace NikSms.Connector.Host.Security;

public sealed record RecoveryOptionsResult(
    bool FileRecoveryAvailable,
    bool OtpAvailable,
    string? MaskedPhone);

public sealed record RecoveryRequestResult(
    bool Success,
    string Method,
    string? RecoveryFilePath,
    string? MaskedPhone,
    int ExpiresInSeconds,
    string? ErrorMessage);

public sealed record RecoveryConfirmResult(
    bool Success,
    string? ErrorMessage,
    bool IsInvalidCode = false);

public sealed class PasswordRecoveryService(
    string dataDirectory,
    IConfigStore configStore,
    ISecretProtector secretProtector,
    INikSmsApiClient apiClient,
    AdminSessionService sessionService,
    ILogger<PasswordRecoveryService> logger,
    TimeProvider? timeProvider = null)
{
    public const string MethodFile = "file";
    public const string MethodOtp = "otp";
    public const string RecoveryFileName = "recovery-code.txt";

    private const int MaxVerifyAttempts = 5;
    private static readonly TimeSpan FileCodeLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan OtpCodeLifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RequestCooldown = TimeSpan.FromSeconds(60);

    private sealed class ActiveChallenge
    {
        public required byte[] CodeHash { get; init; }
        public required DateTimeOffset CreatedAtUtc { get; init; }
        public required DateTimeOffset ExpiresAtUtc { get; init; }
        public int FailedAttempts;
    }

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, ActiveChallenge> _challenges = new(StringComparer.OrdinalIgnoreCase);

    public string RecoveryFilePath => Path.Combine(dataDirectory, RecoveryFileName);

    public async Task<RecoveryOptionsResult> GetOptionsAsync(CancellationToken ct = default)
    {
        var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
        var hasApiKey = !string.IsNullOrWhiteSpace(secretProtector.Unprotect(cfg.NikSms.EncryptedApiKey));
        var hasValidPhone = PhoneNumberValidator.TryNormalizeIranMobile(cfg.AdminUsername, out var normalizedPhone);

        var otpAvailable = hasApiKey && hasValidPhone;
        return new RecoveryOptionsResult(
            FileRecoveryAvailable: true,
            OtpAvailable: otpAvailable,
            MaskedPhone: otpAvailable ? MaskPhone(normalizedPhone) : null);
    }

    public async Task<RecoveryRequestResult> RequestCodeAsync(string method, CancellationToken ct = default)
    {
        var normalizedMethod = NormalizeMethod(method);
        if (normalizedMethod is null)
        {
            return new RecoveryRequestResult(false, method, null, null, 0, "Unsupported recovery method.");
        }

        var now = _timeProvider.GetUtcNow();
        lock (_lock)
        {
            if (_challenges.TryGetValue(normalizedMethod, out var existing) &&
                existing.CreatedAtUtc.Add(RequestCooldown) > now)
            {
                var waitSec = Math.Max(1, (int)Math.Ceiling((existing.CreatedAtUtc.Add(RequestCooldown) - now).TotalSeconds));
                return new RecoveryRequestResult(
                    false,
                    normalizedMethod,
                    null,
                    null,
                    0,
                    $"Please wait {waitSec} seconds before requesting a new code.");
            }
        }

        if (normalizedMethod == MethodFile)
        {
            var code = GenerateAlphanumericCode(10);
            var expiresAt = now.Add(FileCodeLifetime);
            Directory.CreateDirectory(dataDirectory);

            var content = string.Join(Environment.NewLine, [
                "NikSms Connector Admin Password Recovery Code",
                $"Code: {code}",
                $"Created (UTC): {now:yyyy-MM-dd HH:mm:ss}",
                $"Expires (UTC): {expiresAt:yyyy-MM-dd HH:mm:ss}",
                "This file is deleted automatically after successful reset."
            ]) + Environment.NewLine;

            await File.WriteAllTextAsync(RecoveryFilePath, content, new UTF8Encoding(false), ct).ConfigureAwait(false);

            lock (_lock)
            {
                _challenges[MethodFile] = new ActiveChallenge
                {
                    CodeHash = HashCode(code),
                    CreatedAtUtc = now,
                    ExpiresAtUtc = expiresAt
                };
            }

            logger.LogWarning("Admin password recovery code generated at {RecoveryFilePath}", RecoveryFilePath);
            return new RecoveryRequestResult(
                true,
                MethodFile,
                RecoveryFilePath,
                null,
                (int)FileCodeLifetime.TotalSeconds,
                null);
        }

        // OTP method: strictly requires API key configured and a valid Iranian mobile stored as AdminUsername.
        var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
        var apiKey = secretProtector.Unprotect(cfg.NikSms.EncryptedApiKey);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new RecoveryRequestResult(false, MethodOtp, null, null, 0, "SMS recovery is not available because API token is not configured.");
        }

        if (!PhoneNumberValidator.TryNormalizeIranMobile(cfg.AdminUsername, out var targetPhone))
        {
            return new RecoveryRequestResult(false, MethodOtp, null, null, 0, "SMS recovery is not available because no valid mobile username is configured.");
        }

        var otpCode = GenerateNumericOtp(6);
        var otpExpiresAt = now.Add(OtpCodeLifetime);
        var sender = SenderNumberResolver.Resolve(null, cfg.NikSms);
        var messageText = $"کد بازیابی رمز عبور پنل نیک‌اس‌ام‌اس کانکتور: {otpCode}";

        var apiResult = await apiClient.SendOtpAsync(
            cfg.NikSms.ApiBaseUrl,
            new SingleSendRequest
            {
                ApiKey = apiKey,
                SenderNumber = sender,
                Phone = targetPhone,
                MessageId = Guid.NewGuid().ToString("D"),
                Message = messageText
            },
            ct).ConfigureAwait(false);

        if (!apiResult.IsSuccess)
        {
            logger.LogWarning("Failed to send admin password recovery OTP to {MaskedPhone}: {Error}", MaskPhone(targetPhone), apiResult.ErrorMessage);
            return new RecoveryRequestResult(
                false,
                MethodOtp,
                null,
                MaskPhone(targetPhone),
                0,
                apiResult.ErrorMessage ?? "Failed to send OTP SMS.");
        }

        lock (_lock)
        {
            _challenges[MethodOtp] = new ActiveChallenge
            {
                CodeHash = HashCode(otpCode),
                CreatedAtUtc = now,
                ExpiresAtUtc = otpExpiresAt
            };
        }

        logger.LogWarning("Admin password recovery OTP sent to {MaskedPhone}", MaskPhone(targetPhone));
        return new RecoveryRequestResult(
            true,
            MethodOtp,
            null,
            MaskPhone(targetPhone),
            (int)OtpCodeLifetime.TotalSeconds,
            null);
    }

    public async Task<RecoveryConfirmResult> ConfirmResetAsync(
        string method,
        string code,
        string newPassword,
        CancellationToken ct = default)
    {
        var normalizedMethod = NormalizeMethod(method);
        if (normalizedMethod is null)
            return new RecoveryConfirmResult(false, "Unsupported recovery method.");

        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 6)
            return new RecoveryConfirmResult(false, "New password must be at least 6 characters.");

        if (string.IsNullOrWhiteSpace(code))
            return new RecoveryConfirmResult(false, "Recovery code is required.", IsInvalidCode: true);

        var candidateHash = HashCode(code.Trim());
        var now = _timeProvider.GetUtcNow();

        lock (_lock)
        {
            if (!_challenges.TryGetValue(normalizedMethod, out var challenge))
                return new RecoveryConfirmResult(false, "No active recovery code found. Please request a new code.", IsInvalidCode: true);

            if (challenge.ExpiresAtUtc <= now)
            {
                _challenges.Remove(normalizedMethod);
                if (normalizedMethod == MethodFile)
                    TryDeleteRecoveryFile();
                return new RecoveryConfirmResult(false, "Recovery code has expired. Please request a new code.", IsInvalidCode: true);
            }

            if (!CryptographicOperations.FixedTimeEquals(candidateHash, challenge.CodeHash))
            {
                challenge.FailedAttempts++;
                if (challenge.FailedAttempts >= MaxVerifyAttempts)
                {
                    _challenges.Remove(normalizedMethod);
                    if (normalizedMethod == MethodFile)
                        TryDeleteRecoveryFile();
                    return new RecoveryConfirmResult(false, "Too many invalid attempts. Please request a new code.", IsInvalidCode: true);
                }

                return new RecoveryConfirmResult(false, "Invalid recovery code.", IsInvalidCode: true);
            }

            _challenges.Remove(normalizedMethod);
        }

        await configStore.UpdateAsync(c =>
        {
            c.AdminPasswordHash = PasswordHasher.Hash(newPassword);
            return c;
        }, ct).ConfigureAwait(false);

        sessionService.RevokeAllSessions();
        if (normalizedMethod == MethodFile)
            TryDeleteRecoveryFile();

        logger.LogWarning("Admin password was reset using {Method} recovery method.", normalizedMethod);
        return new RecoveryConfirmResult(true, null);
    }

    public static string MaskPhone(string phone)
    {
        if (string.IsNullOrWhiteSpace(phone) || phone.Length < 7)
            return "****";
        return $"{phone[..4]}****{phone[^3..]}";
    }

    private static string? NormalizeMethod(string? method) =>
        method?.Trim().ToLowerInvariant() switch
        {
            MethodFile => MethodFile,
            MethodOtp => MethodOtp,
            _ => null
        };

    private static byte[] HashCode(string code) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant()));

    private static string GenerateAlphanumericCode(int length)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var chars = new char[length];
        for (var i = 0; i < length; i++)
        {
            chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }
        return new string(chars);
    }

    private static string GenerateNumericOtp(int digits)
    {
        var max = (int)Math.Pow(10, digits);
        var min = max / 10;
        return RandomNumberGenerator.GetInt32(min, max).ToString();
    }

    private void TryDeleteRecoveryFile()
    {
        try
        {
            if (File.Exists(RecoveryFilePath))
                File.Delete(RecoveryFilePath);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not delete recovery file at {RecoveryFilePath}", RecoveryFilePath);
        }
    }
}
