using Relatude.DB.AI;
using Relatude.DB.Common;
using Relatude.DB.FileToText;
using Relatude.DB.Imaging;
using Relatude.DB.IO;
using Relatude.DB.Translation;
using Relatude.DB.Voice;

namespace Relatude.DB.NodeServer;

/// <summary>
/// The caches in front of a database's Imaging, FileToText and Translation providers: what a service
/// answered is kept on this machine, so the same question is not sent over HTTP, nor paid for, twice
/// (see <see cref="CachingImagingProvider"/>, <see cref="CachingFileToTextProvider"/> and
/// <see cref="CachingTranslationProvider"/>). The files are Native KV, one per service, in the indexes
/// folder beside the AI embedding cache: <c>native.imaging.cache.bin</c> and so on. AI answers a request asks to keep
/// (<see cref="AIChatRequest.CacheAnswer"/>, <see cref="CachingAIProvider"/>) are kept the same way, in
/// <c>native.completion.cache.bin</c>. The sound the Voice service makes is too large for that, and is kept as files in a
/// folder there, up to a size (<see cref="FolderServiceFileCache"/>): <c>voice.cache</c>.
/// <para>A Native KV file is held by one cache at a time, so a folder several databases share - the
/// server's data folder, where every database without disk storage keeps its local files - gets one
/// file per database, named by an owner: <c>native.imaging.{owner}.cache.bin</c>. Two databases on one
/// name would otherwise wait for each other at every open, and the second would go without.</para>
/// <para>A cache is only a copy, so it never keeps the database from opening: a file another process
/// holds starts the cache in memory until the file is free, an unreadable file is set aside and started
/// empty, and a disk that refuses leaves the provider without a cache. Each is logged as a warning.</para>
/// </summary>
public static class ServiceCaches {
    public static IImagingProvider Wrap(IImagingProvider provider, ServiceCacheType type, string? folder, string? owner, List<string> warnings)
        => Create(type, folder, "imaging", owner, warnings) is { } cache ? new CachingImagingProvider(provider, cache) : provider;

    public static IFileToTextProvider Wrap(IFileToTextProvider provider, ServiceCacheType type, string? folder, string? owner, List<string> warnings)
        => Create(type, folder, "filetotext", owner, warnings) is { } cache ? new CachingFileToTextProvider(provider, cache) : provider;

    public static ITranslationProvider Wrap(ITranslationProvider provider, ServiceCacheType type, string? folder, string? owner, List<string> warnings)
        => Create(type, folder, "translation", owner, warnings) is { } cache ? new CachingTranslationProvider(provider, cache) : provider;

    public static IVoiceProvider Wrap(IVoiceProvider provider, VoiceProviderSettings? settings, string? folder, string? owner) {
        settings ??= new();
        return settings.CacheType switch {
            ServiceCacheType.None => provider,
            ServiceCacheType.Native when !string.IsNullOrEmpty(folder) => new CachingVoiceProvider(provider,
                new FolderServiceFileCache(Path.Combine([folder, .. FileKeyUtility.GetServiceFileCacheFolderKey("voice", owner)]), Math.Max(0, settings.CacheMaxSizeInMb) * 1024L * 1024)),
            ServiceCacheType.Native or ServiceCacheType.Memory => new CachingVoiceProvider(provider, new MemoryServiceFileCache()),
            _ => throw new NotSupportedException($"There is no voice cache of the type {settings.CacheType}. "),
        };
    }

    /// <summary>
    /// The cache a service's settings ask for: none, one in memory, or a Native KV file in
    /// <paramref name="folder"/> (in memory when there is no folder). Null, with why in
    /// <paramref name="warnings"/>, when the file cannot be opened.
    /// </summary>
    /// <param name="type"></param>
    /// <param name="folder"></param>
    /// <param name="service"></param>
    /// <param name="owner">Names the database in the file name when <paramref name="folder"/> is shared
    /// with other databases; null in a database's own folder.</param>
    /// <param name="warnings"></param>
    public static IServiceAnswerCache? Create(ServiceCacheType type, string? folder, string service, string? owner, List<string> warnings) {
        switch (type) {
            case ServiceCacheType.None:
                return null;
            case ServiceCacheType.Memory:
                return new MemoryServiceAnswerCache();
            case ServiceCacheType.Native:
                var path = FilePath(folder, service, owner);
                try {
                    if (path != null) Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var cache = new NativeKvServiceAnswerCache(path);
                    if (cache.OpenNotice != null) warnings.Add($"The {service} answer cache at {path}: {cache.OpenNotice}");
                    return cache;
                } catch (Exception error) {
                    warnings.Add($"The {service} answer cache at {path} could not be opened, so the service is asked every time: {error.Message}");
                    return null;
                }
            default:
                throw new NotSupportedException($"There is no {service} cache of the type {type}. ");
        }
    }

    /// <summary>Where a service's cache file is kept in <paramref name="folder"/>; null without a folder.</summary>
    public static string? FilePath(string? folder, string service, string? owner = null)
        => string.IsNullOrEmpty(folder) ? null : Path.Combine([folder, .. FileKeyUtility.GetServiceCacheFileKey(service, owner)]);
}
