using NikSms.Connector.Core.Configuration;
using NikSms.Connector.Core.Security;
using NikSms.Connector.Host.Security;

namespace NikSms.Connector.Host.Api;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth");

        group.MapGet("/status", async (
            HttpContext httpContext,
            IConfigStore configStore,
            AdminSessionService sessionService,
            CancellationToken ct) =>
        {
            var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
            var isAuth = httpContext.Request.Cookies.TryGetValue(AdminSessionService.CookieName, out var token)
                         && sessionService.ValidateSession(token);

            return Results.Ok(new AuthStatusResponse(
                isAuth,
                !string.IsNullOrWhiteSpace(cfg.AdminPasswordHash),
                cfg.IsSetupCompleted,
                cfg.UiLanguage));
        });

        group.MapPost("/login", async (
            LoginRequest request,
            HttpContext httpContext,
            IConfigStore configStore,
            AdminSessionService sessionService,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("AuthEndpoints");
            var clientIp = AdminSessionService.GetClientIp(httpContext);

            if (sessionService.IsLoginLockedOut(clientIp, out var retryAfter))
            {
                httpContext.Response.Headers["Retry-After"] = retryAfter.ToString();
                return Results.Json(
                    new { error = "Too many failed login attempts. Try again later.", retryAfterSeconds = retryAfter },
                    statusCode: StatusCodes.Status429TooManyRequests);
            }

            var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(cfg.AdminPasswordHash))
            {
                return Results.BadRequest(new { error = "Admin password has not been initialized yet." });
            }

            if (request is null || !PasswordHasher.Verify(request.Password, cfg.AdminPasswordHash))
            {
                sessionService.RecordFailedLogin(clientIp);
                logger.LogWarning("Failed panel login attempt from {ClientIp}", clientIp);
                return Results.Unauthorized();
            }

            sessionService.ClearFailedLogins(clientIp);
            var token = sessionService.CreateSession();
            AdminSessionService.AppendSessionCookie(httpContext.Response, httpContext.Request, token);
            logger.LogInformation("Admin logged in from {ClientIp}", clientIp);

            return Results.Ok(new AuthStatusResponse(true, true, cfg.IsSetupCompleted, cfg.UiLanguage));
        });

        group.MapPost("/logout", (HttpContext httpContext, AdminSessionService sessionService) =>
        {
            if (httpContext.Request.Cookies.TryGetValue(AdminSessionService.CookieName, out var token))
                sessionService.RevokeSession(token);

            AdminSessionService.DeleteSessionCookie(httpContext.Response);
            return Results.Ok(new { success = true });
        });

        group.MapPost("/change-password", async (
            ChangePasswordRequest request,
            IConfigStore configStore,
            AdminSessionService sessionService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (request is null || string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 6)
            {
                return Results.BadRequest(new { error = "New password must be at least 6 characters." });
            }

            var cfg = await configStore.LoadAsync(ct).ConfigureAwait(false);
            if (!PasswordHasher.Verify(request.CurrentPassword, cfg.AdminPasswordHash))
            {
                return Results.BadRequest(new { error = "Current password is incorrect." });
            }

            await configStore.UpdateAsync(c =>
            {
                c.AdminPasswordHash = PasswordHasher.Hash(request.NewPassword);
                return c;
            }, ct).ConfigureAwait(false);

            sessionService.RevokeAllSessions();
            var newToken = sessionService.CreateSession();
            AdminSessionService.AppendSessionCookie(httpContext.Response, httpContext.Request, newToken);

            return Results.Ok(new { success = true });
        }).AddEndpointFilter(new AdminAuthEndpointFilter());

        return app;
    }
}
