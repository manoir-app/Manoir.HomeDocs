using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Manoir.HomeDocs.Api.Tests;

public sealed class PublicBasePathTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"homedocs-prefix-{Guid.NewGuid():N}");
    private readonly WebApplicationFactory<Program> factory;

    public PublicBasePathTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "admin", "assets"));
        File.WriteAllText(Path.Combine(root, "admin", "assets", "admin.js"), "admin asset");
        File.WriteAllText(Path.Combine(root, "admin", "index.html"),
            "<html><head><script src=\"/admin/assets/admin.js\"></script></head><body>admin</body></html>");
        factory = new HomeDocsFactory().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>(TestMongo.Settings(Path.Combine(root, "data")))
                {
                    ["Frontend:AdminRoot"] = Path.Combine(root, "admin"),
                    ["HomeDocs:PublicBasePath"] = "/home-docs/"
                })));
    }

    [Fact]
    public async Task TheConfiguredPrefixIsRemovedFromRequestsAndAddedToTheAdminIndex()
    {
        using var client = factory.SignedIn();

        var html = await client.GetStringAsync("/home-docs/admin/pages");
        Assert.Contains("src=\"/home-docs/admin/assets/admin.js\"", html);
        Assert.Contains("publicBasePath:\"/home-docs\"", html);
        Assert.Equal("admin asset", await client.GetStringAsync("/home-docs/admin/assets/admin.js"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/home-docs/api/admin/auth/session")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/home-docs/health")).StatusCode);
    }

    [Fact]
    public async Task TheRootOfTheOriginStillWorksWithoutAPrefix()
    {
        using var client = factory.SignedIn();
        Assert.Contains("src=\"/admin/assets/admin.js\"", await client.GetStringAsync("/admin/pages"));
    }

    [Fact]
    public async Task AGatewayPrefixIsUsedWhenThePathArrivesWithoutIt()
    {
        using var client = factory.SignedIn();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/admin/pages");
        request.Headers.Add("X-Forwarded-Prefix", "/inventory-like");
        using var response = await client.SendAsync(request);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("src=\"/inventory-like/admin/assets/admin.js\"", html);
        Assert.Contains("publicBasePath:\"/inventory-like\"", html);
    }

    [Fact]
    public async Task TheAdminRootRedirectKeepsThePrefix()
    {
        using var client = factory.SignedIn();
        using var response = await client.GetAsync("/home-docs/admin");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/home-docs/admin/", response.Headers.Location?.OriginalString);
    }

    public void Dispose()
    {
        factory.Dispose();
        TestMongo.CleanUp(root);
    }
}
