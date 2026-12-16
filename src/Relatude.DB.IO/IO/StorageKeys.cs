using System.Security.Cryptography;
using System.Text;

namespace Relatude.DB.IO;

/// <summary>
/// The keys a database encrypts what it stores with: the key in use, and the keys used before it, which are read
/// with and never written with. A key is 32 random bytes in base64; any other text is made a key by SHA-256, which
/// is only as strong as the text. Nothing is encrypted with a key itself: every file has a key of its own, derived
/// from it and the file's salt (<see cref="Derive"/>).
/// </summary>
public sealed class StorageKeys {
    public static readonly StorageKeys None = new(null, []);
    readonly byte[][] _all;
    /// <summary>The key new content is written with; null when the database has none.</summary>
    public byte[]? Key { get; }
    /// <summary>Every key content may be read with: the key in use first, then the older ones.</summary>
    public IReadOnlyList<byte[]> All => _all;
    public bool HasKey => Key != null;
    public StorageKeys(byte[]? key, IEnumerable<byte[]> oldKeys) {
        Key = key;
        var all = new List<byte[]>();
        if (key != null) all.Add(key);
        foreach (var old in oldKeys) if (!all.Any(k => k.AsSpan().SequenceEqual(old))) all.Add(old);
        _all = [.. all];
    }
    public static StorageKeys From(string? key, IEnumerable<string>? oldKeys = null) {
        var old = (oldKeys ?? []).Where(k => !string.IsNullOrWhiteSpace(k)).Select(KeyBytes);
        return new(string.IsNullOrWhiteSpace(key) ? null : KeyBytes(key), old);
    }
    /// <summary>The same keys with another key in use; the one in use until now is kept for reading.</summary>
    public StorageKeys WithKey(byte[] key) => new(key, _all);
    /// <summary>A key: 32 bytes given in base64, else the SHA-256 of the text.</summary>
    public static byte[] KeyBytes(string key) {
        key = key.Trim();
        var buffer = new byte[key.Length];
        if (Convert.TryFromBase64String(key, buffer, out var written) && written == 32) return buffer[..32];
        return SHA256.HashData(Encoding.UTF8.GetBytes(key));
    }
    /// <summary>A new key: 32 random bytes in base64.</summary>
    public static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    /// <summary>The key of one file: HKDF-SHA256 of the database's key, the file's salt and what the key is for.</summary>
    public static byte[] Derive(byte[] key, ReadOnlySpan<byte> salt, string label) {
        var derived = new byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, key, derived, salt, Encoding.UTF8.GetBytes(label));
        return derived;
    }
}
