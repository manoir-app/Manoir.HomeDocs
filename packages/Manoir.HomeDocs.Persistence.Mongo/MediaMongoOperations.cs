using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Operations;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;

namespace Manoir.HomeDocs.Persistence.Mongo;

/// <summary>Media metadata in a collection, bytes in GridFS (a file can exceed the 16 MB document limit).</summary>
internal sealed class MediaMongoOperations(HomeDocsMongoStore store, ILogger<MediaMongoOperations> logger) : IMediaOperations
{
    public async Task<IReadOnlyList<MediaItem>> ListAsync(CancellationToken cancellationToken = default) =>
        (await store.Media.Find(FilterDefinition<MediaDocument>.Empty).ToListAsync(cancellationToken))
            .OrderBy(media => media.Name, StringComparer.Ordinal)
            .Select(media => media.ToContract())
            .ToList();

    public async Task<MediaItem?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        (await FindDocumentAsync(id, cancellationToken))?.ToContract();

    private async Task<MediaDocument?> FindDocumentAsync(Guid id, CancellationToken cancellationToken) =>
        await store.Media.Find(media => media.Id == id).SingleOrDefaultAsync(cancellationToken);

    public async Task CreateAsync(MediaItem item, byte[] content, CancellationToken cancellationToken = default)
    {
        var fileId = await UploadAsync(store, item.Id, item.ContentType, content, cancellationToken);
        try
        {
            await store.Media.InsertOneAsync(new MediaDocument
            {
                Id = item.Id,
                Name = item.Name,
                Kind = item.Kind,
                ContentType = item.ContentType,
                Size = item.Size,
                Title = item.Title,
                AltText = item.AltText,
                Folder = item.Folder,
                CreatedAtUnixMilliseconds = item.CreatedAt.ToUnixTimeMilliseconds(),
                Revision = 1,
                FileId = fileId
            }, cancellationToken: cancellationToken);
        }
        catch
        {
            await store.MediaFiles.DeleteAsync(fileId, CancellationToken.None);
            throw;
        }
    }

    internal static Task<ObjectId> UploadAsync(
        HomeDocsMongoStore store, Guid mediaId, string contentType, byte[] content, CancellationToken cancellationToken) =>
        store.MediaFiles.UploadFromBytesAsync(
            mediaId.ToString("N"),
            content,
            new GridFSUploadOptions { Metadata = new BsonDocument { ["contentType"] = contentType } },
            cancellationToken);

    public async Task<MediaWriteResult> UpdateAsync(MediaItem item, CancellationToken cancellationToken = default)
    {
        var current = await FindDocumentAsync(item.Id, cancellationToken);
        if (current is null) return MediaWriteResult.NotFound;
        if (current.Revision != item.Revision) return MediaWriteResult.VersionConflict;
        var result = await store.Media.UpdateOneAsync(
            media => media.Id == item.Id && media.Revision == item.Revision,
            Builders<MediaDocument>.Update
                .Set(media => media.Name, item.Name)
                .Set(media => media.Title, item.Title)
                .Set(media => media.AltText, item.AltText)
                .Set(media => media.Folder, item.Folder)
                .Set(media => media.Revision, checked(item.Revision + 1)),
            cancellationToken: cancellationToken);
        return result.MatchedCount == 0 ? MediaWriteResult.VersionConflict : MediaWriteResult.Success;
    }

    public async Task<MediaWriteResult> DeleteAsync(Guid id, long revision, CancellationToken cancellationToken = default)
    {
        var current = await FindDocumentAsync(id, cancellationToken);
        if (current is null) return MediaWriteResult.NotFound;
        if (current.Revision != revision) return MediaWriteResult.VersionConflict;
        var deleted = await store.Media.DeleteOneAsync(media => media.Id == id && media.Revision == revision, cancellationToken);
        if (deleted.DeletedCount == 0) return MediaWriteResult.VersionConflict;
        try { await store.MediaFiles.DeleteAsync(current.FileId, cancellationToken); }
        catch (Exception error) when (error is GridFSFileNotFoundException or MongoException)
        {
            logger.LogWarning(error, "Media {MediaId} was deleted but its file could not be removed.", id);
        }
        return MediaWriteResult.Success;
    }

    public async Task<MediaFile?> OpenAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var current = await FindDocumentAsync(id, cancellationToken);
        if (current is null) return null;
        try
        {
            var stream = await store.MediaFiles.OpenDownloadStreamAsync(
                current.FileId, new GridFSDownloadOptions { Seekable = true }, cancellationToken);
            return new MediaFile(current.ToContract(), stream);
        }
        catch (GridFSFileNotFoundException)
        {
            return null;
        }
    }
}
