namespace Relatude.DB.DataStores;

/// <summary>How a copy of the log - a backup, a download - is kept, whatever the log itself is.</summary>
public enum LogCopyMode {
    /// <summary>As the database's log is set to be kept (Encryption.EncryptLog).</summary>
    AsLog = 0,
    /// <summary>As the database's backups are set to be kept (Encryption.EncryptBackups).</summary>
    AsBackups = 1,
    /// <summary>Encrypted, with <see cref="LogCopyEncryption.Key"/> or, without one, the database's key.</summary>
    Encrypted = 2,
    /// <summary>Plain, also from a database whose log is encrypted.</summary>
    Plain = 3,
}

/// <summary>
/// How a copy of the log is kept: by one of the database's settings, encrypted or plain. A copy kept otherwise
/// than the log is converted as it is written, so an encrypted copy never lies anywhere as plain text.
/// </summary>
public sealed class LogCopyEncryption {
    public LogCopyMode Mode { get; init; }
    /// <summary>The key of an encrypted copy, as a database's key is given: 32 bytes in base64, else any text.
    /// Null is the database's own key.</summary>
    public string? Key { get; init; }
    public static readonly LogCopyEncryption AsLog = new() { Mode = LogCopyMode.AsLog };
    public static readonly LogCopyEncryption AsBackups = new() { Mode = LogCopyMode.AsBackups };
    public static readonly LogCopyEncryption Plain = new() { Mode = LogCopyMode.Plain };
    public static LogCopyEncryption Encrypted(string? key = null) => new() { Mode = LogCopyMode.Encrypted, Key = string.IsNullOrWhiteSpace(key) ? null : key };
}
