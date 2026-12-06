using Manoir.HomeDocs.Operations;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

/// <summary>The manual settings, one document under a fixed id.</summary>
internal sealed class ManualSettingsMongoOperations(HomeDocsMongoStore store) : IManualSettingsOperations
{
    private const int Id = ManualSettingsDocument.SingletonId;

    public async Task<string?> GetPinHashAsync(CancellationToken cancellationToken = default) =>
        (await store.Settings.Find(item => item.Id == Id).SingleOrDefaultAsync(cancellationToken))?.PinHash;

    public async Task<string> GetLanguageAsync(CancellationToken cancellationToken = default) =>
        (await store.Settings.Find(item => item.Id == Id).SingleOrDefaultAsync(cancellationToken))?.Language
        ?? new ManualSettingsDocument().Language;

    public Task SetPinHashAsync(string? pinHash, CancellationToken cancellationToken = default) =>
        UpsertAsync(Builders<ManualSettingsDocument>.Update.Set(item => item.PinHash, pinHash), cancellationToken);

    public Task SetLanguageAsync(string language, CancellationToken cancellationToken = default) =>
        UpsertAsync(Builders<ManualSettingsDocument>.Update.Set(item => item.Language, language), cancellationToken);

    private Task UpsertAsync(UpdateDefinition<ManualSettingsDocument> update, CancellationToken cancellationToken) =>
        store.Settings.UpdateOneAsync(
            item => item.Id == Id,
            update.Inc(item => item.Revision, 1),
            new UpdateOptions { IsUpsert = true },
            cancellationToken);
}
