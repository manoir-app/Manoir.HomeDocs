using MaNoir.Core.DataAccess;
using MongoDB.Driver;
using MongoDB.Driver.GridFS;

namespace Manoir.HomeDocs.Persistence.Mongo;

/// <summary>
/// The HomeDocs collections. The connection comes from <see cref="MongoDbHelper"/> (MONGODB_CONNECTIONSTRING,
/// or MONGODB_SERVICE_HOST and MONGODB_SERVICE_PORT) and the database is the platform one unless another is named.
/// Every collection is prefixed with HomeDocs so that it cannot collide with another Manoir module.
/// </summary>
public sealed class HomeDocsMongoStore
{
    public HomeDocsMongoStore(string? databaseName = null)
    {
        var helper = new MongoDbHelper();
        Database = string.IsNullOrWhiteSpace(databaseName)
            ? helper.Database
            : helper.Database.Client.GetDatabase(databaseName);
        Administrators = Database.GetCollection<AdministratorDocument>("HomeDocsAdministrators");
        Pages = Database.GetCollection<PageDocument>("HomeDocsPages");
        Redirects = Database.GetCollection<PageRedirectDocument>("HomeDocsPageRedirects");
        TreeNodes = Database.GetCollection<TreeNodeDocument>("HomeDocsTreeNodes");
        Contexts = Database.GetCollection<UsageContextDocument>("HomeDocsContexts");
        Versions = Database.GetCollection<PageVersionDocument>("HomeDocsPageVersions");
        Media = Database.GetCollection<MediaDocument>("HomeDocsMedia");
        MediaFiles = new GridFSBucket(Database, new GridFSBucketOptions { BucketName = "HomeDocsMediaFiles" });
        Themes = Database.GetCollection<ThemeDocument>("HomeDocsThemes");
        ProfileSettings = Database.GetCollection<ProfileSettingsDocument>("HomeDocsProfileSettings");
        Devices = Database.GetCollection<DeviceDocument>("HomeDocsDevices");
        SearchEntries = Database.GetCollection<SearchEntryDocument>("HomeDocsSearchEntries");
        Maintenance = Database.GetCollection<MaintenanceDocument>("HomeDocsMaintenance");
    }

    public IMongoDatabase Database { get; }

    /// <summary>
    /// Serializes the writes that touch several documents (pages, tree, contexts). Mongo has no
    /// multi-document atomicity without a replica set, so one HomeDocs process is the only writer.
    /// </summary>
    internal SemaphoreSlim WriteGate { get; } = new(1, 1);

    internal IMongoCollection<AdministratorDocument> Administrators { get; }
    internal IMongoCollection<PageDocument> Pages { get; }
    internal IMongoCollection<PageRedirectDocument> Redirects { get; }
    internal IMongoCollection<TreeNodeDocument> TreeNodes { get; }
    internal IMongoCollection<UsageContextDocument> Contexts { get; }
    internal IMongoCollection<PageVersionDocument> Versions { get; }
    internal IMongoCollection<MediaDocument> Media { get; }
    internal IGridFSBucket MediaFiles { get; }
    internal IMongoCollection<ThemeDocument> Themes { get; }
    internal IMongoCollection<ProfileSettingsDocument> ProfileSettings { get; }
    internal IMongoCollection<DeviceDocument> Devices { get; }
    internal IMongoCollection<SearchEntryDocument> SearchEntries { get; }
    internal IMongoCollection<MaintenanceDocument> Maintenance { get; }

    internal async Task<IDisposable> LockAsync(CancellationToken cancellationToken)
    {
        await WriteGate.WaitAsync(cancellationToken);
        return new Releaser(WriteGate);
    }

    internal async Task EnsureIndexesAsync(CancellationToken cancellationToken)
    {
        await Pages.Indexes.CreateOneAsync(new CreateIndexModel<PageDocument>(
            Builders<PageDocument>.IndexKeys.Ascending(page => page.Slug),
            new CreateIndexOptions { Unique = true, Name = "Slug_unique" }), cancellationToken: cancellationToken);
        await TreeNodes.Indexes.CreateOneAsync(new CreateIndexModel<TreeNodeDocument>(
            Builders<TreeNodeDocument>.IndexKeys.Ascending(node => node.ParentNodeId).Ascending(node => node.Position),
            new CreateIndexOptions { Name = "Parent_Position" }), cancellationToken: cancellationToken);
        await TreeNodes.Indexes.CreateOneAsync(new CreateIndexModel<TreeNodeDocument>(
            Builders<TreeNodeDocument>.IndexKeys.Ascending(node => node.PageId),
            new CreateIndexOptions { Name = "PageId" }), cancellationToken: cancellationToken);
        await Versions.Indexes.CreateOneAsync(new CreateIndexModel<PageVersionDocument>(
            Builders<PageVersionDocument>.IndexKeys.Ascending(version => version.PageId).Ascending(version => version.Revision),
            new CreateIndexOptions { Unique = true, Name = "Page_Revision_unique" }), cancellationToken: cancellationToken);
        await Media.Indexes.CreateOneAsync(new CreateIndexModel<MediaDocument>(
            Builders<MediaDocument>.IndexKeys.Ascending(media => media.Folder),
            new CreateIndexOptions { Name = "Folder" }), cancellationToken: cancellationToken);
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0) gate.Release();
        }
    }
}
