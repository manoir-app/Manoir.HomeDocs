using Manoir.HomeDocs.Contracts;
using Manoir.HomeDocs.Operations;
using MongoDB.Driver;

namespace Manoir.HomeDocs.Persistence.Mongo;

internal sealed class PageTreeMongoOperations(HomeDocsMongoStore store) : IPageTreeOperations
{
    public async Task<IReadOnlyList<PageTreeNode>> ListAsync(CancellationToken cancellationToken = default)
    {
        var nodes = await store.TreeNodes.Find(FilterDefinition<TreeNodeDocument>.Empty).ToListAsync(cancellationToken);
        var pages = (await store.Pages.Find(FilterDefinition<PageDocument>.Empty)
                .Project(page => new { page.Id, page.Title, page.Slug })
                .ToListAsync(cancellationToken))
            .ToDictionary(page => page.Id);
        return nodes
            .Where(node => pages.ContainsKey(node.PageId))
            .OrderBy(node => node.ParentNodeId is null ? 0 : 1)
            .ThenBy(node => SortKey(node.ParentNodeId), StringComparer.Ordinal)
            .ThenBy(node => node.Position)
            .ThenBy(node => SortKey(node.Id), StringComparer.Ordinal)
            .Select(node => new PageTreeNode(
                node.Id,
                node.ParentNodeId,
                node.PageId,
                pages[node.PageId].Title,
                pages[node.PageId].Slug,
                node.IsLink,
                node.Position))
            .ToList();
    }

    public async Task<Guid?> ResolveTargetPageAsync(Guid nodeId, CancellationToken cancellationToken = default)
    {
        var node = await store.TreeNodes.Find(item => item.Id == nodeId).SingleOrDefaultAsync(cancellationToken);
        return node?.PageId;
    }

    public async Task<PageTreeResult> CreateLinkAsync(Guid pageId, Guid? parentNodeId, CancellationToken cancellationToken = default)
    {
        using var gate = await store.LockAsync(cancellationToken);
        if (!await store.Pages.Find(page => page.Id == pageId).AnyAsync(cancellationToken))
            return PageTreeResult.PageNotFound;
        if (parentNodeId is not null && !await store.TreeNodes.Find(node => node.Id == parentNodeId).AnyAsync(cancellationToken))
            return PageTreeResult.ParentNotFound;

        var position = await store.TreeNodes.CountDocumentsAsync(node => node.ParentNodeId == parentNodeId,
            cancellationToken: cancellationToken);
        await store.TreeNodes.InsertOneAsync(new TreeNodeDocument
        {
            Id = Guid.NewGuid(),
            ParentNodeId = parentNodeId,
            PageId = pageId,
            IsLink = true,
            Position = checked((int)position)
        }, cancellationToken: cancellationToken);
        return PageTreeResult.Success;
    }

    public async Task<PageTreeResult> MoveAsync(Guid nodeId, Guid? parentNodeId, int position, CancellationToken cancellationToken = default)
    {
        using var gate = await store.LockAsync(cancellationToken);
        var nodes = await store.TreeNodes.Find(FilterDefinition<TreeNodeDocument>.Empty).ToListAsync(cancellationToken);
        var node = nodes.SingleOrDefault(item => item.Id == nodeId);
        if (node is null) return PageTreeResult.NodeNotFound;
        if (parentNodeId is not null && nodes.All(item => item.Id != parentNodeId)) return PageTreeResult.ParentNotFound;
        if (!CanMove(nodes, nodeId, parentNodeId)) return PageTreeResult.InvalidMove;

        var oldParentId = node.ParentNodeId;
        var oldSiblings = Ordered(nodes.Where(item => item.ParentNodeId == oldParentId && item.Id != nodeId));
        var newSiblings = oldParentId == parentNodeId
            ? oldSiblings
            : Ordered(nodes.Where(item => item.ParentNodeId == parentNodeId));
        newSiblings.Insert(Math.Clamp(position, 0, newSiblings.Count), node);
        node.ParentNodeId = parentNodeId;

        var changes = new List<WriteModel<TreeNodeDocument>>();
        AddPositions(changes, newSiblings);
        if (oldParentId != parentNodeId) AddPositions(changes, oldSiblings);
        changes.Add(new UpdateOneModel<TreeNodeDocument>(
            Builders<TreeNodeDocument>.Filter.Eq(item => item.Id, nodeId),
            Builders<TreeNodeDocument>.Update.Set(item => item.ParentNodeId, parentNodeId)));
        await store.TreeNodes.BulkWriteAsync(changes, new BulkWriteOptions { IsOrdered = true }, cancellationToken);
        return PageTreeResult.Success;
    }

