using Relatude.DB.IO;
namespace Relatude.DB.DataStores.Indexes.Meta;

/// <summary>
/// Which nodes hold mirrors, and of which nodes: a host's entry is every node one of its mirrors names, in any of its
/// revisions and at any depth of its embedded lists. Kept by the walk the meta index makes of every node added and
/// removed (NodeTypesByIds.countEmbedded), so it follows updates, rollbacks and the replay of the log, and saved with
/// the counts of that walk in the main state file. Read under the store's read lock, written under its write lock.
/// </summary>
internal sealed class MirrorRegistry {
    readonly Dictionary<int, Guid[]> _mirroredByHost = [];
    readonly Dictionary<Guid, HashSet<int>> _hostsByMirrored = [];
    /// <summary>Whether any node holds a mirror: a field to read, which is all a read costs where none does.</summary>
    public bool Any;
    // while a transaction runs: the hosts whose entry it changed, for the link index
    bool _tracking;
    List<int>? _touched;
    public void BeginTracking() {
        _touched = null;
        _tracking = true;
    }
    public List<int>? TakeTouched() {
        var touched = _touched;
        _touched = null;
        _tracking = false;
        return touched;
    }
    public bool TryGetMirrored(int hostId, out Guid[] mirrored) => _mirroredByHost.TryGetValue(hostId, out mirrored!);
    public IReadOnlyCollection<int> HostsOf(Guid mirrored) => _hostsByMirrored.TryGetValue(mirrored, out var hosts) ? hosts : [];
    /// <summary>A node added: the nodes its mirrors name, as the walk found them.</summary>
    public void Add(int hostId, List<Guid> found) {
        Remove(hostId);
        Guid[] mirrored = [.. found.Distinct()];
        _mirroredByHost[hostId] = mirrored;
        foreach (var id in mirrored) {
            if (!_hostsByMirrored.TryGetValue(id, out var hosts)) _hostsByMirrored[id] = hosts = [];
            hosts.Add(hostId);
        }
        Any = true;
        if (_tracking) (_touched ??= []).Add(hostId);
    }
    /// <summary>A node removed, with whatever mirrors it held.</summary>
    public void Remove(int hostId) {
        if (!_mirroredByHost.Remove(hostId, out var mirrored)) return;
        foreach (var id in mirrored) {
            if (!_hostsByMirrored.TryGetValue(id, out var hosts)) continue;
            hosts.Remove(hostId);
            if (hosts.Count == 0) _hostsByMirrored.Remove(id);
        }
        Any = _mirroredByHost.Count > 0;
        if (_tracking) (_touched ??= []).Add(hostId);
    }
    public void SaveState(IAppendStream stream) {
        stream.WriteInt(_mirroredByHost.Count);
        foreach (var (hostId, mirrored) in _mirroredByHost) {
            stream.WriteInt(hostId);
            stream.WriteInt(mirrored.Length);
            foreach (var id in mirrored) stream.WriteGuid(id);
        }
    }
    public void ReadState(BufferReader stream) {
        var hosts = stream.ReadInt();
        for (var h = 0; h < hosts; h++) {
            var hostId = stream.ReadInt();
            var mirrored = new List<Guid>(stream.ReadInt());
            for (var i = 0; i < mirrored.Capacity; i++) mirrored.Add(stream.ReadGuid());
            Add(hostId, mirrored);
        }
    }
}
