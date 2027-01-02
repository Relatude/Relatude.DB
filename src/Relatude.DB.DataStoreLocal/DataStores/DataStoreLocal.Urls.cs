using Relatude.DB.Common;
using Relatude.DB.Datamodels;
using Relatude.DB.Datamodels.Properties;
using Relatude.DB.DataStores.Files;
using Relatude.DB.FileConversion;
using Relatude.DB.IO;
using Relatude.DB.Web;
using System.Diagnostics.CodeAnalysis;
namespace Relatude.DB.DataStores;

public sealed partial class DataStoreLocal : IDataStore {
    /// <summary>
    /// The version in a file URL, there to change the URL when what it serves changes, as the response
    /// may be cached for 30 days. It is made from the file's content and the conversion cache generation
    /// (<see cref="FileConversionEngine.CacheGeneration"/>, kept with the converted files and replaced when
    /// they are deleted), plus, for an adaptive image, the default format and quality it resolves with.
    /// It used to be seeded by an id made at every start, which gave every file a new URL after each
    /// restart, so every browser and CDN fetched every picture again.
    /// </summary>
    string getFileVersionId(FileValue fileValue, FileAdjustmentBase? adj = null) {
        var content = string.IsNullOrEmpty(fileValue.Hash) ? fileValue.FileId.ToString("N") : fileValue.Hash;
        var seed = versionSeed(adj);
        // a picture's own crop mode, background and focus point, where they change what the URL serves (applyPictureDefaults)
        if (adj != null && pictureDefaultsKey(fileValue, adj) is { Length: > 0 } defaults) seed = seed.CombineHashGuid(defaults.GenerateHashGuid());
        // a translated transcript is of the transcript as it is now
        if (adj is FileAdjustmentTranscript { TranslateTo: not null } or FileAdjustmentVoiceOver && transcriptMark(fileValue) is { } mark) seed = seed.CombineHashGuid(mark.GenerateHashGuid());
        return content.GetShortHashForUrl(seed);
    }
    Guid versionSeed(FileAdjustmentBase? adj) {
        var generation = _fileConversionEngine.CacheGeneration;
        if (adj is not FileAdjustmentImage { RequestedFormat: FileFormat.Image or FileFormat.Unknown }) return generation;
        // the defaults are live settings, so the same URL would otherwise go on serving the old format and quality
        var format = _settings.ImageDefaultFormat;
        var quality = _settings.ImageDefaultQuality;
        var last = _adaptiveVersionSeed;
        if (last != null && last.Generation == generation && last.Format == format && last.Quality == quality) return last.Seed;
        var seed = generation.CombineHashGuid(("adaptive image " + format + " " + quality).GenerateHashGuid());
        _adaptiveVersionSeed = new(generation, format, quality, seed);
        return seed;
    }
    sealed record adaptiveVersionSeed(Guid Generation, ImageDefaultFormat Format, int Quality, Guid Seed);
    adaptiveVersionSeed? _adaptiveVersionSeed;

