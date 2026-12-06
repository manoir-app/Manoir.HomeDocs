using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Manoir.HomeDocs.Api.Tests;

public sealed class AdministratorAuthenticationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"homedocs-auth-{Guid.NewGuid():N}");
    private readonly WebApplicationFactory<Program> factory;

    public AdministratorAuthenticationTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "admin"));
        File.WriteAllText(Path.Combine(root, "admin", "index.html"), "admin interface");
        factory = new HomeDocsFactory().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>(TestMongo.Settings(Path.Combine(root, "data")))
                {
                    ["Frontend:AdminRoot"] = Path.Combine(root, "admin")
                })));
    }

    [Fact]
    public async Task AnonymousVisitorsAreSentToTheCoreToSignInAndTheApiAnswers401()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/auth/session")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/other")).StatusCode);
        using var page = await client.GetAsync("/admin/");
        Assert.Equal(HttpStatusCode.Redirect, page.StatusCode);
        Assert.Equal("/", page.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task ASignedInManoirUserReachesTheAdministration()
    {
        using var client = factory.SignedIn("michael");

        using var session = await client.GetAsync("/api/admin/auth/session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        Assert.Equal("michael", (await session.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("userName").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/admin/")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/admin/private-page")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/admin/other")).StatusCode);
    }

    [Fact]
    public async Task TheTokenCanComeFromTheCookieTheCoreSets()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/auth/session");
        request.Headers.Add("Cookie", $"manoir_users_access_token={TestAuth.Token("michael")}");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task ATokenSignedWithAnotherKeyIsRejected()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestAuth.Token("michael") + "tampered");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/admin/auth/session")).StatusCode);
    }

    [Fact]
    public async Task AUserWithoutAccessToTheZoneIsForbidden()
    {
        using var client = factory.SignedIn(TestAuth.NoAccessUser);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/auth/session")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/settings/")).StatusCode);
    }

    public void Dispose()
    {
        factory.Dispose();
        TestMongo.CleanUp(root);
    }
}
