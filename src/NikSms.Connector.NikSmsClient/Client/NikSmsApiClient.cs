using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using NikSms.Connector.Core.Logging;
using NikSms.Connector.NikSmsClient.Abstractions;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.RateLimiting;

namespace NikSms.Connector.NikSmsClient.Client;

public sealed class NikSmsApiClient(HttpClient httpClient, IAdaptiveRateLimiter? rateLimiter = null) : INikSmsApiClient
{
    private const string ApiPrefix = "api/v1/web-service";

    private static readonly JsonSerializerOptions RequestJsonOptions = new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private static readonly JsonSerializerOptions ResponseJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
    private readonly IAdaptiveRateLimiter? _rateLimiter = rateLimiter;

    public Task<NikSmsApiResult<NikSmsSendResult>> SendSingleAsync(
        string baseUrl,
        SingleSendRequest request,
        CancellationToken cancellationToken = default) =>
        SendSmsCoreAsync(baseUrl, "sms/send/single", NikSmsRateCategory.Single, request, cancellationToken);

    public Task<NikSmsApiResult<NikSmsSendResult>> SendOtpAsync(
        string baseUrl,
        SingleSendRequest request,
        CancellationToken cancellationToken = default) =>
        SendSmsCoreAsync(baseUrl, "sms/send/otp", NikSmsRateCategory.Otp, request, cancellationToken);

    public Task<NikSmsApiResult<NikSmsSendResult>> SendGroupAsync(
        string baseUrl,
        GroupSendRequest request,
        CancellationToken cancellationToken = default) =>
        SendSmsCoreAsync(baseUrl, "sms/send/group", NikSmsRateCategory.Group, request, cancellationToken);

    public Task<NikSmsApiResult<NikSmsSendResult>> SendPtpAsync(
        string baseUrl,
        PtpSendRequest request,
        CancellationToken cancellationToken = default) =>
        SendSmsCoreAsync(baseUrl, "sms/send/ptp", NikSmsRateCategory.Ptp, request, cancellationToken);

    public async Task<NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>> GetSmsStatusAsync(
        string baseUrl,
        SmsStatusBatchRequest request,
        CancellationToken cancellationToken = default)
    {
        var raw = await PostAsync<SmsStatusBatchRequest, WireStatusResponse>(
            baseUrl, "sms/status/niksms", NikSmsRateCategory.Inquiry, request, cancellationToken).ConfigureAwait(false);

        if (raw.IsFailed)
            return raw.ToErrorResult<IReadOnlyList<NikSmsStatusItem>>();

        var op = raw.Envelope!;
        if (!op.IsSuccess)
        {
            return new NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>
            {
                Outcome = NikSmsOutcomeKind.TransientError,
                HttpStatusCode = raw.HttpStatusCode,
                ErrorCode = op.ErrorCode,
                ErrorMessage = SecretRedactor.Redact(op.Message),
                RateLimitLimit = raw.RateLimitLimit,
                RetryAfterSeconds = raw.RetryAfterSeconds
            };
        }

        IReadOnlyList<NikSmsStatusItem> items = op.Data?.Result ?? [];
        return new NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>
        {
            Outcome = NikSmsOutcomeKind.Success,
            HttpStatusCode = raw.HttpStatusCode,
            Data = items,
            RateLimitLimit = raw.RateLimitLimit
        };
    }

    public Task<NikSmsApiResult<NikSmsCreditInfo>> GetCreditAsync(
        string baseUrl,
        string apiKey,
        CancellationToken cancellationToken = default) =>
        PostDirectEnvelopeAsync<WirePanelRequest, NikSmsCreditInfo>(
            baseUrl,
            "panel/credit",
            NikSmsRateCategory.Inquiry,
            new WirePanelRequest(apiKey),
            cancellationToken);