    public bool TryParseUrl(string url, [MaybeNullWhen(false)] out UrlKeys result, QueryContext? ctx = null) {
        return _urls.TryParseUrl(url, out result, ctx ?? _defaultQueryCtx);
    }
    public bool TryParseUrlForContent(string url, [MaybeNullWhen(false)] out UrlContent r, int maxWaitMs = -1, QueryContext? ctx = null, bool firstInQueue = false) {
        r = TryParseUrl(url, out var keys, ctx) ? GetUrlContentAsync(keys, maxWaitMs, ctx, firstInQueue).Result : null;
        return r != null;
    }
    public async Task<UrlContent> GetUrlContentAsync(UrlKeys keys, int maxWaitMs = -1, QueryContext? ctx = null, bool firstInQueue = false) {
        ctx = ctx ?? _defaultQueryCtx;
        if (keys.CultureId != Guid.Empty) ctx = ctx.Culture(keys.CultureId);
        var r = new UrlContent(keys);
        switch (keys.Target) {
            case UrlTarget.Node: {
                    r.NodeData = Get(keys.NodeKey, ctx);
                }
                break;
            case UrlTarget.EmbeddedNode: {
                    r.NodeData = Get(keys.NodePath!, ctx);
                }
                break;
            case UrlTarget.Property: {
                    r.PropertyValue = GetValue<object>(keys.PropertyPath!, ctx);
                    if (r.PropertyValue is FileValue fileValue) {
                        r.FileValue = fileValue;
                        r.Stream = await GetFileStream(keys.PropertyPath!, ctx);
                        r.ContentType = fileValue.ContentType;
                        r.Cacheable = true;
                        r.FileName = fileValue.Name;
                        if (fileValue.Format == FileFormat.Ora) { // no browser shows the layers: the URL serves the picture they make
                            await using var file = r.Stream;
                            r.Stream = OpenRaster.ReadMergedImage(file);
                            r.ContentType = FileFormatUtil.GetContentType(FileFormat.Png);
                            r.FileName = Path.GetFileNameWithoutExtension(fileValue.Name) + ".png";
                        }
                    }
                }
                break;
            case UrlTarget.PropertyAdjusted: {
                    r.PropertyValue = GetValue<object>(keys.PropertyPath!, ctx);
                    if (r.PropertyValue is FileValue fileValue) {
                        r.FileValue = fileValue;
                        var stateAndStream = await GetFileStreamAndStateForUrl(keys.PropertyPath!, keys.Adjustment!, maxWaitMs, firstInQueue: firstInQueue);
                        r.Stream = stateAndStream.Stream;
                        r.Cacheable = stateAndStream.IsReady;
                        r.ContentType = FileFormatUtil.GetContentType(stateAndStream.RequestedFormat);
                        r.FileName = Path.GetFileNameWithoutExtension(fileValue.Name) + FileFormatUtil.GetExtensionWithDot(stateAndStream.RequestedFormat);
                    }
                }
                break;
            default: throw new InvalidOperationException("Unexpected UrlType in this context: " + keys.Target);
        }
        return r;
    }

    public string GetUrl(NodeKey nodeKey, bool absolute, QueryContext? ctx = null) {
        return _urls.GetUrl(nodeKey, absolute, ctx);
    }
    public string GetUrl(NodePath nodePath, bool absolute, QueryContext? ctx = null) {
        return _urls.GetUrl(nodePath, absolute, ctx);
    }
    public string GetUrl(PropertyPath propertyPath, bool absolute, QueryContext? ctx = null) {
        var fileValue = GetValue<FileValue>(propertyPath, ctx);
        if (fileValue.IsEmpty || fileValue.PropertyPath == null) {
            throw new Exception($"Property at path {propertyPath} does not contain a file.");
        }
        return _urls.GetUrl(fileValue.PropertyPath, getFileVersionId(fileValue), absolute, fileValue.Name);
    }
    public string GetUrl(PropertyPath propertyPath, FileAdjustmentBase adj, bool absolute, QueryContext? ctx = null) {
        var fileValue = GetValue<FileValue>(propertyPath, ctx);
        if (fileValue.IsEmpty || fileValue.PropertyPath == null) {
            throw new Exception($"Property at path {propertyPath} does not contain a file.");
        }
        return _urls.GetUrl(fileValue.PropertyPath, adj, getFileVersionId(fileValue, adj), absolute, fileValue.Name);
    }

    public async Task<Stream> GetFileStream(string url, int maxWait = -1, QueryContext? ctx = null, bool firstInQueue = false) {
        return (await GetFileStreamAndState(url, maxWait, ctx, firstInQueue)).Stream;
    }
    public async Task<StateAndStream> GetFileStreamAndState(string url, int maxWait = -1, QueryContext? ctx = null, bool firstInQueue = false) {
        if (!_urls.TryParseUrl(url, out var keys, ctx ?? _defaultQueryCtx)) throw new Exception("URL is not a valid local URL");
        if (keys.Target == UrlTarget.Property) {
            var path = keys.PropertyPath ?? throw new Exception("URL does not point to a file property");
            var fileValue = GetValue<FileValue>(path, ctx);
            var fileStore = getFileStore(fileValue.StorageId);
            var stream = await fileStore.GetFileStream(fileValue);
            return new StateAndStream(stream, true, fileValue, fileValue.Format, Guid.Empty, null);
        } else if (keys.Target == UrlTarget.PropertyAdjusted) {
            var path = keys.PropertyPath ?? throw new Exception("URL does not point to an adjusted file property");
            var adj = keys.Adjustment ?? throw new Exception("URL does not point to an adjusted file property");
            return await GetFileStreamAndStateForUrl(path, adj, maxWait, ctx, firstInQueue); // what a URL may ask for: no transcript is started by one
        }
        throw new Exception("URL does not point to a file property");
    }


