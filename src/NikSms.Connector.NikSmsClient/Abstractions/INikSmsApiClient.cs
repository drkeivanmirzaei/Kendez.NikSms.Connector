using NikSms.Connector.NikSmsClient.Models;

namespace NikSms.Connector.NikSmsClient.Abstractions;

public interface INikSmsApiClient
{
    Task<NikSmsApiResult<NikSmsSendResult>> SendSingleAsync(
        string baseUrl,
        SingleSendRequest request,
        CancellationToken cancellationToken = default);

    Task<NikSmsApiResult<NikSmsSendResult>> SendOtpAsync(
        string baseUrl,
        SingleSendRequest request,
        CancellationToken cancellationToken = default);

    Task<NikSmsApiResult<NikSmsSendResult>> SendGroupAsync(
        string baseUrl,
        GroupSendRequest request,
        CancellationToken cancellationToken = default);

    Task<NikSmsApiResult<NikSmsSendResult>> SendPtpAsync(
        string baseUrl,
        PtpSendRequest request,
        CancellationToken cancellationToken = default);

    Task<NikSmsApiResult<IReadOnlyList<NikSmsStatusItem>>> GetSmsStatusAsync(
        string baseUrl,
        SmsStatusBatchRequest request,
        CancellationToken cancellationToken = default);

    Task<NikSmsApiResult<NikSmsCreditInfo>> GetCreditAsync(
        string baseUrl,
        string apiKey,
        CancellationToken cancellationToken = default);

    Task<NikSmsApiResult<NikSmsExpireDateInfo>> GetPanelExpireDateAsync(
        string baseUrl,
        string apiKey,
        CancellationToken cancellationToken = default);
}
