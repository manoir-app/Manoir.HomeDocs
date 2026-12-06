using System.Text;
using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Operations;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

/// <summary>Records page versions; called by the page operations after each page write.</summary>
internal static class MongoContentHistory
{
    public const int MaxVersionsPerPage = 200;

    public static string EventFor(bool isNew, bool wasPublished, bool isPublished) =>
        isNew ? "created" : wasPublished == isPublished ? "edited" : isPublished ? "published" : "unpublished";

    public static async Task RecordAsync(HomeDocsMongoStore store, ContentPage page, string eventName, CancellationToken cancellationToken)
    {
        await store.Versions.ReplaceOneAsync(
            version => version.PageId == page.Id && version.Revision == page.Revision,
            new PageVersionDocument
            {
                PageId = page.Id,
                Revision = page.Revision,
                Event = eventName,
                Title = page.Title,
                Slug = page.Slug,
                Category = page.Category,
                Contexts = [.. page.Contexts],
                RequiresAuthentication = page.RequiresAuthentication,
                IsPublished = page.IsPublished,
                Markdown = page.Markdown,
                SavedAtUnixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            },
            new ReplaceOptions { IsUpsert = true },
            cancellationToken);
        var oldest = page.Revision - MaxVersionsPerPage;
        if (oldest > 0)
            await store.Versions.DeleteManyAsync(version => version.PageId == page.Id && version.Revision <= oldest, cancellationToken);
    }

    /// <summary>Pages whose current revision has no version (history lost or imported) get a baseline.</summary>
    public static async Task EnsureBaselineAsync(HomeDocsMongoStore store, CancellationToken cancellationToken)
    {
        var pages = await store.Pages.Find(FilterDefinition<PageDocument>.Empty).ToListAsync(cancellationToken);
        var recorded = (await store.Versions.Find(FilterDefinition<PageVersionDocument>.Empty)
                .Project(version => new { version.PageId, version.Revision }).ToListAsync(cancellationToken))
            .Select(version => (version.PageId, version.Revision)).ToHashSet();
        foreach (var page in pages.Where(page => !recorded.Contains((page.Id, page.Revision))))
            await RecordAsync(store, page.ToContract(), "baseline", cancellationToken);
    }
}

internal sealed class ContentHistoryMongoOperations(HomeDocsMongoStore store) : IContentHistoryOperations
{
    public async Task<IReadOnlyList<ContentVersionSummary>> ListAsync(Guid pageId, CancellationToken cancellationToken = default) =>
        (await store.Versions.Find(version => version.PageId == pageId)
            .SortByDescending(version => version.Revision)
            .ToListAsync(cancellationToken))
        .Select(ToSummary).ToList();

    public async Task<ContentVersion?> FindAsync(Guid pageId, long revision, CancellationToken cancellationToken = default)
    {
        var row = await store.Versions.Find(version => version.PageId == pageId && version.Revision == revision)
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : new ContentVersion(ToSummary(row), row.Category, row.Contexts, row.Markdown);
    }

    public Task MarkRestoredAsync(Guid pageId, long revision, long restoredFromRevision, CancellationToken cancellationToken = default) =>
        store.Versions.UpdateOneAsync(
            version => version.PageId == pageId && version.Revision == revision,
            Builders<PageVersionDocument>.Update
                .Set(version => version.Event, "restored")
                .Set(version => version.RestoredFromRevision, restoredFromRevision),
            cancellationToken: cancellationToken);

    private static ContentVersionSummary ToSummary(PageVersionDocument row) => new(
        row.Revision, row.Event, row.Title, row.Slug, row.IsPublished, row.RequiresAuthentication,
        DateTimeOffset.FromUnixTimeMilliseconds(row.SavedAtUnixMilliseconds),
        Encoding.UTF8.GetByteCount(row.Markdown), row.RestoredFromRevision);
}
