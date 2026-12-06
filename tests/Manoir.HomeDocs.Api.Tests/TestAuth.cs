using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Manoir.HomeDocs.Api.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Manoir.HomeDocs.Api.Tests;

/// <summary>
/// Signs test users in the way the Core does: a users JWT, signed with the key the host is configured with.
/// </summary>
internal static class TestAuth
{
    public const string SigningKey = "test-only-manoir-users-jwt-signing-key-for-homedocs";
    public const string NoAccessUser = "no-access";

    public static string Token(string userId = "admin")
    {
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(SigningKey)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: "manoir.core",
            audience: "manoir.core.users",
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId),
                new Claim(ClaimTypes.NameIdentifier, userId),
                new Claim(ClaimTypes.Name, userId)
            ],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddHours(1),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>A client acting as a signed-in Manoir user.</summary>
    public static HttpClient SignedIn(this WebApplicationFactory<Program> factory, string userId = "admin")
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token(userId));
        return client;
    }
}

/// <summary>
/// The host under test. The users and zones live in the Core's database, so access is replaced by a rule on the
/// token: every signed-in user may administer, except <see cref="TestAuth.NoAccessUser"/>.
/// </summary>
internal sealed class HomeDocsFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IHomeDocsAccess>();
            services.AddSingleton<IHomeDocsAccess, TestAccess>();
        });

    private sealed class TestAccess : IHomeDocsAccess
    {
        public Task<bool> IsAdministratorAsync(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
            Task.FromResult(user.Identity?.IsAuthenticated == true && user.Identity.Name != TestAuth.NoAccessUser);
    }
}
