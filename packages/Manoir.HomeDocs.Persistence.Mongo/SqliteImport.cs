using System.Globalization;
using System.Text;
using System.Text.Json;
using Manoir.HomeDocs.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

/// <summary>
/// One-shot import of a data directory written by the former SQLite storage (database/homedocs.db, the
/// Markdown files of content/ and the media files of media/). It runs only while the Mongo storage is empty,
/// reads everything before writing anything, keeps ids, revisions, tree positions and history, and never
/// changes the source directory. A marker document records that it was done.
/// </summary>
internal sealed class SqliteImport(HomeDocsMongoStore store, ILogger<SqliteImport> logger)
{
    public const string MarkerId = "sqlite-import";
    private const string LatestMigration = "20261110181935_Devices";

    private sealed record ThemeData(ThemeColors Colors, ThemeStyle Style);

    private sealed record ProfileData(ThemeSelection Theme, ProfileLayout Layout);

    private sealed class Snapshot
    {
        public List<AdministratorDocument> Administrators { get; } = [];
        public List<PageDocument> Pages { get; } = [];
        public List<PageRedirectDocument> Redirects { get; } = [];
        public List<TreeNodeDocument> TreeNodes { get; } = [];
        public List<UsageContextDocument> Contexts { get; } = [];
        public List<PageVersionDocument> Versions { get; } = [];
        public List<(MediaDocument Media, byte[] Content)> Media { get; } = [];
        public List<ThemeDocument> Themes { get; } = [];
        public List<ProfileSettingsDocument> ProfileSettings { get; } = [];
        public List<DeviceDocument> Devices { get; } = [];
    }

    public async Task RunAsync(string dataPath, CancellationToken cancellationToken)
    {
        var databasePath = Path.Combine(dataPath, "database", "homedocs.db");
        if (!File.Exists(databasePath)) return;
        if (await store.Maintenance.Find(item => item.Id == MarkerId).AnyAsync(cancellationToken)) return;
        if (await store.Administrators.Find(FilterDefinition<AdministratorDocument>.Empty).AnyAsync(cancellationToken) ||
            await store.Pages.Find(FilterDefinition<PageDocument>.Empty).AnyAsync(cancellationToken))
        {
            logger.LogWarning(
                "A former SQLite database was found at {Path} but the Mongo storage already holds data: it is not imported.",
                databasePath);
            return;
        }

        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
        Snapshot snapshot;
        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync(cancellationToken);
            if (!await HasLatestSchemaAsync(connection, cancellationToken))
            {
                logger.LogError(
                    "The former SQLite database at {Path} is not at the last schema ({Migration}): start the last SQLite " +
                    "version of HomeDocs once to upgrade it, then this version to import it.",
                    databasePath, LatestMigration);
                return;
            }
            snapshot = await ReadAsync(connection, dataPath, cancellationToken);
        }

