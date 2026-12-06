using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Logic;
using Manoir.HomeDocs.Operations;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

/// <summary>
/// Pages, with their Markdown in the same document. A write also places a new page in the tree, keeps the
/// redirects of former slugs and updates the search index and the history; all of it under the store write gate.
/// </summary>
internal sealed class ContentPageMongoOperations(HomeDocsMongoStore store) : IContentPageOperations
{
    private static void Validate(ContentPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!ContentPageValidation.IsValid(page))
            throw new ArgumentException("Invalid page metadata or Markdown.", nameof(page));
    }

    public async Task<IReadOnlyList<ContentPage>> ListAsync(CancellationToken cancellationToken = default)
    {
        var rows = await store.Pages.Find(FilterDefinition<PageDocument>.Empty).ToListAsync(cancellationToken);
        return rows
            .OrderBy(row => row.Title, StringComparer.Ordinal)
            .ThenBy(row => row.Id.ToString(), StringComparer.Ordinal)
            .Select(Materialize)
            .ToList();
    }

    public async Task<ContentPage?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var row = await store.Pages.Find(page => page.Id == id).SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : Materialize(row);
    }

    private static ContentPage Materialize(PageDocument row)
    {
        var page = row.ToContract();
        Validate(page);
        if (page.Revision <= 0) throw new InvalidDataException("Invalid stored revision.");
        return page;
    }

    public async Task<PageWriteResult> SaveAsync(
        ContentPage page,
        bool isNew,
        CancellationToken cancellationToken = default,
        Guid? parentNodeId = null)
    {
        Validate(page);
        using var gate = await store.LockAsync(cancellationToken);
        var existing = await store.Pages.Find(item => item.Id == page.Id).SingleOrDefaultAsync(cancellationToken);
        if (isNew && existing is not null) return PageWriteResult.VersionConflict;
        if (!isNew && existing is null) return PageWriteResult.NotFound;
        if (!isNew && existing!.Revision != page.Revision) return PageWriteResult.VersionConflict;
        if (isNew && parentNodeId is not null &&
            !await store.TreeNodes.Find(node => node.Id == parentNodeId).AnyAsync(cancellationToken))
            return PageWriteResult.InvalidParent;
        if (page.Contexts.Count > 0)
        {
            var wanted = page.Contexts.ToList();
            var known = await store.Contexts.CountDocumentsAsync(
                Builders<UsageContextDocument>.Filter.In(item => item.Id, wanted), cancellationToken: cancellationToken);
            if (known != wanted.Distinct(StringComparer.Ordinal).Count()) return PageWriteResult.InvalidContext;
        }
        if (existing is not null && page.Contexts.Count > 0)
        {
            var ownNodes = await store.TreeNodes.Find(node => node.PageId == page.Id)
                .Project(node => node.Id).ToListAsync(cancellationToken);
            var rootedHere = await store.Contexts.Find(
                    Builders<UsageContextDocument>.Filter.In(item => item.RootNodeId, ownNodes.Select(id => (Guid?)id)))
                .Project(item => item.Id).ToListAsync(cancellationToken);
            if (rootedHere.Any(contextId => !page.Contexts.Contains(contextId, StringComparer.Ordinal)))
                return PageWriteResult.ContextRootInUse;
        }
        if (await store.Pages.Find(item => item.Slug == page.Slug && item.Id != page.Id).AnyAsync(cancellationToken))
            return PageWriteResult.SlugConflict;

        var wasPublished = existing?.IsPublished ?? false;
        var oldSlug = existing?.Slug;
        var redirectOldSlug = existing is { IsPublished: true } && (oldSlug != page.Slug || !page.IsPublished);
        var revision = isNew ? 1 : checked(existing!.Revision + 1);
        var saved = page with { Revision = revision };
        var document = PageDocument.From(saved);

        try
        {
            if (existing is null)
            {
                await store.Pages.InsertOneAsync(document, cancellationToken: cancellationToken);
            }
            else
            {
                var replaced = await store.Pages.ReplaceOneAsync(
                    item => item.Id == page.Id && item.Revision == existing.Revision, document,
                    cancellationToken: cancellationToken);
                if (replaced.MatchedCount == 0) return PageWriteResult.VersionConflict;
            }
        }
        catch (MongoWriteException error) when (error.WriteError.Category == ServerErrorCategory.DuplicateKey)
        {
            return error.WriteError.Message.Contains("Slug", StringComparison.Ordinal)
                ? PageWriteResult.SlugConflict
                : PageWriteResult.VersionConflict;
        }

        if (existing is null || oldSlug != page.Slug)
            await store.Redirects.DeleteOneAsync(item => item.Slug == page.Slug, cancellationToken);
        if (redirectOldSlug)
        {
            await store.Redirects.ReplaceOneAsync(
                item => item.Slug == oldSlug,
                new PageRedirectDocument { Slug = oldSlug!, PageId = page.Id },
                new ReplaceOptions { IsUpsert = true },
                cancellationToken);
        }
        if (existing is null)
        {
            var position = await store.TreeNodes.CountDocumentsAsync(node => node.ParentNodeId == parentNodeId,
                cancellationToken: cancellationToken);
            await store.TreeNodes.InsertOneAsync(new TreeNodeDocument
            {
                Id = Guid.NewGuid(),
                ParentNodeId = parentNodeId,
                PageId = page.Id,
                IsLink = false,
                Position = checked((int)position)
            }, cancellationToken: cancellationToken);
        }

        await MongoSearchIndex.WriteAsync(store, saved, cancellationToken);
        await MongoContentHistory.RecordAsync(store, saved,
            MongoContentHistory.EventFor(isNew, wasPublished, page.IsPublished), cancellationToken);
        return PageWriteResult.Success;
    }

    public async Task<PageWriteResult> DeleteAsync(Guid id, long revision, CancellationToken cancellationToken = default)
    {
        using var gate = await store.LockAsync(cancellationToken);
        var page = await store.Pages.Find(item => item.Id == id).SingleOrDefaultAsync(cancellationToken);
        if (page is null) return PageWriteResult.NotFound;
        if (page.Revision != revision) return PageWriteResult.VersionConflict;
        var pageNodes = await store.TreeNodes.Find(node => node.PageId == id).ToListAsync(cancellationToken);
        var pageNodeIds = pageNodes.Select(node => (Guid?)node.Id).ToList();
        if (pageNodeIds.Count > 0 && await store.TreeNodes.Find(
                Builders<TreeNodeDocument>.Filter.In(node => node.ParentNodeId, pageNodeIds)).AnyAsync(cancellationToken))
            return PageWriteResult.HasChildren;
        if (pageNodeIds.Count > 0 && await store.Contexts.Find(
                Builders<UsageContextDocument>.Filter.In(item => item.RootNodeId, pageNodeIds)).AnyAsync(cancellationToken))
            return PageWriteResult.ContextRootInUse;

        var deleted = await store.Pages.DeleteOneAsync(item => item.Id == id && item.Revision == revision, cancellationToken);
        if (deleted.DeletedCount == 0) return PageWriteResult.VersionConflict;
        await store.TreeNodes.DeleteManyAsync(node => node.PageId == id, cancellationToken);
        await store.Redirects.DeleteManyAsync(item => item.PageId == id, cancellationToken);
        await store.Versions.DeleteManyAsync(version => version.PageId == id, cancellationToken);
        await MongoSearchIndex.RemoveAsync(store, id, cancellationToken);
        foreach (var parentId in pageNodes.Select(node => node.ParentNodeId).Distinct())
            await PageTreeMongoOperations.RenumberAsync(store, parentId, cancellationToken);
        return PageWriteResult.Success;
    }

    public async Task<Guid?> ResolvePublishedSlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        if (!ContentPageValidation.IsSlug(slug)) return null;
        var current = await store.Pages.Find(page => page.Slug == slug)
            .Project(page => new { page.Id, page.IsPublished }).SingleOrDefaultAsync(cancellationToken);
        if (current is not null) return current.IsPublished ? current.Id : null;
        var redirect = await store.Redirects.Find(item => item.Slug == slug).SingleOrDefaultAsync(cancellationToken);
        if (redirect is null) return null;
        return await store.Pages.Find(page => page.Id == redirect.PageId && page.IsPublished).AnyAsync(cancellationToken)
            ? redirect.PageId
            : null;
    }
}
