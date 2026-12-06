using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Logic;
using Manoir.HomeDocs.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

public static class PersistenceServices
{
    /// <summary>
    /// Registers the Mongo storage and the logic. <paramref name="databaseName"/> returns the database to use,
    /// or null for the platform database (see <see cref="MaNoir.Core.DataAccess.MongoDbHelper"/>).
    /// </summary>
    public static IServiceCollection AddHomeDocsMongo(this IServiceCollection services, Func<IServiceProvider, string?> databaseName)
    {
        services.AddLogging();
        services.AddSingleton(provider => new HomeDocsMongoStore(databaseName(provider)));
        services.AddScoped<IAdministratorOperations, AdministratorMongoOperations>();
        services.AddScoped<IContentPageOperations, ContentPageMongoOperations>();
        services.AddScoped<IPageTreeOperations, PageTreeMongoOperations>();
        services.AddScoped<ISearchOperations, SearchMongoOperations>();
        services.AddScoped<IContentHistoryOperations, ContentHistoryMongoOperations>();
        services.AddScoped<IMediaOperations, MediaMongoOperations>();
        services.AddScoped<IUsageContextOperations, UsageContextMongoOperations>();
        services.AddScoped<IThemeOperations, ThemeMongoOperations>();
        services.AddScoped<IProfileSettingsOperations, ProfileSettingsMongoOperations>();
        services.AddScoped<IDeviceOperations, DeviceMongoOperations>();
        services.AddScoped<ContentHistoryLogic>();
        services.AddScoped<PageLinkLogic>();
        services.AddScoped<MediaLogic>();
        services.AddScoped<SearchLogic>();
        services.AddScoped<PageTreeLogic>();
        services.AddScoped<UsageContextLogic>();
        services.AddScoped<AppearanceLogic>();
        services.AddScoped<ContentPageLogic>();
        services.AddScoped<SetupLogic>();
        services.AddScoped<AdministratorLogic>();
        services.AddScoped<DemoDataLogic>();
        return services;
    }

    /// <summary>
    /// Prepares the storage at startup: indexes, the one-shot import of a former SQLite data directory
    /// (<paramref name="legacyDataPath"/>, when given), the default context, then the derived data
    /// (tree placement of every page, search index, history baseline).
    /// </summary>
    public static async Task InitializeHomeDocsAsync(
        this IServiceProvider services,
        string? legacyDataPath = null,
        CancellationToken cancellationToken = default)
    {
        var store = services.GetRequiredService<HomeDocsMongoStore>();
        var loggerFactory = services.GetRequiredService<ILoggerFactory>();
        await store.EnsureIndexesAsync(cancellationToken);
        if (legacyDataPath is not null)
            await new SqliteImport(store, loggerFactory.CreateLogger<SqliteImport>()).RunAsync(legacyDataPath, cancellationToken);

        await using var scope = services.CreateAsyncScope();
        await EnsureDefaultContextAsync(scope.ServiceProvider, cancellationToken);
        var logger = loggerFactory.CreateLogger("Manoir.HomeDocs.Storage");
        await RunDerivedStepAsync(logger, "Pages missing from the tree could not be placed.",
            () => EnsureTreePlacementAsync(store, cancellationToken));
        await RunDerivedStepAsync(logger, "The search index could not be rebuilt; search results may be incomplete.",
            () => MongoSearchIndex.RebuildAsync(store, cancellationToken));
        await RunDerivedStepAsync(logger, "The page history baseline could not be created.",
            () => MongoContentHistory.EnsureBaselineAsync(store, cancellationToken));
    }

    /// <summary>A manual that has no context cannot be opened: the first start creates the default one.</summary>
    private static async Task EnsureDefaultContextAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var contexts = services.GetRequiredService<IUsageContextOperations>();
        if ((await contexts.ListAsync(cancellationToken)).Count > 0) return;
        await contexts.SaveAsync(
            null,
            new UsageContext(UsageContextLogic.DefaultContextId, UsageContextLogic.DefaultContextName, null),
            cancellationToken);
    }

    /// <summary>
    /// Every page has exactly one own node. A write interrupted between the page and its node leaves a page
    /// out of the tree: it is placed at the end of the root.
    /// </summary>
    private static async Task EnsureTreePlacementAsync(HomeDocsMongoStore store, CancellationToken cancellationToken)
    {
        using var gate = await store.LockAsync(cancellationToken);
        var placed = (await store.TreeNodes.Find(node => !node.IsLink).Project(node => node.PageId).ToListAsync(cancellationToken))
            .ToHashSet();
        var missing = (await store.Pages.Find(FilterDefinition<PageDocument>.Empty).Project(page => page.Id).ToListAsync(cancellationToken))
            .Where(id => !placed.Contains(id)).ToList();
        if (missing.Count == 0) return;
        var position = (int)await store.TreeNodes.CountDocumentsAsync(node => node.ParentNodeId == null, cancellationToken: cancellationToken);
        await store.TreeNodes.InsertManyAsync(missing.Select(pageId => new TreeNodeDocument
        {
            Id = Guid.NewGuid(),
            ParentNodeId = null,
            PageId = pageId,
            IsLink = false,
            Position = position++
        }), cancellationToken: cancellationToken);
    }

    private static async Task RunDerivedStepAsync(ILogger logger, string failure, Func<Task> step)
    {
        try
        {
            await step();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogError(error, "{Failure}", failure);
        }
    }
}
