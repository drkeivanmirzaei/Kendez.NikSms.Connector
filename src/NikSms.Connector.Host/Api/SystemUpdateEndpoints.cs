using NikSms.Connector.Host.Security;
using NikSms.Connector.Host.Services;

namespace NikSms.Connector.Host.Api;

public static class SystemUpdateEndpoints
{
    public static IEndpointRouteBuilder MapSystemUpdateEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/admin/update").AddEndpointFilter(new AdminAuthEndpointFilter());

        group.MapGet("/check", async (SelfUpdateService updateService, CancellationToken ct) =>
        {
            var result = await updateService.CheckForUpdateAsync(ct).ConfigureAwait(false);
            return Results.Ok(result);
        });

        group.MapPost("/apply", async (SelfUpdateService updateService, CancellationToken ct) =>
        {
            var result = await updateService.ApplyUpdateAsync(ct).ConfigureAwait(false);
            if (!result.Started)
                return Results.BadRequest(new { error = result.Message, targetVersion = result.TargetVersion });
            return Results.Ok(result);
        });

        return app;
    }
}
