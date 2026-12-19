using Relatude.DB.Datamodels;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;

namespace Relatude.DB.NodeServer.UI;

// The node form names a revision by its RevisionId; every read and write of it goes through a context selecting it
// (SelectedRevisions), so properties, meta, files, inner nodes and the history land in the revision on screen.
sealed partial class UIQuery {

    static QueryContext contextOf(NodeStore s, Guid nodeId, Guid? revisionId) {
        if (revisionId is not Guid wanted || wanted == Guid.Empty) return adminContext;
        var revision = s.Datastore.GetRevisions(nodeId, adminContext).FirstOrDefault(r => r.RevisionId == wanted)
            ?? throw new Exception("The node no longer has that revision. ");
        var ctx = adminContext.WithCancellation(default); // a copy, as SelectedRevisions is set in place
        ctx.SelectedRevisions = [new NodeIdAndRevisionId(nodeId, revision.RevisionKey)];
        return ctx;
    }

    static NodeStore writerOf(NodeStore s, QueryContext ctx) => ReferenceEquals(ctx, adminContext) ? s : s.Context.With(ctx).Create();

    static bool mayHaveRevisions(NodeTypeModel? type) =>
        type != null && !(type.ThisAndAllInheritedTypes.ContainsKey(NodeConstants.BaseUserId)
            || type.ThisAndAllInheritedTypes.ContainsKey(NodeConstants.BaseUserGroupId)
            || type.ThisAndAllInheritedTypes.ContainsKey(NodeConstants.BaseCollectionId)
            || type.ThisAndAllInheritedTypes.ContainsKey(NodeConstants.BaseCultureId));

    sealed record CultureView(Guid Id, string Code, string Name, string? NativeName, long Order);

    // in the order fallbacks try them, the order they were made in
    static List<CultureView> culturesOf(NodeStore s) {
        if (!s.Datastore.Datamodel.NodeTypes.ContainsKey(NodeConstants.BaseCultureId)) return [];
        var admin = s.Context.With(adminContext).Create();
        return admin.Query<ISystemCulture>().Execute()
            .Select(c => new CultureView(c.Id, c.CultureCode ?? "", string.IsNullOrWhiteSpace(c.Name) ? c.CultureCode ?? "" : c.Name, c.NativeName,
                s.Datastore.TryGet(c.Id, out var n, adminContext) ? n.__Id : long.MaxValue))
            .OrderBy(c => c.Order)
            .ToList();
    }

    static bool isLive(NodeDataRevision r, DateTime nowUtc) {
        if (r.RevisionType != RevisionType.Published) return false;
        var meta = r.Meta;
        if (meta?.ReleaseUtc is DateTime release && nowUtc < release) return false;
        if (meta?.ExpireUtc is DateTime expire && nowUtc >= expire) return false;
        return true;
    }

    // a node without revisions is listed as its one version, with no id
    object revisions(RevisionsPayload p) {
        var s = store(p.StoreId);
        var dm = s.Datastore.Datamodel;
        if (!s.Datastore.TryGet(p.Id, out var picked, adminContext)) throw new Exception("Node not found. ");
        dm.NodeTypes.TryGetValue(picked.NodeType, out var type);
        var enabled = picked is NodeDataRevision { RevisionId: var pickedId } && pickedId != Guid.Empty;
        var cultures = culturesOf(s);
        var order = cultures.Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var nowUtc = DateTime.UtcNow;
        var list = s.Datastore.GetRevisions(p.Id, adminContext)
            .OrderBy(r => r.CultureId == Guid.Empty ? -1 : order.GetValueOrDefault(r.CultureId, int.MaxValue))
            .ThenBy(r => RevisionUtil.UrlRank(r.RevisionType))
            .ThenByDescending(r => r.ChangedUtc)
            .Select(r => {
                var culture = cultures.FirstOrDefault(c => c.Id == r.CultureId);
                return new {
                    RevisionId = r.RevisionId == Guid.Empty ? null : r.RevisionId.ToString(),
                    Type = r.RevisionType.ToString(),
                    CultureId = r.CultureId == Guid.Empty ? null : r.CultureId.ToString(),
                    CultureCode = culture?.Code ?? (r.CultureId == Guid.Empty ? null : r.CultureId.ToString()),
                    CultureName = culture?.Name,
                    Name = nameTextOf(dm, r),
                    r.ChangedUtc,
                    r.Meta?.ReleaseUtc,
                    r.Meta?.ExpireUtc,
                    Live = isLive(r, nowUtc),
                };
            })
            .ToArray();
        return new {
            Enabled = enabled,
            MayHaveRevisions = mayHaveRevisions(type),
            NoRevisions = type?.HasNoRevisions == true,
            NoCultures = type?.HasNoCultures == true,
            CulturesAvailable = dm.NodeTypes.ContainsKey(NodeConstants.BaseCultureId),
            Picked = enabled ? ((NodeDataRevision)picked).RevisionId.ToString() : null,
            Revisions = list,
            Cultures = cultures.Select(c => new { Id = c.Id.ToString(), c.Code, c.Name, c.NativeName }).ToArray(),
        };
    }

