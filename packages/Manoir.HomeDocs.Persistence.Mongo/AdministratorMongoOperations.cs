using Manoir.HomeDocs.Operations;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

/// <summary>The single administrator, stored under a fixed id so that only one can ever be created.</summary>
internal sealed class AdministratorMongoOperations(HomeDocsMongoStore store) : IAdministratorOperations
{
    private const int Id = AdministratorDocument.SingletonId;

    public Task<bool> IsInitializedAsync(CancellationToken cancellationToken = default) =>
        store.Administrators.Find(item => item.Id == Id).AnyAsync(cancellationToken);

    public async Task<bool> TryCreateInitialAsync(AdministratorCredentials administrator, CancellationToken cancellationToken = default)
    {
        try
        {
            await store.Administrators.InsertOneAsync(new AdministratorDocument
            {
                Id = Id,
                UserName = administrator.UserName,
                NormalizedUserName = administrator.NormalizedUserName,
                PasswordHash = administrator.PasswordHash
            }, cancellationToken: cancellationToken);
            return true;
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return false;
        }
    }

    public async Task<AdministratorCredentials?> FindByNormalizedUserNameAsync(string normalizedUserName, CancellationToken cancellationToken = default)
    {
        var row = await store.Administrators.Find(item => item.NormalizedUserName == normalizedUserName)
            .SingleOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : new AdministratorCredentials(row.UserName, row.NormalizedUserName, row.PasswordHash, row.PinHash, row.Language);
    }

    public async Task<string?> GetPinHashAsync(CancellationToken cancellationToken = default) =>
        (await store.Administrators.Find(item => item.Id == Id).SingleOrDefaultAsync(cancellationToken))?.PinHash;

    public Task<bool> UpdateCredentialsAsync(
        string currentNormalizedUserName,
        string userName,
        string normalizedUserName,
        string passwordHash,
        CancellationToken cancellationToken = default) =>
        UpdateAsync(currentNormalizedUserName, Builders<AdministratorDocument>.Update
            .Set(item => item.UserName, userName)
            .Set(item => item.NormalizedUserName, normalizedUserName)
            .Set(item => item.PasswordHash, passwordHash), cancellationToken);

    public Task<bool> UpdatePinHashAsync(string normalizedUserName, string? pinHash, CancellationToken cancellationToken = default) =>
        UpdateAsync(normalizedUserName, Builders<AdministratorDocument>.Update.Set(item => item.PinHash, pinHash), cancellationToken);

    public Task<bool> UpdateLanguageAsync(string normalizedUserName, string language, CancellationToken cancellationToken = default) =>
        UpdateAsync(normalizedUserName, Builders<AdministratorDocument>.Update.Set(item => item.Language, language), cancellationToken);

    private async Task<bool> UpdateAsync(
        string normalizedUserName,
        UpdateDefinition<AdministratorDocument> update,
        CancellationToken cancellationToken)
    {
        var result = await store.Administrators.UpdateOneAsync(
            item => item.Id == Id && item.NormalizedUserName == normalizedUserName,
            update.Inc(item => item.Revision, 1),
            cancellationToken: cancellationToken);
        return result.MatchedCount == 1;
    }
}
