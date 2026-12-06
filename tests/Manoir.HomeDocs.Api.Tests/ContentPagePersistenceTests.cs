using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Operations;
using Manoir.HomeDocs.Persistence.Mongo;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace Manoir.HomeDocs.Api.Tests;

public sealed class ContentPagePersistenceTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"homedocs-pages-{Guid.NewGuid():N}");
    private ServiceProvider services = null!;

    public async Task InitializeAsync()
    {
        services = CreateServices();
        await services.InitializeHomeDocsAsync();
        await using var scope = services.CreateAsyncScope();
        // The first start creates the default context.
        Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IUsageContextOperations>().FindAsync("maison"));
    }

    private ServiceProvider CreateServices()
    {
        var database = TestMongo.Settings(root)["HomeDocs:Mongo:Database"];
        return new ServiceCollection().AddHomeDocsMongo(_ => database).BuildServiceProvider();
    }

    public async Task DisposeAsync()
    {
        await services.DisposeAsync();
        TestMongo.CleanUp(root);
    }

    private async Task<T> Run<T>(Func<IContentPageOperations, Task<T>> action)
    {
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IContentPageOperations>());
    }

    private async Task<T> RunTree<T>(Func<IPageTreeOperations, Task<T>> action)
    {
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IPageTreeOperations>());
    }

    private static ContentPage New(string slug, bool published = false) =>
        new(Guid.NewGuid(), "Titre", slug, "page", ["maison"], true, published, "# Bonjour\nété", 1);

    [Fact]
    public async Task PageAndItsMarkdownAreStoredInOneDocument()
    {
        Assert.Empty(await RunTree(ops => ops.ListAsync()));
        var page = New("ma-page");
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page, true)));
        var stored = await Run(ops => ops.FindAsync(page.Id));
        Assert.NotNull(stored);
        Assert.Equal(page, stored with { Contexts = page.Contexts });
        Assert.Equal(page.Contexts, stored.Contexts);
        Assert.Single(await Run(ops => ops.ListAsync()));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync(page.Slug)));

        var document = await TestMongo.Database(root).GetCollection<BsonDocument>("HomeDocsPages")
            .Find(FilterDefinition<BsonDocument>.Empty).SingleAsync();
        Assert.Equal(page.Markdown, document["Markdown"].AsString);
        Assert.False(Directory.Exists(root), "Nothing is written to disk.");
    }

    [Fact]
    public async Task RenamesRedirectDirectlyAndReuseByDraftPermanentlyRemovesRedirect()
    {
        var page = New("un", true);
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page, true)));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page with { Slug = "deux" }, false)));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page with { Slug = "trois", Revision = 2 }, false)));
        Assert.Equal(page.Id, await Run(ops => ops.ResolvePublishedSlugAsync("un")));
        Assert.Equal(page.Id, await Run(ops => ops.ResolvePublishedSlugAsync("deux")));
        Assert.Equal(page.Id, await Run(ops => ops.ResolvePublishedSlugAsync("trois")));

        var draft = New("un");
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(draft, true)));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync("un")));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.DeleteAsync(draft.Id, 1)));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync("un")));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page with { Slug = "trois", Revision = 3, IsPublished = false }, false)));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync("deux")));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync("trois")));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.DeleteAsync(page.Id, 4)));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync("deux")));
    }

    [Fact]
    public async Task PublishedSlugSurvivesUnpublicationAndDraftEditsButReuseRemovesIt()
    {
        var page = New("initial", true);
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page, true)));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page with { IsPublished = false }, false)));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync("initial")));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page with { IsPublished = false, Revision = 2, Markdown = "draft" }, false)));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page with { IsPublished = false, Slug = "nouveau", Revision = 3 }, false)));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync("initial")));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page with { Slug = "nouveau", Revision = 4 }, false)));
        Assert.Equal(page.Id, await Run(ops => ops.ResolvePublishedSlugAsync("initial")));
        var reuse = New("initial");
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(reuse, true)));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync("initial")));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.DeleteAsync(reuse.Id, 1)));
        Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync("initial")));
    }

    [Fact]
    public async Task ConcurrentCreatesAndUpdatesDoNotOverwriteAndUseOptimisticRevisions()
    {
        var candidates = Enumerable.Range(0, 8).Select(_ => New("collision")).ToArray();
        var results = await Task.WhenAll(candidates.Select(page => Task.Run(() => Run(ops => ops.SaveAsync(page, true)))));
        Assert.Single(results, result => result == PageWriteResult.Success);
        Assert.Equal(7, results.Count(result => result == PageWriteResult.SlugConflict));
        var winner = candidates[Array.IndexOf(results, PageWriteResult.Success)];
        var updates = Enumerable.Range(0, 8).Select(i => winner with { Markdown = $"# version {i}" }).ToArray();
        var updateResults = await Task.WhenAll(updates.Select(page => Task.Run(() => Run(ops => ops.SaveAsync(page, false)))));
        Assert.Single(updateResults, result => result == PageWriteResult.Success);
        Assert.Equal(7, updateResults.Count(result => result == PageWriteResult.VersionConflict));
        var saved = await Run(ops => ops.FindAsync(winner.Id));
        Assert.Equal(2, saved!.Revision);
        Assert.Equal(updates[Array.IndexOf(updateResults, PageWriteResult.Success)].Markdown, saved.Markdown);
        Assert.Equal(PageWriteResult.VersionConflict, await Run(ops => ops.DeleteAsync(winner.Id, 1)));
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.DeleteAsync(winner.Id, 2)));
        Assert.Null(await Run(ops => ops.FindAsync(winner.Id)));
        Assert.Empty(await RunTree(ops => ops.ListAsync()));
    }

    [Fact]
    public async Task InvalidSlugsAreRefused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Run(ops => ops.SaveAsync(New("../escape"), true)));
        Assert.Empty(await Run(ops => ops.ListAsync()));
    }

    [Fact]
    public async Task RacingDeleteAndUpdateHaveExactlyOneWinner()
    {
        var page = New("race", true);
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page, true)));
        var update = Task.Run(() => Run(ops => ops.SaveAsync(page with { Markdown = "nouveau" }, false)));
        var delete = Task.Run(() => Run(ops => ops.DeleteAsync(page.Id, 1)));
        var results = await Task.WhenAll(update, delete);
        Assert.Single(results, result => result == PageWriteResult.Success);
        Assert.Contains(results, result => result is PageWriteResult.NotFound or PageWriteResult.VersionConflict);
        var saved = await Run(ops => ops.FindAsync(page.Id));
        if (saved is not null)
        {
            Assert.Equal(2, saved.Revision);
            Assert.Equal("nouveau", saved.Markdown);
        }
        else Assert.Null(await Run(ops => ops.ResolvePublishedSlugAsync(page.Slug)));
    }

    [Fact]
    public async Task PageLeftOutOfTheTreeByAnInterruptedWriteIsPlacedAtNextStart()
    {
        var page = New("orpheline");
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(page, true)));
        await TestMongo.Database(root).GetCollection<BsonDocument>("HomeDocsTreeNodes")
            .DeleteManyAsync(FilterDefinition<BsonDocument>.Empty);
        Assert.Empty(await RunTree(ops => ops.ListAsync()));

        await services.InitializeHomeDocsAsync();
        var node = Assert.Single(await RunTree(ops => ops.ListAsync()));
        Assert.Equal(page.Id, node.PageId);
        Assert.Null(node.ParentNodeId);
        Assert.False(node.IsLink);
    }

    [Fact]
    public async Task PageTreeSupportsPlacementLinksAndKeyboardReorderingWithoutCopies()
    {
        var parentPage = New("parent");
        var childPage = New("child");
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(parentPage, true)));
        var parentNode = Assert.Single(await RunTree(ops => ops.ListAsync()));
        Assert.Equal(parentPage.Id, parentNode.PageId);

        Assert.Equal(PageWriteResult.Success,
            await Run(ops => ops.SaveAsync(childPage, true, parentNodeId: parentNode.Id)));
        var nodes = await RunTree(ops => ops.ListAsync());
        var childNode = Assert.Single(nodes, node => node.PageId == childPage.Id);
        Assert.Equal(parentNode.Id, childNode.ParentNodeId);

        Assert.Equal(PageTreeResult.Success,
            await RunTree(ops => ops.CreateLinkAsync(parentPage.Id, childNode.Id)));
        nodes = await RunTree(ops => ops.ListAsync());
        var link = Assert.Single(nodes, node => node.IsLink);
        Assert.Equal(parentPage.Id, link.PageId);
        Assert.Equal(parentPage.Id, await RunTree(ops => ops.ResolveTargetPageAsync(link.Id)));
        Assert.Equal(2, (await Run(ops => ops.ListAsync())).Count);
        Assert.Equal(PageTreeResult.PageNotFound,
            await RunTree(ops => ops.CreateLinkAsync(Guid.NewGuid(), null)));
        Assert.Equal(PageTreeResult.InvalidMove,
            await RunTree(ops => ops.MoveAsync(parentNode.Id, link.Id, 0)));
        Assert.Equal(PageTreeResult.HasChildren,
            await RunTree(ops => ops.RemoveAsync(parentNode.Id)));
        Assert.Equal(PageTreeResult.Success,
            await RunTree(ops => ops.RemoveAsync(link.Id)));
        Assert.Equal(PageTreeResult.CannotRemovePageNode,
            await RunTree(ops => ops.RemoveAsync(childNode.Id)));
        Assert.Equal(PageWriteResult.Success,
            await Run(ops => ops.DeleteAsync(childPage.Id, 1)));

        var siblingPage = New("sibling");
        Assert.Equal(PageWriteResult.Success, await Run(ops => ops.SaveAsync(siblingPage, true)));
        var siblingNode = Assert.Single(await RunTree(ops => ops.ListAsync()),
            node => node.PageId == siblingPage.Id);
        Assert.Equal(PageTreeResult.Success,
            await RunTree(ops => ops.MoveAsync(siblingNode.Id, null, 0)));
        nodes = await RunTree(ops => ops.ListAsync());
        Assert.Equal(siblingNode.Id, nodes.OrderBy(node => node.Position).First().Id);
        Assert.Equal([0, 1], nodes.Where(node => node.ParentNodeId is null).Select(node => node.Position).Order());
        Assert.Equal(PageTreeResult.Success,
            await RunTree(ops => ops.MoveAsync(parentNode.Id, siblingNode.Id, 0)));
        Assert.Equal(PageTreeResult.InvalidMove,
            await RunTree(ops => ops.MoveAsync(siblingNode.Id, parentNode.Id, 0)));
    }
}
