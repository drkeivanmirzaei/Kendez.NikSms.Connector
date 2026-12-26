using System.Net;
using System.Text;
using NikSms.Connector.Core.Models;
using NikSms.Connector.NikSmsClient.Client;
using NikSms.Connector.NikSmsClient.Models;
using NikSms.Connector.NikSmsClient.RateLimiting;

namespace NikSms.Connector.Tests;

public sealed class NikSmsApiClientTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }
        public string LastBody { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastBody = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return responder(request, LastBody);
        }
    }

    private const string BaseUrl = "https://webservice.niksms.com";

    [Fact]
    public async Task SendMethods_SerializeProperlyAndParseOperationResult()
    {
        var handler = new StubHandler((req, _) => JsonResponse(HttpStatusCode.OK, """
            {"isSuccess":true,"message":"","data":{"result":{"status":1,"message":"","operationId":"op-123","messageIds":["id-1","id-2"]}}}
            """));
        var client = new NikSmsApiClient(new HttpClient(handler));

        var single = await client.SendSingleAsync(BaseUrl, new SingleSendRequest
        {
            ApiKey = "test-key",
            Phone = "09120000001",
            Message = "hello",
            MessageId = "id-1",
            SenderNumber = null
        });
        Assert.True(single.IsSuccess);
        Assert.Equal("/api/v1/web-service/sms/send/single", handler.LastUri!.AbsolutePath);
        Assert.DoesNotContain("SenderNumber", handler.LastBody, StringComparison.Ordinal);
        Assert.Contains("\"ServiceType\":\"NiksmsConnector\"", handler.LastBody, StringComparison.Ordinal);
        Assert.Equal("op-123", single.Data!.OperationId);

        var otp = await client.SendOtpAsync(BaseUrl, new SingleSendRequest { ApiKey = "k", Phone = "09120000001", Message = "1234" });
        Assert.True(otp.IsSuccess);
        Assert.Equal("/api/v1/web-service/sms/send/otp", handler.LastUri!.AbsolutePath);
        Assert.Contains("\"ServiceType\":\"NiksmsConnector\"", handler.LastBody, StringComparison.Ordinal);

        var grp = await client.SendGroupAsync(BaseUrl, new GroupSendRequest
        {
            ApiKey = "k",
            Message = "hi",
            Recipients = [new GroupRecipientItem { Phone = "09120000001", MessageId = "g1" }]
        });
        Assert.True(grp.IsSuccess);
        Assert.Equal("/api/v1/web-service/sms/send/group", handler.LastUri!.AbsolutePath);
        Assert.Contains("\"ServiceType\":\"NiksmsConnector\"", handler.LastBody, StringComparison.Ordinal);

        var ptp = await client.SendPtpAsync(BaseUrl, new PtpSendRequest
        {
            ApiKey = "k",
            Recipients = [new PtpRecipientItem { Phone = "09120000001", Message = "hi 1", MessageId = "p1" }]
        });
        Assert.True(ptp.IsSuccess);
        Assert.Equal("/api/v1/web-service/sms/send/ptp", handler.LastUri!.AbsolutePath);
        Assert.Contains("\"ServiceType\":\"NiksmsConnector\"", handler.LastBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InquiryEndpoints_ParseStatusCreditAndExpireDate()
    {
        var handler = new StubHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/api/v1/web-service/sms/status/niksms" => JsonResponse(HttpStatusCode.OK, """
                {"isSuccess":true,"message":"","data":{"result":[{"messageId":"m1","status":3},{"messageId":"m2","status":10}]}}
                """),
            "/api/v1/web-service/panel/credit" => JsonResponse(HttpStatusCode.OK, """
                {"isSuccess":true,"message":"","data":{"balance":2500000,"currency":1}}
                """),
            "/api/v1/web-service/panel/expire-date" => JsonResponse(HttpStatusCode.OK, """
                {"isSuccess":true,"message":"","data":{"expiresAt":"2027-06-15T00:00:00Z"}}
                """),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });
        var client = new NikSmsApiClient(new HttpClient(handler));

        var status = await client.GetSmsStatusAsync(BaseUrl, new SmsStatusBatchRequest { ApiKey = "k", MessageIds = ["m1", "m2"] });
        Assert.True(status.IsSuccess);
        Assert.Contains("\"ServiceType\":\"NiksmsConnector\"", handler.LastBody, StringComparison.Ordinal);
        Assert.Equal(2, status.Data!.Count);
        Assert.Equal((byte)3, status.Data[0].Status);

        var credit = await client.GetCreditAsync(BaseUrl, "k");
        Assert.True(credit.IsSuccess);
        Assert.Contains("\"ServiceType\":\"NiksmsConnector\"", handler.LastBody, StringComparison.Ordinal);
        Assert.Equal(2500000m, credit.Data!.Balance);

        var exp = await client.GetPanelExpireDateAsync(BaseUrl, "k");
        Assert.True(exp.IsSuccess);
        Assert.Contains("\"ServiceType\":\"NiksmsConnector\"", handler.LastBody, StringComparison.Ordinal);
        Assert.Equal(2027, exp.Data!.ExpiresAt.Year);
    }

    [Fact]
    public async Task RateLimit429AndUnauthorized401AndPendingFilter_AreClassifiedAccurately()
    {
        using var limiter = new AdaptiveRateLimiter(new WorkerSettings { SingleRps = 20 });

        var handler429 = new StubHandler((_, _) =>
        {
            var msg = JsonResponse(HttpStatusCode.TooManyRequests, """
                {"isSuccess":false,"errorCode":"RATE_LIMIT_EXCEEDED","message":"RATE_LIMIT_EXCEEDED","data":{"haveAccess":false,"blockType":14,"message":"Rate limit exceeded"}}
                """);
            msg.Headers.Add("X-RateLimit-Limit", "10");
            msg.Headers.Add("Retry-After", "2");
            return msg;
        });

        var client429 = new NikSmsApiClient(new HttpClient(handler429), limiter);
        var res429 = await client429.SendSingleAsync(BaseUrl, new SingleSendRequest { ApiKey = "k", Phone = "09120000001", Message = "hi" });
        Assert.Equal(NikSmsOutcomeKind.RateLimited, res429.Outcome);
        Assert.Equal(10, res429.RateLimitLimit);
        Assert.Equal(2, res429.RetryAfterSeconds);
        Assert.Equal(9, limiter.GetSnapshot()[NikSmsRateCategory.Single].EffectiveRps);

        var handler401 = new StubHandler((_, _) => JsonResponse(HttpStatusCode.Unauthorized, """
            {"isSuccess":false,"message":"NOT_AUTHORIZED","data":{"haveAccess":false,"blockType":3,"message":"Low credit"}}
            """));
        var client401 = new NikSmsApiClient(new HttpClient(handler401));
        var res401 = await client401.SendSingleAsync(BaseUrl, new SingleSendRequest { ApiKey = "k", Phone = "09120000001", Message = "hi" });
        Assert.Equal(NikSmsOutcomeKind.AccountBlocked, res401.Outcome);
        Assert.Equal(NikSmsBlockType.CreditBlocked, res401.BlockType);

        var handlerPending = new StubHandler((_, _) => JsonResponse(HttpStatusCode.OK, """
            {"isSuccess":false,"message":"Pending","data":{"result":{"status":23,"message":"You Have Pending Filter For This Message"}}}
            """));
        var clientPending = new NikSmsApiClient(new HttpClient(handlerPending));
        var resPending = await clientPending.SendSingleAsync(BaseUrl, new SingleSendRequest { ApiKey = "k", Phone = "09120000001", Message = "hi" });
        Assert.Equal(NikSmsOutcomeKind.PendingFilter, resPending.Outcome);
        Assert.Equal(NikSmsMessageStatus.HavePendingFilter, resPending.MessageStatus);
    }

    [Fact]
    public async Task NetworkException_ReturnsTransientErrorAndRedactsSecrets()
    {
        var handler = new StubHandler((_, _) => throw new HttpRequestException("Failed with ApiKey=super-secret-xyz"));
        var client = new NikSmsApiClient(new HttpClient(handler));

        var res = await client.SendSingleAsync(BaseUrl, new SingleSendRequest { ApiKey = "super-secret-xyz", Phone = "09120000001", Message = "hi" });
        Assert.Equal(NikSmsOutcomeKind.TransientError, res.Outcome);
        Assert.DoesNotContain("super-secret-xyz", res.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains("***REDACTED***", res.ErrorMessage, StringComparison.Ordinal);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}