        await WriteAsync(snapshot, cancellationToken);
        await store.Maintenance.InsertOneAsync(new MaintenanceDocument
        {
            Id = MarkerId,
            DoneAtUnixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Detail = $"{snapshot.Pages.Count} pages, {snapshot.Media.Count} media from {databasePath}"
        }, cancellationToken: cancellationToken);
        logger.LogInformation(
            "Imported the former SQLite data directory {Path}: {Pages} pages, {Media} media, {Versions} versions.",
            dataPath, snapshot.Pages.Count, snapshot.Media.Count, snapshot.Versions.Count);
    }

    private static async Task<bool> HasLatestSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = '__EFMigrationsHistory'";
        if (Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) == 0) return false;
        command.CommandText = "SELECT COUNT(*) FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = $migration";
        command.Parameters.AddWithValue("$migration", LatestMigration);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) == 1;
    }

    private async Task<Snapshot> ReadAsync(SqliteConnection connection, string dataPath, CancellationToken cancellationToken)
    {
        var snapshot = new Snapshot();
        await ForEachAsync(connection,
            "SELECT \"Id\", \"UserName\", \"NormalizedUserName\", \"PasswordHash\", \"PinHash\", \"Language\", \"Revision\" FROM \"Administrators\"",
            row => snapshot.Administrators.Add(new AdministratorDocument
            {
                Id = row.GetInt32(0),
                UserName = row.GetString(1),
                NormalizedUserName = row.GetString(2),
                PasswordHash = row.GetString(3),
                PinHash = row.IsDBNull(4) ? null : row.GetString(4),
                Language = row.GetString(5),
                Revision = row.GetInt64(6)
            }), cancellationToken);

        var contentRoot = Path.Combine(dataPath, "content");
        await ForEachAsync(connection,
            "SELECT \"Id\", \"Title\", \"Slug\", \"Category\", \"ContextsJson\", \"RequiresAuthentication\", \"IsPublished\", \"FileId\", \"Revision\" FROM \"ContentPages\"",
            row =>
            {
                var fileId = row.GetString(7);
                if (!Guid.TryParseExact(fileId, "N", out var parsed) || parsed.ToString("N") != fileId)
                    throw new InvalidDataException($"Invalid content file identifier {fileId} in the former SQLite database.");
                var path = Path.Combine(contentRoot, fileId + ".md");
                if (!File.Exists(path))
                    throw new InvalidDataException($"The Markdown file {path} of page {row.GetString(2)} is missing: nothing was imported.");
                snapshot.Pages.Add(new PageDocument
                {
                    Id = ReadGuid(row, 0),
                    Title = row.GetString(1),
                    Slug = row.GetString(2),
                    Category = row.GetString(3),
                    Contexts = ReadContexts(row.GetString(4)),
                    RequiresAuthentication = row.GetBoolean(5),
                    IsPublished = row.GetBoolean(6),
                    Markdown = File.ReadAllText(path, Encoding.UTF8),
                    Revision = row.GetInt64(8)
                });
            }, cancellationToken);

        await ForEachAsync(connection, "SELECT \"Slug\", \"PageId\" FROM \"ContentPageRedirects\"",
            row => snapshot.Redirects.Add(new PageRedirectDocument { Slug = row.GetString(0), PageId = ReadGuid(row, 1) }),
            cancellationToken);

        await ForEachAsync(connection, "SELECT \"Id\", \"ParentNodeId\", \"PageId\", \"IsLink\", \"Position\" FROM \"PageTreeNodes\"",
            row => snapshot.TreeNodes.Add(new TreeNodeDocument
            {
                Id = ReadGuid(row, 0),
                ParentNodeId = row.IsDBNull(1) ? null : ReadGuid(row, 1),
                PageId = ReadGuid(row, 2),
                IsLink = row.GetBoolean(3),
                Position = row.GetInt32(4)
            }), cancellationToken);

        await ForEachAsync(connection, "SELECT \"Id\", \"Name\", \"RootNodeId\" FROM \"UsageContexts\"",
            row => snapshot.Contexts.Add(new UsageContextDocument
            {
                Id = row.GetString(0),
                Name = row.GetString(1),
                RootNodeId = row.IsDBNull(2) ? null : ReadGuid(row, 2)
            }), cancellationToken);

        await ForEachAsync(connection,
            "SELECT \"PageId\", \"Revision\", \"Event\", \"Title\", \"Slug\", \"Category\", \"ContextsJson\", \"RequiresAuthentication\", " +
            "\"IsPublished\", \"Markdown\", \"SavedAtUnixMilliseconds\", \"RestoredFromRevision\" FROM \"ContentPageVersions\"",
            row => snapshot.Versions.Add(new PageVersionDocument
            {
                PageId = ReadGuid(row, 0),
                Revision = row.GetInt64(1),
                Event = row.GetString(2),
                Title = row.GetString(3),
                Slug = row.GetString(4),
                Category = row.GetString(5),
                Contexts = ReadContexts(row.GetString(6)),
                RequiresAuthentication = row.GetBoolean(7),
                IsPublished = row.GetBoolean(8),
                Markdown = row.GetString(9),
                SavedAtUnixMilliseconds = row.GetInt64(10),
                RestoredFromRevision = row.IsDBNull(11) ? null : row.GetInt64(11)
            }), cancellationToken);

        var mediaRoot = Path.Combine(dataPath, "media");
        await ForEachAsync(connection,
            "SELECT \"Id\", \"Name\", \"Kind\", \"ContentType\", \"Size\", \"Title\", \"AltText\", \"Folder\", \"CreatedAtUnixMilliseconds\", \"Revision\" FROM \"MediaItems\"",
            row =>
            {
                var id = ReadGuid(row, 0);
                var path = Path.Combine(mediaRoot, id.ToString("N") + ".bin");
                if (!File.Exists(path))
                {
                    logger.LogWarning("The file {Path} of media {Name} is missing: this media is not imported.", path, row.GetString(1));
                    return;
                }
                snapshot.Media.Add((new MediaDocument
                {
                    Id = id,
                    Name = row.GetString(1),
                    Kind = row.GetString(2),
                    ContentType = row.GetString(3),
                    Size = row.GetInt64(4),
                    Title = row.GetString(5),
                    AltText = row.GetString(6),
                    Folder = row.GetString(7),
                    CreatedAtUnixMilliseconds = row.GetInt64(8),
                    Revision = row.GetInt64(9)
                }, File.ReadAllBytes(path)));
            }, cancellationToken);

        await ForEachAsync(connection, "SELECT \"Id\", \"Name\", \"ColorScheme\", \"DataJson\", \"Revision\" FROM \"Themes\"",
            row =>
            {
                var data = JsonSerializer.Deserialize<ThemeData>(row.GetString(3))
                    ?? throw new InvalidDataException($"Theme {row.GetString(0)} is unreadable.");
                snapshot.Themes.Add(new ThemeDocument
                {
                    Id = row.GetString(0),
                    Name = row.GetString(1),
                    ColorScheme = row.GetString(2),
                    Colors = ThemeColorsDocument.From(data.Colors),
                    Style = ThemeStyleDocument.From(data.Style),
                    Revision = row.GetInt64(4)
                });
            }, cancellationToken);

        await ForEachAsync(connection, "SELECT \"ProfileId\", \"DataJson\", \"Revision\" FROM \"ProfileSettings\"",
            row =>
            {
                var data = JsonSerializer.Deserialize<ProfileData>(row.GetString(1))
                    ?? throw new InvalidDataException($"Profile {row.GetString(0)} is unreadable.");
                snapshot.ProfileSettings.Add(new ProfileSettingsDocument
                {
                    ProfileId = row.GetString(0),
                    Theme = ThemeSelectionDocument.From(data.Theme),
                    Layout = ProfileLayoutDocument.From(data.Layout),
                    Revision = row.GetInt64(2)
                });
            }, cancellationToken);

        await ForEachAsync(connection,
            "SELECT \"Id\", \"Name\", \"IsActive\", \"LastSeenAt\", \"OverrideJson\", \"CustomCss\", \"Revision\" FROM \"Devices\"",
            row => snapshot.Devices.Add(new DeviceDocument
            {
                Id = row.GetString(0),
                Name = row.GetString(1),
                IsActive = row.GetBoolean(2),
                LastSeenAtUnixMilliseconds = row.IsDBNull(3)
                    ? null
                    : DateTimeOffset.Parse(row.GetString(3), CultureInfo.InvariantCulture).ToUnixTimeMilliseconds(),
                Override = DeviceOverrideDocument.From(JsonSerializer.Deserialize<DeviceOverride>(row.GetString(4)) ?? new DeviceOverride()),
                CustomCss = row.GetString(5),
                Revision = row.GetInt64(6)
            }), cancellationToken);

        return snapshot;
    }

    private async Task WriteAsync(Snapshot snapshot, CancellationToken cancellationToken)
    {
        foreach (var (media, content) in snapshot.Media)
            media.FileId = await MediaMongoOperations.UploadAsync(store, media.Id, media.ContentType, content, cancellationToken);
        await InsertAsync(store.Contexts, snapshot.Contexts, cancellationToken);
        await InsertAsync(store.Pages, snapshot.Pages, cancellationToken);
        await InsertAsync(store.Redirects, snapshot.Redirects, cancellationToken);
        await InsertAsync(store.TreeNodes, snapshot.TreeNodes, cancellationToken);
        await InsertAsync(store.Versions, snapshot.Versions, cancellationToken);
        await InsertAsync(store.Media, snapshot.Media.Select(item => item.Media).ToList(), cancellationToken);
        await InsertAsync(store.Themes, snapshot.Themes, cancellationToken);
        await InsertAsync(store.ProfileSettings, snapshot.ProfileSettings, cancellationToken);
        await InsertAsync(store.Devices, snapshot.Devices, cancellationToken);
        // Last: an administrator in Mongo is what tells the next start that the storage is no longer empty.
        await InsertAsync(store.Administrators, snapshot.Administrators, cancellationToken);
    }

    private static async Task InsertAsync<T>(IMongoCollection<T> collection, IReadOnlyCollection<T> documents, CancellationToken cancellationToken)
    {
        if (documents.Count > 0) await collection.InsertManyAsync(documents, cancellationToken: cancellationToken);
    }

    private static async Task ForEachAsync(
        SqliteConnection connection, string sql, Action<SqliteDataReader> read, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken)) read(reader);
    }

    private static Guid ReadGuid(SqliteDataReader row, int ordinal) => Guid.Parse(row.GetString(ordinal));

    private static List<string> ReadContexts(string json) =>
        [.. JsonSerializer.Deserialize<string[]>(json) ?? throw new InvalidDataException("Invalid stored contexts.")];
}
