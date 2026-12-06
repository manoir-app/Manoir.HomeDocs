using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Operations;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

internal sealed class UsageContextMongoOperations(HomeDocsMongoStore store) : IUsageContextOperations
{
    public async Task<IReadOnlyList<UsageContext>> ListAsync(CancellationToken cancellationToken = default) =>
        (await store.Contexts.Find(FilterDefinition<UsageContextDocument>.Empty).ToListAsync(cancellationToken))
            .OrderBy(item => item.Name, StringComparer.Ordinal)
            .ThenBy(item => item.Id, StringComparer.Ordinal)
            .Select(ToContract)
            .ToList();

    public async Task<UsageContext?> FindAsync(string id, CancellationToken cancellationToken = default)
    {
        var row = await store.Contexts.Find(item => item.Id == id).SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : ToContract(row);
    }

    public async Task<ContextWriteResult> SaveAsync(
        string? currentId,
        UsageContext usageContext,
        CancellationToken cancellationToken = default)
    {
        if (!IsValidId(usageContext.Id) || !IsValidName(usageContext.Name))
            return ContextWriteResult.InvalidInput;
        using var gate = await store.LockAsync(cancellationToken);
        if (!await IsRootValidAsync(usageContext, cancellationToken))
            return ContextWriteResult.InvalidRoot;

        UsageContextDocument? current = null;
        if (currentId is not null)
        {
            current = await store.Contexts.Find(item => item.Id == currentId).SingleOrDefaultAsync(cancellationToken);
            if (current is null) return ContextWriteResult.NotFound;
        }

        if (currentId != usageContext.Id &&
            await store.Contexts.Find(item => item.Id == usageContext.Id).AnyAsync(cancellationToken))
            return ContextWriteResult.Conflict;

        if (current is not null && currentId != usageContext.Id && await IsUsedByPageAsync(currentId!, cancellationToken))
            return ContextWriteResult.InUse;

        var document = new UsageContextDocument
        {
            Id = usageContext.Id,
            Name = usageContext.Name.Trim(),
            RootNodeId = usageContext.RootNodeId
        };
        try
        {
            if (current is not null && currentId == usageContext.Id)
            {
                await store.Contexts.ReplaceOneAsync(item => item.Id == currentId, document, cancellationToken: cancellationToken);
            }
            else
            {
                await store.Contexts.InsertOneAsync(document, cancellationToken: cancellationToken);
                if (current is not null)
                    await store.Contexts.DeleteOneAsync(item => item.Id == currentId, cancellationToken);
            }
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return ContextWriteResult.Conflict;
        }
        return ContextWriteResult.Success;
    }

    public async Task<ContextWriteResult> DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        using var gate = await store.LockAsync(cancellationToken);
        if (!await store.Contexts.Find(item => item.Id == id).AnyAsync(cancellationToken)) return ContextWriteResult.NotFound;
        if (await IsUsedByPageAsync(id, cancellationToken)) return ContextWriteResult.InUse;
        await store.Contexts.DeleteOneAsync(item => item.Id == id, cancellationToken);
        return ContextWriteResult.Success;
    }

    private Task<bool> IsUsedByPageAsync(string id, CancellationToken cancellationToken) =>
        store.Pages.Find(Builders<PageDocument>.Filter.AnyEq(page => page.Contexts, id)).AnyAsync(cancellationToken);

    private async Task<bool> IsRootValidAsync(UsageContext usageContext, CancellationToken cancellationToken)
    {
        if (usageContext.RootNodeId is null) return true;
        var root = await store.TreeNodes.Find(node => node.Id == usageContext.RootNodeId).SingleOrDefaultAsync(cancellationToken);
        if (root is null) return false;
        var page = await store.Pages.Find(item => item.Id == root.PageId).SingleOrDefaultAsync(cancellationToken);
        if (page is null) return false;
        return page.Contexts.Count == 0 || page.Contexts.Contains(usageContext.Id, StringComparer.Ordinal);
    }

    private static UsageContext ToContract(UsageContextDocument row) => new(row.Id, row.Name, row.RootNodeId);

    private static bool IsValidId(string value) =>
        value.Length is > 0 and <= 64 &&
        value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-') &&
        value[0] != '-' && value[^1] != '-' && !value.Contains("--", StringComparison.Ordinal);

    private static bool IsValidName(string value) =>
        !string.IsNullOrWhiteSpace(value) && value == value.Trim() &&
        value.Length <= 128 && !value.Any(char.IsControl);
}
