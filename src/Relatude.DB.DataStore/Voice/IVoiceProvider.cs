namespace Relatude.DB.Voice;

/// <summary>
/// Texts read aloud on behalf of the database, reached through <c>NodeStore.Services.Voice</c>, so application
/// code holds no vendor account of its own.
/// <para><c>RelatudeServicesVoiceProvider</c>, which ships, calls the hosted Relatude Voice service and
/// charges each call to the license. An implementation of your own is built once when the database is configured and
/// disposed with it, so it must be safe to call from several threads at once.</para>
/// </summary>
public interface IVoiceProvider : IDisposable {
    /// <summary>What this provider is, for the admin UI and the log.</summary>
    string Name { get; }

    /// <summary>The provider that does the work, behind the machine's cache and the database's pronunciations.</summary>
    IVoiceProvider Service => this;

    /// <summary>
    /// The text read aloud, as one sound file. The options name a voice, or a language for the service to choose a voice
    /// for; one of the two is required. The service keeps what it made, and gives it again for the same call at the price
    /// it sets for that; <paramref name="fresh"/> has it made, and paid for, again. A database on a server keeps it too, and
    /// answers the same call itself for nothing (<see cref="CachingVoiceProvider"/>), but only so much and for so long: store
    /// a sound you serve, in a file property for instance.
    /// </summary>
    Task<SpeechAudio> SpeakAsync(string text, SpeechOptions options, bool fresh = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Texts read aloud at their times, as one WAV file of 16 bit mono sound as long as <paramref name="length"/>: each is
    /// heard from its start, or as soon after it as the one before is done, and read faster where it would run into the
    /// next. What a transcript is read aloud with. A provider that does it says so by <see cref="SpeechVoices.MaxTrackSeconds"/>;
    /// format and speed of the options are not used, and markup is not taken.
    /// </summary>
    Task<SpeechAudio> SpeakTrackAsync(IReadOnlyList<SpeechCue> cues, TimeSpan length, SpeechOptions options, bool fresh = false, CancellationToken cancellationToken = default)
        => throw new NotSupportedException(Name + " does not read texts aloud at given times. ");

    /// <summary>The voices there are, with what a call costs and how much it may carry. Costs nothing, and needs no license.</summary>
    Task<SpeechVoices> GetVoicesAsync(CancellationToken cancellationToken = default);

    /// <summary>The text read aloud as MP3 by the service's standard voice for a language, such as nb or en-GB.</summary>
    Task<SpeechAudio> SpeakAsync(string text, string language, CancellationToken cancellationToken = default)
        => SpeakAsync(text, new SpeechOptions { Language = language }, false, cancellationToken);
}

/// <summary>A text of a track (<see cref="IVoiceProvider.SpeakTrackAsync"/>) and when it is to be heard, from the start of the track.</summary>
public sealed record SpeechCue(TimeSpan Start, string Text);

/// <summary>How a text is read.</summary>
public sealed record SpeechOptions {
    /// <summary>A voice by its <see cref="SpeechVoice.Id"/>, such as nb-NO-PernilleNeural. Null has the service choose one for <see cref="Language"/>.</summary>
    public string? Voice { get; init; }

    /// <summary>The language of the text, a BCP 47 code. With a <see cref="Voice"/> it is one the voice speaks beside its own (<see cref="SpeechVoice.MoreLanguages"/>).</summary>
    public string? Language { get; init; }

    /// <summary>The kind of voice the service chooses. Not every language has an HD voice, and it costs more. A <see cref="Voice"/> has its own quality, and this is then not used.</summary>
    public SpeechQuality Quality { get; init; } = SpeechQuality.Standard;

    /// <summary>
    /// Whether the voice the service chooses is to be female or male; null for no wish. The service has one of each for
    /// most languages, which may be an HD voice and is then priced as one, and takes another where a language has none. A
    /// <see cref="Voice"/> is what it is, and this is then not used.
    /// </summary>
    public SpeechGender? Gender { get; init; }

    public SpeechFormat Format { get; init; } = SpeechFormat.Mp3;

    /// <summary>How fast, 1 being the voice's own speed. Only for voices that take it (<see cref="SpeechVoice.TakesSpeed"/>).</summary>
    public double Speed { get; init; } = 1;

    /// <summary>How words of the text are said. They go before those of the database (<c>NodeStore.Services.VoicePronunciations</c>), which are said so in every call.</summary>
    public IReadOnlyList<Pronunciation> Pronunciations { get; init; } = [];

