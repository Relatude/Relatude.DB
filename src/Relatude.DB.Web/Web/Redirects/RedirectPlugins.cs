using System.Runtime.CompilerServices;
using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer;
using Relatude.DB.Transactions;
using Relatude.DB.Web.Models;

namespace Relatude.DB.Web;

/// <summary>Keeps a redirect's key in step with its address, site and match, and has what is kept in memory read again when one is written.</summary>
internal sealed class RedirectKeyPlugin : NodeTransactionPlugin<IRedirect> {
    string keyOf(string? name, RedirectMatch match, Guid site) {
        if (match == RedirectMatch.Exact && string.IsNullOrWhiteSpace(name)) return ""; // nothing to find it by yet
        var roots = SiteRoots.Registered(Database);
        return RedirectKeys.KeyOf(name, match, site, host => roots?.SiteOf(host)?.Site);
    }

    public override void OnBeforeNodeAction(NodeKey nodeKey, NodeOperation operation, Transaction transaction, NodeHelper<IRedirect> helper) {
        if (operation is NodeOperation.DeleteOrFail or NodeOperation.DeleteIfExists or NodeOperation.ReIndex or NodeOperation.ChangeType) return;
        var redirect = helper.GetNode();
        var key = keyOf(redirect.Name, redirect.Match, redirect.Site);
        if (key != (redirect.Key ?? "")) helper.SetProperty(r => r.Key, key);
    }

    public override void OnBeforePropertyAction(NodeKey nodeKey, Guid[] propertyIds, NodePropertyOperation operation, object[]? values, Transaction transaction, PropertyHelper<IRedirect> helper) {
        if (values == null && operation != NodePropertyOperation.Reset) return;
        var keyId = helper.GetPropertyId(nameof(IRedirect.Key));
        var matchId = helper.GetPropertyId(nameof(IRedirect.Match));
        var siteId = helper.GetPropertyId(nameof(IRedirect.Site));
        string? name = null;
        RedirectMatch? match = null;
        Guid? site = null;
        var any = false;
        for (var i = 0; i < propertyIds.Length; i++) {
            var value = operation != NodePropertyOperation.Reset && i < values!.Length ? values[i] : null;
            if (propertyIds[i] == NodeConstants.NamePropertyId) { name = value as string ?? ""; any = true; }
            else if (propertyIds[i] == matchId) { match = matchOf(value); any = true; }
            else if (propertyIds[i] == siteId) { site = guidOf(value); any = true; }
        }
        if (!any) return;
        var id = nodeKey.HasGuid ? nodeKey.Guid : Database.Datastore.GetGuid(nodeKey.Int);
        var stored = helper.GetNodes([id]).FirstOrDefault();
        var key = keyOf(name ?? stored?.Name, match ?? stored?.Match ?? RedirectMatch.Exact, site ?? stored?.Site ?? Guid.Empty);
        if (key != (stored?.Key ?? "")) transaction.UpdateIfDifferentProperty(id, keyId, key);
    }

    static RedirectMatch matchOf(object? value) => value switch {
        RedirectMatch m => m,
        int i => (RedirectMatch)i,
        long l => (RedirectMatch)l,
        string s when Enum.TryParse<RedirectMatch>(s, true, out var m) => m,
        _ => RedirectMatch.Exact,
    };

    static Guid guidOf(object? value) => value switch {
        Guid g => g,
        string s when Guid.TryParse(s, out var g) => g,
        _ => Guid.Empty,
    };

    public override void OnAfterNodeAction(NodeKey nodeId, NodeOperation operation, ResultingOperation resultingOperation) => changed(nodeId);
    public override void OnAfterPropertyAction(NodeKey nodeId, Guid[] propertyIds, NodePropertyOperation operation) => changed(nodeId);

    void changed(NodeKey id) {
        if (Redirects.Of(Database) is not { } redirects) return;
        string? key = null;
        try {
            var guid = id.HasGuid ? id.Guid : Database.Datastore.GetGuid(id.Int);
            if (redirects.Store.TryGet<IRedirect>(guid, out var redirect)) key = redirect.Key;
        } catch {
            // deleted
        }
        redirects.Changed(key);
    }
}

