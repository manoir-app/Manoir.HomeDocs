using Manoir.HomeDocs.Logic;

namespace Manoir.HomeDocs.Api.Security;

public static class AdministratorSettingsEndpoints
{
    public static void MapAdministratorSettingsEndpoints(this WebApplication app)
    {
        var settings = app.MapGroup("/api/admin/settings").RequireAuthorization();
        settings.MapGet("/", async (ManualSettingsLogic logic, CancellationToken cancellationToken) =>
            Results.Ok(await logic.GetAsync(cancellationToken)));
        settings.MapPut("/language", async (LanguageRequest request, ManualSettingsLogic logic, CancellationToken cancellationToken) =>
            Result(await logic.UpdateLanguageAsync(request.Language, cancellationToken)))
            .AddEndpointFilter<AntiforgeryFilter>();
        settings.MapPut("/pin", async (PinRequest request, ManualSettingsLogic logic, CancellationToken cancellationToken) =>
            Result(await logic.UpdatePinAsync(request.Pin, cancellationToken)))
            .AddEndpointFilter<AntiforgeryFilter>()
            .RequireRateLimiting("admin-sensitive");
    }

    private static IResult Result(ManualSettingsChangeResult result) => result switch
    {
        ManualSettingsChangeResult.Updated => Results.NoContent(),
        ManualSettingsChangeResult.InvalidInput => Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["settings"] = ["The supplied settings are invalid."]
        }),
        _ => throw new ArgumentOutOfRangeException(nameof(result))
    };

    public sealed record LanguageRequest(string? Language);
    public sealed record PinRequest(string? Pin);
}
