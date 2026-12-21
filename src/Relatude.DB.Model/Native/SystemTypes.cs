namespace Relatude.DB.Native;

public enum SystemUserType {
    Anonymous = 0, // unauthenticated user, default
    User = 1, // authenticated user part of the system
    Admin = 2, // authenticated user with access to everything
}
public enum SystemGroupType {
    Everyone = 0,
    Member = 1,
    Admins = 2,
}
public class NativeSystemUser {
    public int Id;
    public SystemUserType UserType;
    public int[] Memberships = [];
}
public class NativeSystemUserGroup {
    public int Id;
    public HashSet<int> UserMembers = [];
    public int[] GroupMembers = [];
    public int[] GroupMemberships = [];
}
public class NativeSystemCollection {
    public int Id;
    public Guid Guid;
    public int[] Cultures = [];
    /// <summary>The groups the collection names for the nodes in it; null when it names none.</summary>
    public CollectionAccess? Access;
    /// <summary>The cultures in the collection's own order, for a reader who falls back; empty when it has none of its own.</summary>
    public Guid[] CultureOrder = [];
}
/// <summary>
/// The groups a collection names for the nodes in it: what a node takes for a right when it names no group of its
/// own and its type names none either, before the database's default. An unspecified group names nothing.
/// </summary>
public sealed record CollectionAccess(Guid Read, Guid EditView, Guid Edit, Guid Publish) {
    public bool NamesAny => Read != Guid.Empty || EditView != Guid.Empty || Edit != Guid.Empty || Publish != Guid.Empty;
}
/// <summary>The groups every collection names, by collection id. Never changed once made: a change makes a new one.</summary>
public sealed class CollectionAccessMap(Dictionary<Guid, CollectionAccess> byCollection) {
    readonly Dictionary<Guid, CollectionAccess> _byCollection = byCollection;
    /// <summary>Whether a collection names a read group, so what names no read group of its own may not be everyone's.</summary>
    public readonly bool NamesRead = byCollection.Values.Any(a => a.Read != Guid.Empty);
    public bool TryGet(Guid collectionId, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out CollectionAccess access) {
        if (collectionId == Guid.Empty) { access = null; return false; }
        return _byCollection.TryGetValue(collectionId, out access);
    }
    public bool SameAs(Dictionary<Guid, CollectionAccess>? other) {
        if (other == null || other.Count != _byCollection.Count) return false;
        foreach (var kv in _byCollection) if (!other.TryGetValue(kv.Key, out var access) || access != kv.Value) return false;
        return true;
    }
}
public class NativeSystemCulture {
    public int Id;
    public Guid Guid;
    public string CultureCode = string.Empty;
    public int[] Collections = [];
    /// <summary>Its place among the cultures when a reader falls back, lowest first; 0 when it is given none.</summary>
    public int Rank;
}
/// <summary>
/// Where each culture comes when a reader falls back to another one: the installation's order, and the order of the
/// collections that have one of their own for the nodes in them. Never changed once made: a change makes a new one.
/// </summary>
public sealed class CultureFallbackOrder(Dictionary<Guid, int> installation, Dictionary<Guid, Dictionary<Guid, int>>? byCollection) {
    public static readonly CultureFallbackOrder None = new([], null);
    readonly Dictionary<Guid, int> _installation = installation;
    readonly Dictionary<Guid, Dictionary<Guid, int>>? _byCollection = byCollection;
    /// <summary>The place of a culture for a node of the collection: the version in no culture first, a culture that is gone last.</summary>
    public int PlaceOf(Guid cultureId, Guid collectionId) {
        if (cultureId == Guid.Empty) return 0;
        if (_byCollection != null && collectionId != Guid.Empty && _byCollection.TryGetValue(collectionId, out var own)) {
            return own.TryGetValue(cultureId, out var ownPlace) ? ownPlace : int.MaxValue;
        }
        return _installation.TryGetValue(cultureId, out var place) ? place : int.MaxValue;
    }
    /// <summary>The cultures in the order a reader of the collection's nodes falls back in; the installation's for no collection.</summary>
    public Guid[] InOrder(Guid collectionId) {
        var places = _byCollection != null && collectionId != Guid.Empty && _byCollection.TryGetValue(collectionId, out var own) ? own : _installation;
        return [.. places.OrderBy(p => p.Value).Select(p => p.Key)];
    }
    public bool SameAs(CultureFallbackOrder other) {
        if (!same(_installation, other._installation)) return false;
        if ((_byCollection?.Count ?? 0) != (other._byCollection?.Count ?? 0)) return false;
        if (_byCollection == null) return true;
        foreach (var kv in _byCollection) if (!other._byCollection!.TryGetValue(kv.Key, out var theirs) || !same(kv.Value, theirs)) return false;
        return true;
    }
    static bool same(Dictionary<Guid, int> a, Dictionary<Guid, int> b) {
        if (a.Count != b.Count) return false;
        foreach (var kv in a) if (!b.TryGetValue(kv.Key, out var place) || place != kv.Value) return false;
        return true;
    }
}
public enum NativeNodeType {
    NotRelevant,
    SystemUser,
    SystemUserGroup,
    SystemCulture,
    Collection
}
public enum NativeRelationType {
    NotRelevant,
    UsersToGroups,
    GroupsToGroups,
    CollectionsToCultures
}