/// <summary>
/// Makes a redirect when a page readers could find leaves its address (<see cref="RedirectOptions.Capture"/>): its
/// address is written, it is moved in the page tree, another version of it is published, or its language changes. The
/// addresses readers find it at are read before the write and after it, and where they differ the old one is
/// redirected to the node (<see cref="Redirects.Moved"/>), which covers the pages below it too. A page that takes an
/// address has the site's own redirects from that address taken away, and a node deleted takes the redirects to it.
/// An address the store made from the page's name is first moved off one a redirect is at
/// (<see cref="RedirectOptions.AutoAddressesAvoid"/>, <see cref="Redirects.StepPast"/>): after the write, and before
/// a version is published.
/// </summary>
internal sealed class RedirectCapturePlugin : INodeTransactionPlugin {
    public NodeStore Database { get; set; } = null!;
    sealed record Before(Guid Site, List<PageUrl> Urls);
    static readonly ConditionalWeakTable<ActionBase, Dictionary<Guid, Before>> pending = new();
    static readonly HashSet<Guid> addressProperties = [NodeConstants.SystemAddressPropertyId, NodeConstants.SystemAutoAddressPropertyId, NodeConstants.NamePropertyId];
    HashSet<Guid>? _types;
    Guid? _tree;

    HashSet<Guid> types => _types ??= Database.Datamodel.NodeTypesByFullName.TryGetValue(typeof(IPage).FullName!, out var page) ? [.. page.ThisAndDescendingTypes.Keys] : [];
    Guid tree => _tree ??= Database.Mapper.GetRelationId<RTree>();

    bool captures => Redirects.Of(Database) is { Options: { Capture: true } options } && options.CaptureWhen?.Invoke(Database) != false;
    bool avoids => Redirects.Of(Database) is { Options: { Enabled: true, AutoAddressesAvoid: true } };
    bool on => !Redirects.Writing && (captures || avoids);
    static bool touchesAddress(NodePropertyAction p) => p.PropertyIds.Any(addressProperties.Contains);
    static bool changesWhere(NodeAction n) => n.Operation is not (NodeOperation.InsertOrFail or NodeOperation.InsertIfNotExists or NodeOperation.ReIndex);

    public void AddIdKeysThatNeedTypeInfo(ActionBase action, ref List<NodeKey>? keys) {
        switch (action) {
            case NodeAction { Node: NodeDataOnlyId } n when changesWhere(n): (keys ??= []).Add(n.Node.IdKey); break;
            case NodePropertyAction p when touchesAddress(p):
                keys ??= [];
                if (p.NodeGuids != null) foreach (var g in p.NodeGuids) keys.Add(new(g));
                else if (p.NodeIds != null) foreach (var i in p.NodeIds) keys.Add(new(i));
                break;
            case NodeRevisionAction r when r.Operation != NodeRevisionOperation.UpdateMeta: (keys ??= []).Add(r.NodeIdKey); break;
        }
    }

    public List<NodeKey> GetRelevantNodeIds(ActionBase action, Dictionary<NodeKey, Guid>? typeInfo) {
        if (!on) return [];
        bool relevant(NodeKey key) => typeInfo != null && typeInfo.TryGetValue(key, out var t) && types.Contains(t);
        switch (action) {
            case NodeAction n when changesWhere(n):
                var nodeType = n.Node is NodeDataOnlyId ? (typeInfo != null && typeInfo.TryGetValue(n.Node.IdKey, out var known) ? known : Guid.Empty) : n.Node.NodeType;
                return types.Contains(nodeType) ? [n.Node.IdKey] : [];
            case NodePropertyAction p when touchesAddress(p):
                var keys = p.NodeGuids?.Select(g => new NodeKey(g)) ?? p.NodeIds?.Select(i => new NodeKey(i)) ?? [];
                return [.. keys.Where(relevant)];
            case NodeRevisionAction r when r.Operation != NodeRevisionOperation.UpdateMeta: return relevant(r.NodeIdKey) ? [r.NodeIdKey] : [];
            case RelationAction rel when rel.RelationId == tree && rel.Operation is RelationOperation.Add or RelationOperation.Remove or RelationOperation.Set:
                // the child is the page that moves
                return rel.TargetGuid != Guid.Empty ? [new NodeKey(rel.TargetGuid)] : rel.Target != 0 ? [new NodeKey(rel.Target)] : [];
            default: return [];
        }
    }

