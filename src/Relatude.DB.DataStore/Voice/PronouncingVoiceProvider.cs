using Relatude.DB.Common;

namespace Relatude.DB.Voice;

/// <summary>
/// A voice provider that says words as the database's list has them (<see cref="Words"/>), in every call: a page read
/// aloud, a voice-over. A call's own pronunciations go before them. Only the words a text has are sent with it, so a
/// change of the list has no other text read, nor paid for, again.
/// </summary>
public sealed class PronouncingVoiceProvider(IVoiceProvider inner) : IVoiceProvider, ICachingServiceProvider {
    // what the service takes with a call
    const int _most = 1000;

    volatile IReadOnlyList<Pronunciation> _words = [];
    public IReadOnlyList<Pronunciation> Words { get => _words; set => _words = value ?? []; }

    public IVoiceProvider Inner { get; } = inner ?? throw new ArgumentNullException(nameof(inner));
    public IVoiceProvider Service => Inner.Service;
    public string Name => Inner.Name;

    public Task<SpeechAudio> SpeakAsync(string text, SpeechOptions options, bool fresh = false, CancellationToken cancellationToken = default)
        => Inner.SpeakAsync(text, withWords(options, [text]), fresh, cancellationToken);

    public Task<SpeechAudio> SpeakTrackAsync(IReadOnlyList<SpeechCue> cues, TimeSpan length, SpeechOptions options, bool fresh = false, CancellationToken cancellationToken = default)
        => Inner.SpeakTrackAsync(cues, length, withWords(options, cues?.Select(c => c.Text)), fresh, cancellationToken);

    SpeechOptions withWords(SpeechOptions options, IEnumerable<string?>? texts) {
        var words = _words;
        if (words.Count == 0 || options == null || texts == null) return options!;
        var given = options.Pronunciations.Select(p => p.Word.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var said = texts as IReadOnlyCollection<string?> ?? [.. texts];
        // the service says what is a word of its own: here it is enough that it may be one
        var found = words.Where(w => !given.Contains(w.Word.Trim()) && w.Word.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries) is [var first, ..]
            && said.Any(t => t?.Contains(first, StringComparison.OrdinalIgnoreCase) == true)).Take(Math.Max(0, _most - given.Count)).ToArray();
        return found.Length == 0 ? options : options with { Pronunciations = [.. options.Pronunciations, .. found] };
    }

    public Task<SpeechVoices> GetVoicesAsync(CancellationToken cancellationToken = default) => Inner.GetVoicesAsync(cancellationToken);
    public void ClearCache() => (Inner as ICachingServiceProvider)?.ClearCache();
    public void Dispose() => Inner.Dispose();
}