    // answers the revision the form opens after; publishing archives the culture's published one in the same
    // transaction, as a culture has one at most
    async Task<object> revisionAction(RevisionActionPayload p) {
        var s = store(p.StoreId);
        if (!s.Datastore.TryGet(p.Id, out var n, adminContext)) throw new Exception("Node not found. ");
        var dm = s.Datastore.Datamodel;
        dm.NodeTypes.TryGetValue(n.NodeType, out var type);
        var t = s.CreateTransaction();
        Guid? open = p.RevisionId;
        NodeDataRevision[] all() => s.Datastore.GetRevisions(p.Id, adminContext);
        NodeDataRevision revision() {
            if (p.RevisionId is not Guid id || id == Guid.Empty) throw new Exception("Name the revision. ");
            return all().FirstOrDefault(r => r.RevisionId == id) ?? throw new Exception("The node no longer has that revision. ");
        }
        Guid? cultureOf(string? code) {
            if (string.IsNullOrWhiteSpace(code)) return null;
            var culture = culturesOf(s).FirstOrDefault(c => string.Equals(c.Code, code.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new Exception("The database has no culture \"" + code + "\". Add it first. ");
            return culture.Id;
        }
        RevisionType typeOf(string? name) => Enum.TryParse<RevisionType>(name, true, out var rt) && Enum.IsDefined(rt)
            ? rt : throw new Exception("\"" + name + "\" is not a revision type. ");
        switch (p.Action) {
            case "enable": {
                    if (!mayHaveRevisions(type)) throw new Exception("Users, groups, collections and cultures have no revisions. ");
                    t.EnableRevisions(p.Id, out var first);
                    open = first;
                    break;
                }
            case "disable": {
                    var keep = revision();
                    t.DisableRevisions(p.Id, keep.RevisionId);
                    open = null;
                    break;
                }
            case "create": {
                    var source = revision();
                    var newType = typeOf(p.Type);
                    var culture = p.CultureCode == null ? source.CultureId : cultureOf(p.CultureCode) ?? Guid.Empty;
                    if (newType == RevisionType.Published) {
                        foreach (var r in all()) {
                            if (r.RevisionType == RevisionType.Published && r.CultureId == culture) t.ChangeRevisionType(p.Id, r.RevisionId, RevisionType.Archived);
                        }
                    }
                    t.CreateRevision(p.Id, source.RevisionId, newType, out var made, culture);
                    open = made;
                    break;
                }
            case "publish": {
                    var target = revision();
                    foreach (var r in all()) {
                        if (r.RevisionId != target.RevisionId && r.RevisionType == RevisionType.Published && r.CultureId == target.CultureId)
                            t.ChangeRevisionType(p.Id, r.RevisionId, RevisionType.Archived);
                    }
                    if (target.RevisionType != RevisionType.Published) t.ChangeRevisionType(p.Id, target.RevisionId, RevisionType.Published);
                    break;
                }
            case "type": {
                    var target = revision();
                    var newType = typeOf(p.Type);
                    if (newType == target.RevisionType) return new { RevisionId = open?.ToString() };
                    t.ChangeRevisionType(p.Id, target.RevisionId, newType);
                    break;
                }
            case "culture": {
                    var target = revision();
                    t.ChangeRevisionCulture(p.Id, target.RevisionId, cultureOf(p.CultureCode) ?? Guid.Empty);
                    break;
                }
            case "nodeCulture": {
                    t.ChangeCulture(p.Id, cultureOf(p.CultureCode) ?? Guid.Empty);
                    break;
                }
            case "delete": {
                    var target = revision();
                    if (all().Length < 2) throw new Exception("A node keeps one revision at least: delete the node instead. ");
                    t.DeleteRevision(p.Id, target.RevisionId);
                    open = null;
                    break;
                }
            default:
                throw new Exception("Unknown revision action \"" + p.Action + "\". ");
        }
        await t.ExecuteAsync();
        return new { RevisionId = open is Guid g && g != Guid.Empty ? g.ToString() : null };
    }

    object addCulture(AddCulturePayload p) {
        var s = store(p.StoreId);
        var code = (p.Code ?? "").Trim();
        if (code.Length == 0) throw new Exception("Give a culture code, such as nb-NO. ");
        if (!s.Datastore.Datamodel.NodeTypes.ContainsKey(NodeConstants.BaseCultureId)) throw new Exception("The data model has no culture type (ISystemCulture). ");
        System.Globalization.CultureInfo info;
        try {
            info = System.Globalization.CultureInfo.GetCultureInfo(code, predefinedOnly: true);
        } catch (System.Globalization.CultureNotFoundException) {
            throw new Exception("\"" + code + "\" is not a culture code .NET knows. ");
        }
        var existing = culturesOf(s).FirstOrDefault(c => string.Equals(c.Code, info.Name, StringComparison.OrdinalIgnoreCase));
        if (existing == null) s.Context.With(adminContext).Create().EnsureCultures([info.Name]);
        var made = culturesOf(s).First(c => string.Equals(c.Code, info.Name, StringComparison.OrdinalIgnoreCase));
        return new { Id = made.Id.ToString(), made.Code, made.Name, made.NativeName };
    }

    sealed record RevisionsPayload(Guid StoreId, Guid Id);
    // CultureCode: null keeps the source's culture (create), "" is none
    sealed record RevisionActionPayload(Guid StoreId, Guid Id, string? Action, Guid? RevisionId = null, string? Type = null, string? CultureCode = null);
    sealed record AddCulturePayload(Guid StoreId, string? Code);
}