    Guid guidOf(NodeKey key) {
        if (key.HasGuid) return key.Guid;
        return key.Int != 0 && Database.Datastore.TryGetGuid(key.Int, out var guid) ? guid : Guid.Empty;
    }

    public bool IsTypeRelevantForUploadAction(Guid typeId) => false;

    // before the store's lock: the addresses as readers find them now
    public void OnBefore(NodeKey id, ActionBase action, Transaction transaction) {
        try {
            var node = guidOf(id);
            if (node == Guid.Empty) return;
            // a draft about to be published may sit at an address a redirect was given since: it steps past it first
            if (action is NodeRevisionAction) Redirects.Of(Database)?.StepPast(node);
            if (!captures) return;
            var urls = Redirects.PageUrls(Database, new NodeKey(node));
            if (urls.Count == 0) return; // readers find it nowhere: nothing to redirect from
            var site = SiteRoots.Registered(Database)?.SiteOfNode(Database, node) ?? Guid.Empty;
            var before = pending.GetOrCreateValue(action);
            lock (before) before[node] = new(site, urls);
        } catch {
            // a redirect not made is no reason to refuse the write
        }
    }

    // after the commit, outside the lock
    public void OnAfter(NodeKey id, ActionBase action, ResultingOperation resultingOperation) {
        try {
            if (Redirects.Of(Database) is not { } redirects) return;
            var node = guidOf(id);
            Before? before = null;
            if (pending.TryGetValue(action, out var all)) {
                lock (all) {
                    if (node != Guid.Empty) all.Remove(node, out before);
                    else if (all.Count == 1) { // a node deleted by its int id has no guid to ask for any more
                        node = all.Keys.First();
                        all.Remove(node, out before);
                    }
                }
            }
            if (node == Guid.Empty) return;
            var capturing = captures;
            if (resultingOperation == ResultingOperation.DeleteNode) {
                if (capturing) redirects.Gone(node);
                return;
            }
            // first, so an address made from the name is off a redirect's before the site's own redirects there are taken away
            redirects.StepPast(node);
            if (!capturing) return;
            var after = Redirects.PageUrls(Database, new NodeKey(node));
            foreach (var was in before?.Urls ?? []) {
                if (after.FirstOrDefault(a => a.CultureId == was.CultureId) is { } now && !same(now.Url, was.Url)) redirects.Moved(node, before!.Site, was.CultureId, was.Url);
            }
            Guid? site = null;
            foreach (var now in after) {
                if (before?.Urls.FirstOrDefault(b => b.CultureId == now.CultureId) is { } was && same(now.Url, was.Url)) continue;
                site ??= SiteRoots.Registered(Database)?.SiteOfNode(Database, node) ?? Guid.Empty;
                redirects.Taken(node, site.Value, now.Url);
            }
        } catch {
            // as above
        }
    }

    static bool same(string a, string b) => string.Equals(a, b, StringComparison.Ordinal);

    public void OnAfterError(NodeKey id, ActionBase action, Exception error) { }
    public void OnAfterFileUpload(FileValue fileValue, object node) { }
}

/// <summary>Has the redirects of every store with them kept (<see cref="Redirects.Track"/>).</summary>
internal sealed class RedirectsInitializer(RedirectOptions options) : IStoreInitializer {
    public void Initialize(NodeStore store) => Redirects.Track(store, options);
}
