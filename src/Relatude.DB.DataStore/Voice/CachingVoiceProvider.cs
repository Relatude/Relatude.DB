using System.Globalization;
using System.Text.Json;
using Relatude.DB.Common;

namespace Relatude.DB.Voice;

/// <summary>
/// A voice provider with the sound it made kept on this machine, so the same text is not sent, nor paid for, again.
/// <para>A sound is kept by all that decides it: the text, the voice or the language, quality and gender it was asked in, the
/// format, the speed and how its words are said. <c>fresh</c> has it read again and keeps the new sound in place of the old. A sound from here
/// says Cached and costs nothing; CreditsLeft is what the last answer from the service said, -1 before there was one.</para>
/// </summary>
public sealed class CachingVoiceProvider(IVoiceProvider inner, IServiceFileCache cache) : IVoiceProvider, ICachingServiceProvider {
    sealed record Kept(string Voice, string Language, long DurationMs, int Characters, bool IpaSkipped = false);

    readonly ServiceAnswerCacheDefaults.CreditsSeen _credits = new();
    readonly IServiceFileCache _cache = cache ?? throw new ArgumentNullException(nameof(cache));

    /// <summary>The provider that is asked when the cache has no answer.</summary>
    public IVoiceProvider Inner { get; } = inner ?? throw new ArgumentNullException(nameof(inner));

    public IVoiceProvider Service => Inner.Service;

    public string Name => Inner.Name;

    public async Task<SpeechAudio> SpeakAsync(string text, SpeechOptions options, bool fresh = false, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(options);
        var key = keyOf(text, options);
        if (!fresh && _cache.TryGet(key, out var bytes, out var info) && read(info) is { } kept)
            return new SpeechAudio(bytes, options.Format, kept.Voice, kept.Language, TimeSpan.FromMilliseconds(kept.DurationMs), kept.Characters, 0, _credits.Left, true) { IpaSkipped = kept.IpaSkipped };
        var spoken = await Inner.SpeakAsync(text, options, fresh, cancellationToken);
        _credits.Saw(spoken.CreditsLeft);
        // a provider of one's own may answer in another format than asked
        if (spoken.Format == options.Format)
            _cache.Set(key, spoken.Bytes, ServiceAnswerCacheDefaults.Serialize(new Kept(spoken.Voice, spoken.Language, (long)spoken.Duration.TotalMilliseconds, spoken.Characters, spoken.IpaSkipped)));
        return spoken;
    }

    /// <summary>Not kept here: a track is large, and what it is made for keeps what comes of it.</summary>
    public async Task<SpeechAudio> SpeakTrackAsync(IReadOnlyList<SpeechCue> cues, TimeSpan length, SpeechOptions options, bool fresh = false, CancellationToken cancellationToken = default) {
        var spoken = await Inner.SpeakTrackAsync(cues, length, options, fresh, cancellationToken);
        _credits.Saw(spoken.CreditsLeft);
        return spoken;
    }

    /// <summary>Costs nothing, so it is not kept: the list is the service's as it is now.</summary>
    public Task<SpeechVoices> GetVoicesAsync(CancellationToken cancellationToken = default) => Inner.GetVoicesAsync(cancellationToken);

    public void ClearCache() => _cache.ClearAll();

    public void Dispose() {
        try { Inner.Dispose(); } finally { _cache.Dispose(); }
    }

    // the text goes last, so nothing in it can pass for a separator
    static string keyOf(string text, SpeechOptions o) => string.Join('|', "speak", "v1", o.Voice?.Trim(), o.Language?.Trim().ToLowerInvariant(),
        string.IsNullOrWhiteSpace(o.Voice) ? o.Quality.ToString() : "", o.Format.ToString(), o.Speed.ToString("R", CultureInfo.InvariantCulture))
        + (o.Gender != null && string.IsNullOrWhiteSpace(o.Voice) ? "|" + o.Gender : "") + (o.Markup ? "|markup" : "") + (o.Pronunciations.Count == 0 ? "" : "|" + JsonSerializer.Serialize(o.Pronunciations, ServiceAnswerCacheDefaults.Json)) + "|" + text.Trim();

    static Kept? read(string info) {
        try {
            return JsonSerializer.Deserialize<Kept>(info, ServiceAnswerCacheDefaults.Json);
        } catch (JsonException) {
            return null;
        }
    }
}
