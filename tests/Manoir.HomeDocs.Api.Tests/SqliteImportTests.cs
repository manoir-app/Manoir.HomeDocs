using System.Text;
using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Operations;
using Manoir.HomeDocs.Persistence.Mongo;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Manoir.HomeDocs.Api.Tests;

/// <summary>A data directory written by the former SQLite storage is imported once into Mongo.</summary>
public sealed class SqliteImportTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"homedocs-import-{Guid.NewGuid():N}");
    private readonly Guid parentId = Guid.NewGuid();
    private readonly Guid childId = Guid.NewGuid();
    private readonly Guid parentNode = Guid.NewGuid();
    private readonly Guid childNode = Guid.NewGuid();
    private readonly Guid mediaId = Guid.NewGuid();
    private ServiceProvider services = null!;

    private string DatabasePath => Path.Combine(root, "database", "homedocs.db");

    public Task InitializeAsync()
    {
        var database = TestMongo.Settings(root)["HomeDocs:Mongo:Database"];
        services = new ServiceCollection().AddHomeDocsMongo(_ => database).BuildServiceProvider();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        TestMongo.CleanUp(root);
    }

    [Fact]
    public async Task ImportsEverythingOnceAndLeavesTheSourceUntouched()
    {
        await WriteLegacyDataAsync("20261110181935_Devices");
        var sourceBytes = await File.ReadAllBytesAsync(DatabasePath);

        await services.InitializeHomeDocsAsync(root);
        await services.InitializeHomeDocsAsync(root);

        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var administrator = await provider.GetRequiredService<IAdministratorOperations>().FindByNormalizedUserNameAsync("ADMIN");
        Assert.Equal(new AdministratorCredentials("admin", "ADMIN", "password-hash", "pin-hash", "en"), administrator);

        var pages = provider.GetRequiredService<IContentPageOperations>();
        var parent = await pages.FindAsync(parentId);
        Assert.NotNull(parent);
        Assert.Equal("# Cuisine\n\nLe four est à gauche.", parent.Markdown);
        Assert.Equal(3, parent.Revision);
        Assert.Equal(["maison", "invites"], parent.Contexts);
        Assert.True(parent.IsPublished);
        Assert.Equal(2, (await pages.ListAsync()).Count);
        Assert.Equal(parentId, await pages.ResolvePublishedSlugAsync("ancienne-cuisine"));

        var tree = await provider.GetRequiredService<IPageTreeOperations>().ListAsync();
        Assert.Equal(2, tree.Count);
        Assert.Equal(parentNode, Assert.Single(tree, node => node.PageId == childId).ParentNodeId);

        var context = await provider.GetRequiredService<IUsageContextOperations>().FindAsync("invites");
        Assert.Equal(new UsageContext("invites", "Invités", parentNode), context);
        Assert.Equal(2, (await provider.GetRequiredService<IUsageContextOperations>().ListAsync()).Count);

        // The history is kept as it was: no baseline is added for a revision that already has its version.
        var versions = await provider.GetRequiredService<IContentHistoryOperations>().ListAsync(parentId);
        Assert.Equal([3L, 2L], versions.Select(version => version.Revision));
        Assert.Equal("ancienne-cuisine", versions[1].Slug);

        var media = await provider.GetRequiredService<IMediaOperations>().OpenAsync(mediaId);
        Assert.NotNull(media);
        await using (media.Content)
        {
            using var copy = new MemoryStream();
            await media.Content.CopyToAsync(copy);
            Assert.Equal(Png, copy.ToArray());
        }
        Assert.Equal("Plan", media.Item.Title);

        var theme = Assert.Single(await provider.GetRequiredService<IThemeOperations>().ListAsync());
        Assert.Equal("#112233", theme.Colors.Accent);
        Assert.Equal(2, theme.Revision);
        var profile = Assert.Single(await provider.GetRequiredService<IProfileSettingsOperations>().ListAsync());
        Assert.Equal("dark", profile.Theme.Mode);
        var device = Assert.Single(await provider.GetRequiredService<IDeviceOperations>().ListAsync());
        Assert.Equal(18, device.Override.FontSizePx);
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.Zero), device.LastSeenAt);

        var hits = await provider.GetRequiredService<ISearchOperations>().SearchAsync(
            new SearchQuery([[new SearchTerm("four", false)]]), "invites", false, 10);
        Assert.Equal(parentId, Assert.Single(hits).PageId);

        Assert.Equal(sourceBytes, await File.ReadAllBytesAsync(DatabasePath));
        Assert.True(File.Exists(Path.Combine(root, "media", mediaId.ToString("N") + ".bin")));
    }

    [Fact]
    public async Task OutdatedSchemaIsNotImported()
    {
        await WriteLegacyDataAsync("20261107213909_ContentHistory");
        await services.InitializeHomeDocsAsync(root);
        await using var scope = services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<IAdministratorOperations>().IsInitializedAsync());
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IContentPageOperations>().ListAsync());
    }

    [Fact]
    public async Task StorageThatAlreadyHoldsDataIsNotOverwritten()
    {
        await services.InitializeHomeDocsAsync();
        await using (var scope = services.CreateAsyncScope())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IAdministratorOperations>()
                .TryCreateInitialAsync(new("mongo", "MONGO", "mongo-hash")));
        }
        await WriteLegacyDataAsync("20261110181935_Devices");
        await services.InitializeHomeDocsAsync(root);
        await using var check = services.CreateAsyncScope();
        Assert.Null(await check.ServiceProvider.GetRequiredService<IAdministratorOperations>().FindByNormalizedUserNameAsync("ADMIN"));
        Assert.Empty(await check.ServiceProvider.GetRequiredService<IContentPageOperations>().ListAsync());
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    /// <summary>Writes the tables of the former schema, as EF Core stored them (Guids as upper-case text).</summary>
    private async Task WriteLegacyDataAsync(string lastMigration)
    {
        Directory.CreateDirectory(Path.Combine(root, "database"));
        Directory.CreateDirectory(Path.Combine(root, "content"));
        Directory.CreateDirectory(Path.Combine(root, "media"));
        var parentFile = Guid.NewGuid().ToString("N");
        var childFile = Guid.NewGuid().ToString("N");
        await File.WriteAllTextAsync(Path.Combine(root, "content", parentFile + ".md"), "# Cuisine\n\nLe four est à gauche.", Encoding.UTF8);
        await File.WriteAllTextAsync(Path.Combine(root, "content", childFile + ".md"), "# Four\n\nNotice.", Encoding.UTF8);
        await File.WriteAllBytesAsync(Path.Combine(root, "media", mediaId.ToString("N") + ".bin"), Png);

        await using var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE "__EFMigrationsHistory" ("MigrationId" TEXT PRIMARY KEY, "ProductVersion" TEXT NOT NULL);
            CREATE TABLE "Administrators" ("Id" INTEGER PRIMARY KEY, "UserName" TEXT, "NormalizedUserName" TEXT, "PasswordHash" TEXT, "PinHash" TEXT, "Language" TEXT, "Revision" INTEGER);
            CREATE TABLE "ContentPages" ("Id" TEXT PRIMARY KEY, "Title" TEXT, "Slug" TEXT, "Category" TEXT, "ContextsJson" TEXT, "RequiresAuthentication" INTEGER, "IsPublished" INTEGER, "FileId" TEXT, "Revision" INTEGER);
            CREATE TABLE "ContentPageRedirects" ("Slug" TEXT PRIMARY KEY, "PageId" TEXT);
            CREATE TABLE "PageTreeNodes" ("Id" TEXT PRIMARY KEY, "ParentNodeId" TEXT, "PageId" TEXT, "IsLink" INTEGER, "Position" INTEGER);
            CREATE TABLE "UsageContexts" ("Id" TEXT PRIMARY KEY, "Name" TEXT, "RootNodeId" TEXT);
            CREATE TABLE "ContentPageVersions" ("Id" INTEGER PRIMARY KEY, "PageId" TEXT, "Revision" INTEGER, "Event" TEXT, "Title" TEXT, "Slug" TEXT, "Category" TEXT, "ContextsJson" TEXT, "RequiresAuthentication" INTEGER, "IsPublished" INTEGER, "Markdown" TEXT, "SavedAtUnixMilliseconds" INTEGER, "RestoredFromRevision" INTEGER);
            CREATE TABLE "MediaItems" ("Id" TEXT PRIMARY KEY, "Name" TEXT, "Kind" TEXT, "ContentType" TEXT, "Size" INTEGER, "Title" TEXT, "AltText" TEXT, "Folder" TEXT, "CreatedAtUnixMilliseconds" INTEGER, "Revision" INTEGER);
            CREATE TABLE "Themes" ("Id" TEXT PRIMARY KEY, "Name" TEXT, "ColorScheme" TEXT, "DataJson" TEXT, "Revision" INTEGER);
            CREATE TABLE "ProfileSettings" ("ProfileId" TEXT PRIMARY KEY, "DataJson" TEXT, "Revision" INTEGER);
            CREATE TABLE "Devices" ("Id" TEXT PRIMARY KEY, "Name" TEXT, "IsActive" INTEGER, "LastSeenAt" TEXT, "OverrideJson" TEXT, "CustomCss" TEXT, "Revision" INTEGER);
            INSERT INTO "__EFMigrationsHistory" VALUES ($migration, '10.0.14');
            INSERT INTO "Administrators" VALUES (1, 'admin', 'ADMIN', 'password-hash', 'pin-hash', 'en', 4);
            INSERT INTO "ContentPages" VALUES ($parent, 'Cuisine', 'cuisine', 'piece', '["maison","invites"]', 0, 1, $parentFile, 3);
            INSERT INTO "ContentPages" VALUES ($child, 'Four', 'four', 'equipement', '[]', 0, 0, $childFile, 1);
            INSERT INTO "ContentPageRedirects" VALUES ('ancienne-cuisine', $parent);
            INSERT INTO "PageTreeNodes" VALUES ($parentNode, NULL, $parent, 0, 0);
            INSERT INTO "PageTreeNodes" VALUES ($childNode, $parentNode, $child, 0, 0);
            INSERT INTO "UsageContexts" VALUES ('maison', 'Maison', NULL);
            INSERT INTO "UsageContexts" VALUES ('invites', 'Invités', $parentNode);
            INSERT INTO "ContentPageVersions" VALUES (1, $parent, 2, 'edited', 'Cuisine', 'ancienne-cuisine', 'piece', '["maison"]', 0, 1, '# Avant', 1763600000000, NULL);
            INSERT INTO "ContentPageVersions" VALUES (2, $parent, 3, 'edited', 'Cuisine', 'cuisine', 'piece', '["maison","invites"]', 0, 1, '# Cuisine', 1763600100000, NULL);
            INSERT INTO "MediaItems" VALUES ($media, 'plan.png', 'image', 'image/png', 11, 'Plan', 'Le plan', 'Cuisine', 1763600000000, 1);
            INSERT INTO "Themes" VALUES ('maison', 'Maison', 'light', '{"Colors":{"Background":"#ffffff","Surface":"#ffffff","Text":"#000000","MutedText":"#555555","Accent":"#112233","AccentText":"#ffffff","Border":"#cccccc","Focus":"#0000ff"},"Style":{"FontFamily":"system","RadiusPx":4,"Shadow":"soft","IconSizePx":24}}', 2);
            INSERT INTO "ProfileSettings" VALUES ('desktop', '{"Theme":{"Mode":"dark","LightThemeId":"light","DarkThemeId":"dark"},"Layout":{"FontSizePx":16,"TypeScale":1.2,"SpacingScale":1,"MaxColumns":3,"CardSize":"comfortable","InteractionMode":"pointer","MinTargetPx":32,"ContentMaxWidthPx":960,"ShowTouchActions":false,"ShowPresentation":true}}', 1);
            INSERT INTO "Devices" VALUES ('cuisine-tablette', 'Tablette', 1, '2026-11-20T08:30:00.0000000+00:00', '{"FontSizePx":18}', '', 1);
            """;
        command.Parameters.AddWithValue("$migration", lastMigration);
        command.Parameters.AddWithValue("$parent", Text(parentId));
        command.Parameters.AddWithValue("$child", Text(childId));
        command.Parameters.AddWithValue("$parentNode", Text(parentNode));
        command.Parameters.AddWithValue("$childNode", Text(childNode));
        command.Parameters.AddWithValue("$media", Text(mediaId));
        command.Parameters.AddWithValue("$parentFile", parentFile);
        command.Parameters.AddWithValue("$childFile", childFile);
        await command.ExecuteNonQueryAsync();
    }

    private static string Text(Guid id) => id.ToString("D").ToUpperInvariant();
}