    /// <summary>
    /// Whether the text has tags: <c>&lt;sub alias="sequel"&gt;SQL&lt;/sub&gt;</c>, <c>&lt;phoneme ph="təˈmeɪtoʊ"&gt;tomato&lt;/phoneme&gt;</c>
    /// and <c>&lt;break time="500ms"/&gt;</c>. Any other is refused, and a &lt; that begins no tag is written &amp;lt;. Without it,
    /// tags are read aloud as they stand.
    /// </summary>
    public bool Markup { get; init; }
}

public enum SpeechQuality {
    Standard,
    Hd,
}

public enum SpeechGender {
    Female,
    Male,
}

public enum SpeechFormat {
    Mp3,
    Wav,
}

/// <summary>
/// A text read aloud: the sound file, the voice and the language it was read in, and how long it plays. Characters is what
/// the call was priced by, Credits what it cost and CreditsLeft what is left on the license's account. Cached says the
/// service had made it before.
/// </summary>
public sealed record SpeechAudio(byte[] Bytes, SpeechFormat Format, string Voice, string Language, TimeSpan Duration, int Characters, int Credits, int CreditsLeft, bool Cached) {
    public string MediaType => Format == SpeechFormat.Wav ? "audio/wav" : "audio/mpeg";
    /// <summary>".mp3" or ".wav", for naming the file it is stored as.</summary>
    public string FileExtension => Format == SpeechFormat.Wav ? ".wav" : ".mp3";
    /// <summary>Whether a word was not said by the sounds given for it (<see cref="Pronunciation.Ipa"/>): the voice takes none, or does not know one of them.</summary>
    public bool IpaSkipped { get; init; }
}

/// <summary>
/// The voices, and Aliases, other codes taken for some languages. Then the price, in characters a credit buys: read by a
/// standard voice, by an HD one, and of speech made before (0: free). Then the limits of a call.
/// </summary>
public sealed record SpeechVoices(SpeechVoice[] Voices, IReadOnlyDictionary<string, string> Aliases,
    int CharsPerCredit, int HdCharsPerCredit, int CachedCharsPerCredit, int MaxTextChars, double MinSpeed, double MaxSpeed) {
    /// <summary>The longest track <see cref="IVoiceProvider.SpeakTrackAsync"/> makes in a call; 0 when it makes none.</summary>
    public int MaxTrackSeconds { get; init; }

    /// <summary>How many words a call may give the pronunciation of; 0 when the service takes none, nor markup.</summary>
    public int MaxPronunciations { get; init; }

    /// <summary>Whether there is a voice for a language, by its code or the first part of it.</summary>
    public bool Speaks(string language) {
        var code = Aliases.FirstOrDefault(a => a.Key.Equals(language, StringComparison.OrdinalIgnoreCase)).Value ?? language;
        return Voices.Any(v => primary(v.Language).Equals(primary(code), StringComparison.OrdinalIgnoreCase));
        static string primary(string code) => code.Split('-', '_')[0];
    }
}

/// <summary>
/// One voice: its Id, which a call names it by, its name, its own language and what that is called, "female", "male" or
/// "neutral", and the other languages it speaks. Default says it is the one the service chooses for its language and quality.
/// </summary>
public sealed record SpeechVoice(string Id, string Name, string Language, string LanguageName, string Gender, SpeechQuality Quality,
    string[] MoreLanguages, bool Default, bool TakesSpeed) {
    /// <summary>Whether it can be told the sounds of a word (<see cref="Pronunciation.Ipa"/>).</summary>
    public bool TakesIpa { get; init; }

    /// <summary>Whether it is the one the service takes for its language when a call names neither a voice, an HD one nor a gender.</summary>
    public bool Chosen { get; init; } = Default && Quality == SpeechQuality.Standard;

    /// <summary>How many characters one credit buys read by it; null where the service says it by the quality alone.</summary>
    public int? CharsPerCredit { get; init; }
}

/// <summary>How the database reaches a voice service. The hosted Relatude service needs none of it on a server, which calls it with the installation's own license.</summary>
public class VoiceProviderSettings {
    /// <summary>Which implementation is used. Empty or "RelatudeServices" is the hosted Relatude Voice service; anything else is taken as the full type name of a custom provider.</summary>
    public string? TypeName { get; set; }

    /// <summary>The root of the service. Empty uses the provider's own default; set it for a self-hosted or test deployment.</summary>
    public string? ServiceUrl { get; set; }

    /// <summary>The key a custom provider sends with. The Relatude service uses the license's API key, falling back to this one only where the server has none, or where the provider is built from code.</summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Where the sound the service made is kept on this machine, so the same text is not sent, nor paid for, again:
    /// Native (the default) as files in a folder beside the AI embedding cache, Memory while the process runs, None to
    /// ask the service every time.
    /// </summary>
    public Relatude.DB.Common.ServiceCacheType CacheType { get; set; } = Relatude.DB.Common.ServiceCacheType.Native;

    /// <summary>How much sound the Native cache keeps, in megabytes; the least lately used goes first. An hour of MP3 is about 43 MB.</summary>
    public int CacheMaxSizeInMb { get; set; } = 500;
}