    public bool TryGetAddress(int id, [MaybeNullWhen(false)] out string? address, QueryContext? ctx = null) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            return _addresses.TryGetAddressAndTryMatchCulture(id, getBestCultureId(ctx), out address);
        } finally {
            _lock.ExitReadLock();
        }
    }
    public bool TryGetAddress(Guid id, [MaybeNullWhen(false)] out string? address, QueryContext? ctx = null) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            if (_guids.TryGetId(id, out var uid)) {
                return TryGetAddress(uid, out address, ctx);
            }
            address = null;
            return false;
        } finally {
            _lock.ExitReadLock();
        }
    }
    public bool TryGetAddress(NodeKey id, [MaybeNullWhen(false)] out string? meta, QueryContext? ctx = null) {
        if (id.Int == 0) return TryGetAddress(id.Guid, out meta, ctx);
        return TryGetAddress(id.Int, out meta, ctx);
    }

    public bool TryGetNodeIdFromAddress(string address, out Guid nodeId) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            if (TryGetNodeIdFromAddress(address, out int uid)) {
                if (_guids.TryGetId(uid, out nodeId)) {
                    return true;
                }
            }
            nodeId = Guid.Empty;
            return false;
        } finally {
            _lock.ExitReadLock();
        }
    }
    public bool TryGetNodeIdFromAddress(string address, out Guid nodeId, out string? cultureCode) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            if (TryGetNodeIdFromAddress(address, out int uid, out cultureCode)) {
                if (_guids.TryGetId(uid, out nodeId)) {
                    return true;
                }
            }
            nodeId = Guid.Empty;
            cultureCode = null;
            return false;
        } finally {
            _lock.ExitReadLock();
        }
    }
    public bool TryGetNodeIdFromAddress(string address, out int nodeId) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            return _addresses.TryGetId(address, out nodeId, out _);
        } finally {
            _lock.ExitReadLock();
        }
    }
    public bool TryGetNodeIdFromAddress(string address, out int nodeId, out string? cultureCode) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            if (address == null) address = string.Empty; // treat null and empty as the same address
            if (_addresses.TryGetId(address, out nodeId, out var cultureId)) {
                _nativeModelStore.TryGetCultureCode(cultureId, out cultureCode);
                return true;
            }
            cultureCode = null;
            return false;
        } finally {
            _lock.ExitReadLock();
        }
    }
    public bool TryGetNodeDataFromAddress(string address, [MaybeNullWhen(false)] out INodeDataExternal nodeData) {
        if (TryGetNodeIdFromAddress(address, out int uid, out string? cultureCode)) {
            return TryGet(uid, out nodeData, _defaultQueryCtx.Culture(cultureCode));
        }
        nodeData = null;
        return false;
    }
    public NodeKeyWithCulture[] GetNodeIdsFromAddress(string address) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            address = _addresses.NormalizeAddress(address ?? string.Empty, out _) ?? string.Empty;
            var owners = _addresses.GetOwners(address);
            if (owners.Length == 0) return [];
            var result = new NodeKeyWithCulture[owners.Length];
            for (var i = 0; i < owners.Length; i++) {
                result[i] = new NodeKeyWithCulture(new NodeKey(owners[i].id), owners[i].cultureCode ?? Guid.Empty);
            }
            return result;
        } finally {
            _lock.ExitReadLock();
        }
    }
    public bool IsUrlParentRelation(Guid relationId, out bool parentIsSource) => _urls.IsParentRelation(relationId, out parentIsSource);
    public bool WillAddressResultInUniqueUrl(NodeKey node, Guid cultureId, string address) {
        _lock.EnterReadLock();
        try {
            validateDatabaseState();
            return _urls.WillAddressResultInUniqueUrl(node, cultureId, address);
        } finally {
            _lock.ExitReadLock();
        }
    }
    public string ExternalizeContentLinks(string content, QueryContext? ctx = null) {
        return _urls.ExternalizeContentLinks(content, ctx ?? _defaultQueryCtx);
    }
    public string InternalizeContentLinks(string content, QueryContext? ctx = null) {
        return _urls.InternalizeContentLinks(content, ctx ?? _defaultQueryCtx);
    }
    public string GetContentLink(NodePath node) => _urls.GetContentLink(node);
    public string GetContentLink(PropertyPath property, FileAdjustmentBase? adjustment = null) => _urls.GetContentLink(property, adjustment);
    public bool TryParseContentLink(string link, [MaybeNullWhen(false)] out UrlKeys result) => _urls.TryParseContentLink(link, out result);

}
