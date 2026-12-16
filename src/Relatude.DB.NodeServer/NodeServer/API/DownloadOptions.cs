using System.Collections.Concurrent;
using Relatude.DB.DataStores;

namespace Relatude.DB.NodeServer.API;

/// <summary>
/// How a database download is to be kept - encrypted, with which key, or plain - held for the few minutes between
/// the dialog that chose it and the download it starts. A download is a GET, and a key must never be in an
/// address: the dialog sends its choice in a command first and names it in the address by the id it is given.
/// Each is used once.
/// </summary>
static class DownloadOptions {
    static readonly TimeSpan keptFor = TimeSpan.FromMinutes(5);
    static readonly ConcurrentDictionary<Guid, (Guid StoreId, LogCopyEncryption Encryption, DateTime At)> kept = new();
    public static Guid Keep(Guid storeId, LogCopyEncryption encryption) {
        var now = DateTime.UtcNow;
        foreach (var old in kept) if (now - old.Value.At > keptFor) kept.TryRemove(old.Key, out _);
        var id = Guid.NewGuid();
        kept[id] = (storeId, encryption, now);
        return id;
    }
    /// <summary>What was chosen under the id, for the database it was chosen for; null when nothing was (the
    /// download is then kept as the database's log is set to be).</summary>
    public static LogCopyEncryption? Take(Guid? id, Guid storeId) {
        if (id is not Guid key || !kept.TryRemove(key, out var options)) return null;
        if (options.StoreId != storeId || DateTime.UtcNow - options.At > keptFor) throw new Exception("The download's options are no longer kept. Start the download again. ");
        return options.Encryption;
    }
}