    public async Task<PageTreeResult> RemoveAsync(Guid nodeId, CancellationToken cancellationToken = default)
    {
        using var gate = await store.LockAsync(cancellationToken);
        var node = await store.TreeNodes.Find(item => item.Id == nodeId).SingleOrDefaultAsync(cancellationToken);
        if (node is null) return PageTreeResult.NodeNotFound;
        if (await store.TreeNodes.Find(child => child.ParentNodeId == nodeId).AnyAsync(cancellationToken))
            return PageTreeResult.HasChildren;
        if (!node.IsLink) return PageTreeResult.CannotRemovePageNode;
        if (await store.Contexts.Find(item => item.RootNodeId == nodeId).AnyAsync(cancellationToken))
            return PageTreeResult.RootInUse;

        await store.TreeNodes.DeleteOneAsync(item => item.Id == nodeId, cancellationToken);
        await RenumberAsync(store, node.ParentNodeId, cancellationToken);
        return PageTreeResult.Success;
    }

    /// <summary>Gives the children of a parent the positions 0..n-1, keeping their order.</summary>
    internal static async Task RenumberAsync(HomeDocsMongoStore store, Guid? parentNodeId, CancellationToken cancellationToken)
    {
        var siblings = Ordered(await store.TreeNodes.Find(node => node.ParentNodeId == parentNodeId).ToListAsync(cancellationToken));
        var changes = new List<WriteModel<TreeNodeDocument>>();
        AddPositions(changes, siblings);
        if (changes.Count > 0)
            await store.TreeNodes.BulkWriteAsync(changes, new BulkWriteOptions { IsOrdered = true }, cancellationToken);
    }

    private static List<TreeNodeDocument> Ordered(IEnumerable<TreeNodeDocument> nodes) =>
        nodes.OrderBy(item => item.Position).ThenBy(item => SortKey(item.Id), StringComparer.Ordinal).ToList();

    private static void AddPositions(List<WriteModel<TreeNodeDocument>> changes, IReadOnlyList<TreeNodeDocument> nodes)
    {
        for (var index = 0; index < nodes.Count; index++)
        {
            if (nodes[index].Position == index) continue;
            nodes[index].Position = index;
            changes.Add(new UpdateOneModel<TreeNodeDocument>(
                Builders<TreeNodeDocument>.Filter.Eq(item => item.Id, nodes[index].Id),
                Builders<TreeNodeDocument>.Update.Set(item => item.Position, index)));
        }
    }

    private static bool CanMove(IReadOnlyCollection<TreeNodeDocument> nodes, Guid nodeId, Guid? parentNodeId)
    {
        var byId = nodes.ToDictionary(node => node.Id);
        var visited = new HashSet<Guid>();
        var current = parentNodeId;
        while (current is not null)
        {
            if (current == nodeId || !visited.Add(current.Value) || !byId.TryGetValue(current.Value, out var parent))
                return false;
            current = parent.ParentNodeId;
        }
        return true;
    }

    /// <summary>The former storage sorted identifiers as upper-case text; keep the same order.</summary>
    private static string SortKey(Guid? id) => id?.ToString("D").ToUpperInvariant() ?? string.Empty;
}
