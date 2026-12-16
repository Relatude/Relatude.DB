using Relatude.DB.IO;

namespace Relatude.DB.DataStores;

/// <summary>
/// Encryption at rest: what a database encrypts of what it stores, and the key it does so with. Nothing is
/// encrypted unless a switch says so, also when a key is set. A switch that is on with no key stops the database
/// from opening. The key is a secret: keep it in configuration or user secrets, as the server never writes a value
/// from there to its settings files, and keep a copy somewhere safe, as nothing encrypted can be read without it.
/// A key is 32 random bytes in base64; any other text is made a key by SHA-256, which is only as strong as the text.
/// <para>Not encrypted, whatever the switches say: the indexes and state files, the task queue, the caches of
/// service answers, the query and custom logs, converted files (thumbnails, web versions, transcripts) and
/// temporary copies. Encrypt the volume they are on for those.</para>
/// </summary>
public class EncryptionSettings {
    /// <summary>The database's key. Changing it, keep the old one in <see cref="OldKeys"/>, so what was encrypted with it can still be read.</summary>
    public string? Key { get; set; }
    /// <summary>Keys used before <see cref="Key"/>: read with, never written with.</summary>
    public string[]? OldKeys { get; set; }
    /// <summary>The log file, which holds every node and relation, and the secondary log. A log file keeps the state
    /// it was made in until it is converted (the job encrypt-log) or rewritten.</summary>
    public bool EncryptLog { get; set; }
    /// <summary>Every backup written, automatic or by hand, whatever <see cref="EncryptLog"/> says.</summary>
    public bool EncryptBackups { get; set; }
    /// <summary>The files uploaded from now on into every MultiFile store. Files already stored stay as they are
    /// until they are converted (the job encrypt-files). Files in a SingleFile store are not encrypted.</summary>
    public bool EncryptFiles { get; set; }

    /// <summary>The keys of the settings; none for no settings.</summary>
    public static StorageKeys KeysOf(EncryptionSettings? settings) => settings == null ? StorageKeys.None : StorageKeys.From(settings.Key, settings.OldKeys);
    /// <summary>Why a database with these settings cannot open; null when it can.</summary>
    public static string? ProblemOf(EncryptionSettings? settings) {
        if (settings == null || !string.IsNullOrWhiteSpace(settings.Key)) return null;
        var on = new List<string>();
        if (settings.EncryptLog) on.Add(nameof(EncryptLog));
        if (settings.EncryptBackups) on.Add(nameof(EncryptBackups));
        if (settings.EncryptFiles) on.Add(nameof(EncryptFiles));
        if (on.Count == 0) return null;
        return "Encryption is turned on (" + string.Join(", ", on) + ") but the database has no encryption key (Encryption.Key in its settings). "
            + "Set the key, in configuration or user secrets, or turn the switch off. ";
    }
}

/// <summary>
/// How a log file is read and written: the keys it may be read with, and whether a new file is made encrypted
/// (with <see cref="StorageKeys.Key"/>). A log file keeps the state it was made in.
/// </summary>
public sealed class LogEncryption(StorageKeys keys, bool encrypt) {
    public static readonly LogEncryption None = new(StorageKeys.None, false);
    public StorageKeys Keys { get; } = encrypt && !keys.HasKey
        ? throw new InvalidOperationException("A log file cannot be encrypted without a key. ") : keys;
    /// <summary>Whether a new log file is made encrypted.</summary>
    public bool Encrypt { get; } = encrypt;
    /// <summary>The same keys, for a file made encrypted or plain.</summary>
    public LogEncryption As(bool encrypt) => new(Keys, encrypt);
    /// <summary>Encrypted with a key of its own, which the keys given are read with besides.</summary>
    public LogEncryption WithKey(string key) => new(Keys.WithKey(StorageKeys.KeyBytes(key)), true);
}