    public Task<NikSmsApiResult<NikSmsExpireDateInfo>> GetPanelExpireDateAsync(
        string baseUrl,
        string apiKey,
        CancellationToken cancellationToken = default) =>
        PostDirectEnvelopeAsync<WirePanelRequest, NikSmsExpireDateInfo>(
            baseUrl,
            "panel/expire-date",
            NikSmsRateCategory.Inquiry,
            new WirePanelRequest(apiKey),
            cancellationToken);

    private async Task<NikSmsApiResult<NikSmsSendResult>> SendSmsCoreAsync<TRequest>(
        string baseUrl,
        string route,
        NikSmsRateCategory category,
        TRequest request,
        CancellationToken cancellationToken)
    {
        var raw = await PostAsync<TRequest, WireSendResponse>(
            baseUrl, route, category, request, cancellationToken).ConfigureAwait(false);

        if (raw.IsFailed)
            return raw.ToErrorResult<NikSmsSendResult>();

        var envelope = raw.Envelope!;
        var dto = envelope.Data?.Result;

        if (dto is null)
        {
            return new NikSmsApiResult<NikSmsSendResult>
            {
                Outcome = envelope.IsSuccess ? NikSmsOutcomeKind.TransientError : NikSmsOutcomeKind.MessageRejected,
                HttpStatusCode = raw.HttpStatusCode,
                ErrorCode = envelope.ErrorCode,
                ErrorMessage = SecretRedactor.Redact(envelope.Message),
                RateLimitLimit = raw.RateLimitLimit,
                RetryAfterSeconds = raw.RetryAfterSeconds
            };
        }

        var sendResult = new NikSmsSendResult(
            dto.Status,
            dto.Message ?? envelope.Message ?? string.Empty,
            dto.OperationId ?? string.Empty,
            dto.MessageIds ?? []);

        var outcome = ClassifySendOutcome(envelope.IsSuccess, dto.Status);
        return new NikSmsApiResult<NikSmsSendResult>
        {
            Outcome = outcome,
            HttpStatusCode = raw.HttpStatusCode,
            Data = sendResult,
            MessageStatus = dto.Status,
            ErrorCode = outcome == NikSmsOutcomeKind.Success ? null : dto.Status.ToString(),
            ErrorMessage = outcome == NikSmsOutcomeKind.Success ? null : SecretRedactor.Redact(sendResult.Message),
            RateLimitLimit = raw.RateLimitLimit,
            RetryAfterSeconds = raw.RetryAfterSeconds
        };
    }

    private async Task<NikSmsApiResult<TData>> PostDirectEnvelopeAsync<TRequest, TData>(
        string baseUrl,
        string route,
        NikSmsRateCategory category,
        TRequest request,
        CancellationToken cancellationToken)
    {
        var raw = await PostAsync<TRequest, TData>(baseUrl, route, category, request, cancellationToken).ConfigureAwait(false);
        if (raw.IsFailed)
            return raw.ToErrorResult<TData>();

        var envelope = raw.Envelope!;
        if (!envelope.IsSuccess || envelope.Data is null)
        {
            return new NikSmsApiResult<TData>
            {
                Outcome = NikSmsOutcomeKind.TransientError,
                HttpStatusCode = raw.HttpStatusCode,
                ErrorCode = envelope.ErrorCode,
                ErrorMessage = SecretRedactor.Redact(envelope.Message),
                RateLimitLimit = raw.RateLimitLimit,
                RetryAfterSeconds = raw.RetryAfterSeconds
            };
        }

        return new NikSmsApiResult<TData>
        {
            Outcome = NikSmsOutcomeKind.Success,
            HttpStatusCode = raw.HttpStatusCode,
            Data = envelope.Data,
            RateLimitLimit = raw.RateLimitLimit
        };
    }

