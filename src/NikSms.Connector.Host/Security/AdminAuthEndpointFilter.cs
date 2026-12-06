using NikSms.Connector.Core.Configuration;

namespace NikSms.Connector.Host.Security;

/// <summary>
/// Rejects requests lacking a valid admin session cookie unless configured to allow pre-setup bootstrap.
/// </summary>
public sealed class AdminAuthEndpointFilter(bool allowBeforePasswordSet = false) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var httpContext = context.HttpContext;
        var sessionService = httpContext.RequestServices.GetRequiredService<AdminSessionService>();

        if (httpContext.Request.Cookies.TryGetValue(AdminSessionService.CookieName, out var token)
            && sessionService.ValidateSession(token))
        {
            return await next(context).ConfigureAwait(false);
        }

        if (allowBeforePasswordSet)
        {
            var configStore = httpContext.RequestServices.GetRequiredService<IConfigStore>();
            var cfg = await configStore.LoadAsync(httpContext.RequestAborted).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(cfg.AdminPasswordHash))
                return await next(context).ConfigureAwait(false);
        }

        return Results.Unauthorized();
    }
}
