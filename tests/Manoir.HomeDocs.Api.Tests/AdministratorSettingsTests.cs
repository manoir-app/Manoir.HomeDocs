using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;
using Xunit;

namespace Manoir.HomeDocs.Api.Tests;

public sealed class AdministratorSettingsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"homedocs-settings-{Guid.NewGuid():N}");
    private readonly WebApplicationFactory<Program> factory;

    public AdministratorSettingsTests()
    {
        factory = new HomeDocsFactory().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                TestMongo.Settings(root))));
    }

    [Fact]
    public async Task SettingsRequireAuthenticationAndAntiforgeryAndPersistLanguage()
    {
        using var anonymous = factory.CreateClient();
        using var denied = await anonymous.GetAsync("/api/admin/settings/");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        using var admin = factory.SignedIn();
        var settings = await admin.GetFromJsonAsync<JsonElement>("/api/admin/settings/");
        Assert.Equal("fr", settings.GetProperty("language").GetString());
        Assert.False(settings.GetProperty("pinConfigured").GetBoolean());
        Assert.DoesNotContain("Hash", settings.ToString(), StringComparison.OrdinalIgnoreCase);

        using var noCsrf = await admin.PutAsJsonAsync("/api/admin/settings/language", new { language = "en" });
        Assert.Equal(HttpStatusCode.BadRequest, noCsrf.StatusCode);
        using var unsupported = await SendAsync(admin, "/api/admin/settings/language", new { language = "de" });
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
        using var update = await SendAsync(admin, "/api/admin/settings/language", new { language = "en" });
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        settings = await admin.GetFromJsonAsync<JsonElement>("/api/admin/settings/");
        Assert.Equal("en", settings.GetProperty("language").GetString());
    }

    [Fact]
    public async Task ThePinIsValidatedStoredHashedAndNeverReturned()
    {
        using var admin = factory.SignedIn();

        using var invalidPin = await SendAsync(admin, "/api/admin/settings/pin", new { pin = "12345" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidPin.StatusCode);
        using var setPin = await SendAsync(admin, "/api/admin/settings/pin", new { pin = "012345" });
        Assert.Equal(HttpStatusCode.NoContent, setPin.StatusCode);
        var stored = await TestMongo.Database(root).GetCollection<MongoDB.Bson.BsonDocument>("HomeDocsSettings")
            .Find(MongoDB.Driver.FilterDefinition<MongoDB.Bson.BsonDocument>.Empty).SingleAsync();
        Assert.NotEqual("012345", stored["PinHash"].AsString);
        Assert.DoesNotContain("012345", stored.ToString());
        var profile = await admin.GetFromJsonAsync<JsonElement>("/api/admin/settings/");
        Assert.True(profile.GetProperty("pinConfigured").GetBoolean());
        Assert.DoesNotContain("012345", profile.ToString());

        using var removePin = await SendAsync(admin, "/api/admin/settings/pin", new { pin = (string?)null });
        Assert.Equal(HttpStatusCode.NoContent, removePin.StatusCode);
        profile = await admin.GetFromJsonAsync<JsonElement>("/api/admin/settings/");
        Assert.False(profile.GetProperty("pinConfigured").GetBoolean());
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, object payload)
    {
        using var response = await client.GetAsync("/api/admin/auth/antiforgery");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var request = new HttpRequestMessage(HttpMethod.Put, path) { Content = JsonContent.Create(payload) };
        request.Headers.Add("X-CSRF-TOKEN", json.RootElement.GetProperty("token").GetString()!);
        return await client.SendAsync(request);
    }

    public void Dispose()
    {
        factory.Dispose();
        TestMongo.CleanUp(root);
    }
}
