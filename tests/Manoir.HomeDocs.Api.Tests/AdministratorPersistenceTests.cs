using Manoir.HomeDocs.Operations;
using Manoir.HomeDocs.Persistence.Mongo;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Manoir.HomeDocs.Api.Tests;

public sealed class AdministratorPersistenceTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"homedocs-admin-{Guid.NewGuid():N}");
    private ServiceProvider services = null!;

    public async Task InitializeAsync()
    {
        var database = TestMongo.Settings(root)["HomeDocs:Mongo:Database"];
        services = new ServiceCollection().AddHomeDocsMongo(_ => database).BuildServiceProvider();
        await services.InitializeHomeDocsAsync();
    }

    public async Task DisposeAsync()
    {
        await services.DisposeAsync();
        TestMongo.CleanUp(root);
    }

    private IAdministratorOperations CreateOperations() =>
        services.CreateScope().ServiceProvider.GetRequiredService<IAdministratorOperations>();

    [Fact]
    public async Task OperationsPersistAndReadTheInitialAdministrator()
    {
        var operations = CreateOperations();
        Assert.False(await operations.IsInitializedAsync());
        var credentials = new AdministratorCredentials("admin", "ADMIN", "test-hash");
        Assert.True(await operations.TryCreateInitialAsync(credentials));
        Assert.False(await operations.TryCreateInitialAsync(new("other", "OTHER", "another-hash")));
        Assert.True(await operations.IsInitializedAsync());
        Assert.Equal(credentials, await operations.FindByNormalizedUserNameAsync("ADMIN"));
        Assert.Null(await operations.FindByNormalizedUserNameAsync("OTHER"));
    }

    [Fact]
    public async Task AdministratorSettingsPersistLanguageAndPinHashWithoutPlaintextPin()
    {
        var operations = CreateOperations();
        Assert.True(await operations.TryCreateInitialAsync(new("admin", "ADMIN", "password-hash")));
        Assert.True(await operations.UpdateLanguageAsync("ADMIN", "en"));
        Assert.True(await operations.UpdatePinHashAsync("ADMIN", "pin-password-hash"));
        Assert.False(await operations.UpdateLanguageAsync("SOMEONE-ELSE", "fr"));

        var stored = await operations.FindByNormalizedUserNameAsync("ADMIN");
        Assert.NotNull(stored);
        Assert.Equal("en", stored.Language);
        Assert.Equal("pin-password-hash", stored.PinHash);
        Assert.Equal("pin-password-hash", await operations.GetPinHashAsync());
    }

    [Fact]
    public async Task ConcurrentInitializationCreatesAtMostOneAdministrator()
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = Enumerable.Range(0, 8).Select(index => Task.Run(async () =>
        {
            await start.Task;
            return await CreateOperations().TryCreateInitialAsync(new($"admin{index}", $"ADMIN{index}", "test-hash"));
        })).ToArray();
        start.SetResult();

        var results = await Task.WhenAll(attempts);
        Assert.Single(results, created => created);
        Assert.True(await CreateOperations().IsInitializedAsync());
    }
}