    private async Task<RawCallResult<TData>> PostAsync<TRequest, TData>(
        string baseUrl,
        string route,
        NikSmsRateCategory category,
        TRequest request,
        CancellationToken cancellationToken)
    {
        var uri = BuildEndpointUri(baseUrl, route);

        if (_rateLimiter is not null)
            await _rateLimiter.AcquireAsync(category, cancellationToken).ConfigureAwait(false);

        try
        {
            using var response = await _httpClient.PostAsJsonAsync(uri, request, RequestJsonOptions, cancellationToken)
                .ConfigureAwait(false);

            var statusCode = (int)response.StatusCode;
            var limit = ParseIntHeader(response, "X-RateLimit-Limit");
            var retryAfter = ParseIntHeader(response, "Retry-After");
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var effectiveRetryAfter = retryAfter is > 0 ? retryAfter.Value : 1;
                _rateLimiter?.ApplyServerFeedback(category, limit, effectiveRetryAfter);

                var auth = TryDeserialize<WireOperationResult<WireAuthResult>>(body);
                return RawCallResult<TData>.Failed(
                    NikSmsOutcomeKind.RateLimited,
                    statusCode,
                    auth?.Data?.BlockType ?? NikSmsBlockType.RateLimitExceeded,
                    auth?.ErrorCode ?? "RATE_LIMIT_EXCEEDED",
                    auth?.Data?.Message ?? auth?.Message ?? "Rate limit exceeded.",
                    limit,
                    effectiveRetryAfter);
            }

            if (limit is > 0)
            {
                _rateLimiter?.ApplyServerFeedback(category, limit, null);
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                var auth = TryDeserialize<WireOperationResult<WireAuthResult>>(body);
                return RawCallResult<TData>.Failed(
                    NikSmsOutcomeKind.AccountBlocked,
                    statusCode,
                    auth?.Data?.BlockType ?? NikSmsBlockType.AuthenticateError,
                    auth?.ErrorCode ?? "NOT_AUTHORIZED",
                    auth?.Data?.Message ?? auth?.Message ?? "Unauthorized NikSms API request.",
                    limit,
                    retryAfter);
            }

            if (!response.IsSuccessStatusCode)
            {
                var kind = statusCode >= 500 || statusCode == 408
                    ? NikSmsOutcomeKind.TransientError
                    : NikSmsOutcomeKind.MessageRejected;
                var errEnvelope = TryDeserialize<WireOperationResult<object>>(body);
                return RawCallResult<TData>.Failed(
                    kind,
                    statusCode,
                    NikSmsBlockType.None,
                    errEnvelope?.ErrorCode ?? $"HTTP_{statusCode}",
                    errEnvelope?.Message ?? $"HTTP {statusCode} from NikSms API.",
                    limit,
                    retryAfter);
            }

            var envelope = TryDeserialize<WireOperationResult<TData>>(body);
            if (envelope is null)
            {
                return RawCallResult<TData>.Failed(
                    NikSmsOutcomeKind.TransientError,
                    statusCode,
                    NikSmsBlockType.None,
                    "INVALID_JSON",
                    "Empty or malformed JSON response from NikSms API.",
                    limit,
                    retryAfter);
            }

            return RawCallResult<TData>.Success(statusCode, envelope, limit);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return RawCallResult<TData>.Failed(
                NikSmsOutcomeKind.TransientError,
                0,
                NikSmsBlockType.None,
                "NETWORK_ERROR",
                SecretRedactor.Redact(ex.Message),
                null,
                null);
        }
    }

    private static NikSmsOutcomeKind ClassifySendOutcome(bool isSuccess, NikSmsMessageStatus status)
    {
        if (isSuccess && status == NikSmsMessageStatus.Successful)
            return NikSmsOutcomeKind.Success;

        return status switch
        {
            NikSmsMessageStatus.Successful => NikSmsOutcomeKind.Success,
            NikSmsMessageStatus.HavePendingFilter => NikSmsOutcomeKind.PendingFilter,
            NikSmsMessageStatus.FailedToCheck or NikSmsMessageStatus.SiteUpdating or NikSmsMessageStatus.UnknownError => NikSmsOutcomeKind.TransientError,
            NikSmsMessageStatus.InsufficientCredit
                or NikSmsMessageStatus.PanelExpired
                or NikSmsMessageStatus.PanelIsBlocked
                or NikSmsMessageStatus.UserIsWaitForApprove
                or NikSmsMessageStatus.UserApiBlocked
                or NikSmsMessageStatus.InvalidUserNameOrPass => NikSmsOutcomeKind.AccountBlocked,
            _ => NikSmsOutcomeKind.MessageRejected
        };
    }

    private static Uri BuildEndpointUri(string baseUrl, string route)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        var trimmed = baseUrl.TrimEnd('/');
        if (!Uri.TryCreate($"{trimmed}/{ApiPrefix}/{route}", UriKind.Absolute, out var uri))
            throw new ArgumentException($"Invalid NikSms base URL: '{baseUrl}'.", nameof(baseUrl));
        return uri;
    }

    private static int? ParseIntHeader(HttpResponseMessage response, string name)
    {
        if (response.Headers.TryGetValues(name, out var values))
        {
            foreach (var v in values)
            {
                if (int.TryParse(v.Trim(), out var parsed))
                    return parsed;
            }
        }
        return null;
    }

    private static T? TryDeserialize<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return default;

        try
        {
            return JsonSerializer.Deserialize<T>(json, ResponseJsonOptions);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private sealed record WirePanelRequest(string ApiKey, string ServiceType = NikSmsApiDefaults.ServiceType);

    private sealed record WireOperationResult<T>
    {
        public bool IsSuccess { get; init; }
        public string Message { get; init; } = string.Empty;
        public T? Data { get; init; }
        public string? ErrorCode { get; init; }
    }

    private sealed record WireAuthResult
    {
        public bool HaveAccess { get; init; }
        public NikSmsBlockType BlockType { get; init; }
        public string? Message { get; init; }
    }

    private sealed record WireSendResponse
    {
        public WireSendResult? Result { get; init; }
    }

    private sealed record WireSendResult
    {
        public NikSmsMessageStatus Status { get; init; }
        public string? Message { get; init; }
        public string? OperationId { get; init; }
        public string[]? MessageIds { get; init; }
    }

    private sealed record WireStatusResponse
    {
        public NikSmsStatusItem[]? Result { get; init; }
    }

    private sealed class RawCallResult<T>
    {
        public bool IsFailed { get; private init; }
        public int HttpStatusCode { get; private init; }
        public WireOperationResult<T>? Envelope { get; private init; }
        public NikSmsOutcomeKind ErrorOutcome { get; private init; }
        public NikSmsBlockType BlockType { get; private init; }
        public string? ErrorCode { get; private init; }
        public string? ErrorMessage { get; private init; }
        public int? RateLimitLimit { get; private init; }
        public int? RetryAfterSeconds { get; private init; }

        public static RawCallResult<T> Success(int statusCode, WireOperationResult<T> envelope, int? rateLimitLimit) => new()
        {
            IsFailed = false,
            HttpStatusCode = statusCode,
            Envelope = envelope,
            RateLimitLimit = rateLimitLimit
        };

        public static RawCallResult<T> Failed(
            NikSmsOutcomeKind outcome,
            int statusCode,
            NikSmsBlockType blockType,
            string? errorCode,
            string? errorMessage,
            int? rateLimitLimit,
            int? retryAfterSeconds) => new()
        {
            IsFailed = true,
            HttpStatusCode = statusCode,
            ErrorOutcome = outcome,
            BlockType = blockType,
            ErrorCode = errorCode,
            ErrorMessage = SecretRedactor.Redact(errorMessage),
            RateLimitLimit = rateLimitLimit,
            RetryAfterSeconds = retryAfterSeconds
        };

        public NikSmsApiResult<TTarget> ToErrorResult<TTarget>() => new()
        {
            Outcome = ErrorOutcome,
            HttpStatusCode = HttpStatusCode,
            BlockType = BlockType,
            ErrorCode = ErrorCode,
            ErrorMessage = ErrorMessage,
            RateLimitLimit = RateLimitLimit,
            RetryAfterSeconds = RetryAfterSeconds
        };
    }
}
