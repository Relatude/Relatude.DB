using System.Globalization;
using System.Text;
using System.Text.Json;
using Relatude.DB.Common;
using Relatude.DB.Http;

namespace Relatude.DB.Voice;

/// <summary>
/// Text to speech through the hosted Relatude Voice service (Relatude.DB.Services.Voice). The service holds
/// the vendor's credentials and charges every call to the license behind the API key, which needs its "voice" credit
/// account with a balance. A refusal comes back as a <see cref="RelatudeServiceException"/> with the service's own reason.
/// <para>A call is paid for before the service hands it to a vendor, and the credits are never given back, so it is
/// repeated only on the two answers the service gives before any money moves (429 and 503).</para>
/// </summary>
public class RelatudeServicesVoiceProvider : IVoiceProvider {
    /// <summary>The hosted service, used when the settings name no other.</summary>
    public const string DefaultServiceUrl = "https://voice.relatude.com";

    /// <summary>The short name this provider is configured under, beside its own type name.</summary>
    public const string ShortName = "RelatudeServices";

    readonly RelatudeServiceClient _client;

    public RelatudeServicesVoiceProvider(VoiceProviderSettings settings) : this(settings, null) { }

    /// <param name="settings">Where the service is, and the key to use when there is no license key.</param>
    /// <param name="licenseApiKey">The API key of the installation's license, asked for at every call and used before <see cref="VoiceProviderSettings.ApiKey"/>.</param>
    public RelatudeServicesVoiceProvider(VoiceProviderSettings settings, Func<string?>? licenseApiKey) {
        ArgumentNullException.ThrowIfNull(settings);
        ServiceUrl = RootUrl(settings.ServiceUrl);
        _client = new RelatudeServiceClient(Name, ServiceUrl + "/api/voice", () => {
            var key = licenseApiKey?.Invoke();
            return string.IsNullOrWhiteSpace(key) ? settings.ApiKey : key;
        }, "There is no API key to call the Relatude Voice service with. The service charges every call to a license: "
            + "set this installation's license key and API key under Services in the admin UI, or give the voice settings an API key of their own. ",
            // the service gives each provider three minutes, and a call may go on to a second one
            TimeSpan.FromMinutes(7));
    }

    /// <summary>The root of the service this provider calls, without a trailing slash.</summary>
    public string ServiceUrl { get; }

    public static string RootUrl(string? serviceUrl) => (string.IsNullOrWhiteSpace(serviceUrl) ? DefaultServiceUrl : serviceUrl.Trim()).TrimEnd('/');

    /// <summary>Whether a configured provider type name means this provider, by either of its names.</summary>
    public static bool IsProviderName(string? typeName) =>
        !string.IsNullOrWhiteSpace(typeName)
        && (typeName.Trim().Equals(nameof(RelatudeServicesVoiceProvider), StringComparison.OrdinalIgnoreCase)
            || typeName.Trim().Equals(ShortName, StringComparison.OrdinalIgnoreCase));

    public string Name => "Relatude Voice service";

    public async Task<SpeechAudio> SpeakAsync(string text, SpeechOptions options, bool fresh = false, CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(options);
        var voice = trimmed(options.Voice);
        var language = trimmed(options.Language);
        if (voice == null && language == null) throw new ArgumentException("Name a voice, or the language of the text for the service to choose one. ", nameof(options));
        var wav = options.Format == SpeechFormat.Wav;
        // the service refuses what a call need not say, so only what differs from its own choice is sent
        var body = write(w => {
            w.WriteString("text", text);
            if (voice != null) w.WriteString("voice", voice);
            if (language != null) w.WriteString("language", language);
            if (voice == null) writeChoice(w, options);
            if (wav) w.WriteString("format", "wav");
            if (options.Speed != 1) w.WriteNumber("speed", options.Speed);
            writeWords(w, options.Pronunciations);
            if (options.Markup) w.WriteBoolean("markup", true);
        });
        return await soundAsync("speak", body, wav, voice, language, fresh, cancellationToken);
    }

