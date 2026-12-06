using System.Security.Cryptography;
using System.Text;

namespace NikSms.Connector.Core.Security;

/// <summary>
/// Encrypts secrets locally using AES-256-GCM with an <c>enc:v1:</c> envelope.
/// </summary>
public sealed class AesGcmSecretProtector : ISecretProtector
{
    public const string Prefix = "enc:v1:";
    public const string MasterKeyEnvVar = "NIKSMS_CONNECTOR_MASTER_KEY";
    private const int KeySizeBytes = 32;
    private const int NonceSizeBytes = 12;
    private const int TagSizeBytes = 16;

    private readonly byte[] _key;

    public AesGcmSecretProtector(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        _key = LoadOrCreateMasterKey(dataDirectory);
    }

    internal AesGcmSecretProtector(byte[] masterKey)
    {
        if (masterKey is null || masterKey.Length != KeySizeBytes)
            throw new ArgumentException($"Master key must be exactly {KeySizeBytes} bytes.", nameof(masterKey));

        _key = (byte[])masterKey.Clone();
    }

    public string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext))
            return string.Empty;

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var payload = new byte[NonceSizeBytes + TagSizeBytes + plainBytes.Length];

        var nonce = payload.AsSpan(0, NonceSizeBytes);
        var tag = payload.AsSpan(NonceSizeBytes, TagSizeBytes);
        var ciphertext = payload.AsSpan(NonceSizeBytes + TagSizeBytes);

        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_key, TagSizeBytes);
        aes.Encrypt(nonce, plainBytes, ciphertext, tag);

        return Prefix + Convert.ToBase64String(payload);
    }

    public string Unprotect(string protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue))
            return string.Empty;

        if (!protectedValue.StartsWith(Prefix, StringComparison.Ordinal))
            throw new CryptographicException("Protected secret is missing the expected enc:v1: prefix.");

        byte[] payload;
        try
        {
            payload = Convert.FromBase64String(protectedValue[Prefix.Length..]);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("Protected secret payload is not valid Base64.", ex);
        }

        if (payload.Length < NonceSizeBytes + TagSizeBytes)
            throw new CryptographicException("Protected secret payload is truncated.");

        var nonce = payload.AsSpan(0, NonceSizeBytes);
        var tag = payload.AsSpan(NonceSizeBytes, TagSizeBytes);
        var ciphertext = payload.AsSpan(NonceSizeBytes + TagSizeBytes);
        var plainBytes = new byte[ciphertext.Length];

        using var aes = new AesGcm(_key, TagSizeBytes);
        aes.Decrypt(nonce, ciphertext, tag, plainBytes);

        return Encoding.UTF8.GetString(plainBytes);
    }

    private static byte[] LoadOrCreateMasterKey(string dataDirectory)
    {
        var envKey = Environment.GetEnvironmentVariable(MasterKeyEnvVar);
        if (!string.IsNullOrWhiteSpace(envKey))
        {
            byte[] decoded;
            try
            {
                decoded = Convert.FromBase64String(envKey.Trim());
            }
            catch (FormatException ex)
            {
                throw new InvalidOperationException($"{MasterKeyEnvVar} is not valid Base64.", ex);
            }

            if (decoded.Length != KeySizeBytes)
                throw new InvalidOperationException($"{MasterKeyEnvVar} must decode to {KeySizeBytes} bytes (256-bit).");

            return decoded;
        }

        Directory.CreateDirectory(dataDirectory);
        var keyPath = Path.Combine(dataDirectory, "master.key");
        if (File.Exists(keyPath))
        {
            var raw = File.ReadAllText(keyPath, Encoding.UTF8).Trim();
            var existing = Convert.FromBase64String(raw);
            if (existing.Length != KeySizeBytes)
                throw new InvalidOperationException($"Existing master key at '{keyPath}' has invalid length.");
            return existing;
        }

        var generated = RandomNumberGenerator.GetBytes(KeySizeBytes);
        var tempPath = keyPath + ".tmp";
        File.WriteAllText(tempPath, Convert.ToBase64String(generated), Encoding.UTF8);

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        try
        {
            File.Move(tempPath, keyPath, overwrite: false);
            return generated;
        }
        catch (IOException) when (File.Exists(keyPath))
        {
            File.Delete(tempPath);
            var existing = Convert.FromBase64String(File.ReadAllText(keyPath, Encoding.UTF8).Trim());
            return existing;
        }
    }
}
