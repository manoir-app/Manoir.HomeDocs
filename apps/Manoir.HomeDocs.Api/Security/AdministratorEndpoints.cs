using System.Security.Claims;
using Microsoft.AspNetCore.Antiforgery;

namespace Manoir.HomeDocs.Api.Security;

/// <summary>
/// The administrator is a Manoir user: signing in and out belongs to the Core. HomeDocs only tells the
/// administration who is signed in and hands out the anti-forgery token for its writes.
/// </summary>
public static class AdministratorEndpoints
{
    public static void MapAdministratorEndpoints(this WebApplication app)
    {
        var auth = app.MapGroup("/api/admin/auth");
        auth.MapGet("/antiforgery", (HttpContext context, IAntiforgery antiforgery) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { token = antiforgery.GetAndStoreTokens(context).RequestToken });
        });
        auth.MapGet("/session", (ClaimsPrincipal user) => Results.Ok(new { userName = user.Identity?.Name }))
            .RequireAuthorization();
    }
}