    public async Task<SpeechAudio> SpeakTrackAsync(IReadOnlyList<SpeechCue> cues, TimeSpan length, SpeechOptions options, bool fresh = false, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(options);
        if (cues == null || cues.Count == 0) throw new ArgumentException("There is nothing to read. ", nameof(cues));
        var voice = trimmed(options.Voice);
        var language = trimmed(options.Language);
        if (options.Markup) throw new ArgumentException("Texts read at their times have no markup. ", nameof(options));
        if (voice == null && language == null) throw new ArgumentException("Name a voice, or the language of the texts for the service to choose one. ", nameof(options));
        var body = write(w => {
            w.WriteStartArray("cues");
            foreach (var cue in cues) {
                w.WriteStartObject();
                w.WriteNumber("start", Math.Round(cue.Start.TotalSeconds, 3));
                w.WriteString("text", cue.Text);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteNumber("length", Math.Round(length.TotalSeconds, 3));
            if (voice != null) w.WriteString("voice", voice);
            if (language != null) w.WriteString("language", language);
            if (voice == null) writeChoice(w, options);
            writeWords(w, options.Pronunciations);
        });
        return await soundAsync("track", body, true, voice, language, fresh, cancellationToken);
    }

    async Task<SpeechAudio> soundAsync(string operation, string body, bool wav, string? voice, string? language, bool fresh, CancellationToken cancellationToken) {
        var (response, _) = await _client.PostAsync(operation, body, fresh, [], cancellationToken);
        using (response) {
            var sound = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            var type = response.Content.Headers.ContentType?.MediaType ?? "";
            if (sound.Length == 0 || !type.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
                throw new RelatudeServiceException(0, $"The {Name} answered a text to read aloud with {sound.Length} bytes of '{type}' rather than sound. ");
            return new SpeechAudio(sound, wav ? SpeechFormat.Wav : SpeechFormat.Mp3,
                RelatudeServiceClient.Header(response, "X-Voice") ?? voice ?? "",
                RelatudeServiceClient.Header(response, "X-Language") ?? language ?? "",
                TimeSpan.FromMilliseconds(RelatudeServiceClient.IntHeader(response, "X-Duration-Ms")),
                RelatudeServiceClient.IntHeader(response, "X-Characters"),
                RelatudeServiceClient.IntHeader(response, "X-Credits"),
                RelatudeServiceClient.IntHeader(response, "X-Credits-Left"),
                RelatudeServiceClient.WasCached(response)) { IpaSkipped = RelatudeServiceClient.Header(response, "X-Ipa") == "skipped" };
        }
    }

    sealed record VoiceAnswer(string? Id, string? Name, string? Language, string? LanguageName, string? Gender, string? Quality, string[]? MoreLanguages, bool Default, bool TakesSpeed, bool TakesIpa, bool? Chosen, int? CharsPerCredit);
    sealed record VoicesAnswer(VoiceAnswer[]? Voices, Dictionary<string, string>? Aliases, int CharsPerCredit, int HdCharsPerCredit, int CachedCharsPerCredit, int MaxTextChars, double MinSpeed, double MaxSpeed, int MaxTrackSeconds, int MaxPronunciations);

    public async Task<SpeechVoices> GetVoicesAsync(CancellationToken cancellationToken = default) {
        var json = await _client.GetAsync("voices", cancellationToken);
        var answer = _client.Parse<VoicesAnswer>(json, "voices", "a list of voices");
        var voices = (answer.Voices ?? []).Where(v => !string.IsNullOrEmpty(v.Id)).Select(v => {
            var voice = new SpeechVoice(v.Id!, v.Name ?? v.Id!, v.Language ?? "", v.LanguageName ?? v.Language ?? "",
                v.Gender ?? "", string.Equals(v.Quality, "hd", StringComparison.OrdinalIgnoreCase) ? SpeechQuality.Hd : SpeechQuality.Standard, v.MoreLanguages ?? [], v.Default, v.TakesSpeed) { TakesIpa = v.TakesIpa, CharsPerCredit = v.CharsPerCredit };
            return v.Chosen is { } chosen ? voice with { Chosen = chosen } : voice;
        }).ToArray();
        return new SpeechVoices(voices, new Dictionary<string, string>(answer.Aliases ?? [], StringComparer.OrdinalIgnoreCase),
            answer.CharsPerCredit, answer.HdCharsPerCredit, answer.CachedCharsPerCredit, answer.MaxTextChars, answer.MinSpeed, answer.MaxSpeed) { MaxTrackSeconds = answer.MaxTrackSeconds, MaxPronunciations = answer.MaxPronunciations };
    }

    static string? trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    static void writeChoice(Utf8JsonWriter w, SpeechOptions options) {
        if (options.Quality == SpeechQuality.Hd) w.WriteString("quality", "hd");
        if (options.Gender is { } gender) w.WriteString("gender", gender == SpeechGender.Male ? "male" : "female");
    }

    static void writeWords(Utf8JsonWriter w, IReadOnlyList<Pronunciation> words) {
        if (words.Count == 0) return;
        w.WriteStartArray("pronunciations");
        foreach (var word in words) {
            w.WriteStartObject();
            w.WriteString("word", word.Word);
            if (trimmed(word.Say) is { } say) w.WriteString("say", say);
            if (trimmed(word.Ipa) is { } ipa) w.WriteString("ipa", ipa);
            if (trimmed(word.Language) is { } language) w.WriteString("language", language);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    static string write(Action<Utf8JsonWriter> properties) {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) {
            w.WriteStartObject();
            properties(w);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public void Dispose() {
        _client.Dispose();
        GC.SuppressFinalize(this);
    }
}
