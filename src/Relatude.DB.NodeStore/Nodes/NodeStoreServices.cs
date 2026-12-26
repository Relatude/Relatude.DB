using Relatude.DB.AI;
using Relatude.DB.Common;
using Relatude.DB.DataStores;
using Relatude.DB.Email;
using Relatude.DB.FileToText;
using Relatude.DB.Imaging;
using Relatude.DB.IPLookup;
using Relatude.DB.SMS;
using Relatude.DB.Voice;
using Relatude.DB.Translation;

namespace Relatude.DB.Nodes;

/// <summary>
/// The services a database offers application code beside its data, reached as <see cref="NodeStore.Services"/>:
/// <code>
/// var summary = await db.Services.AI.GetCompletionAsync("Summarise in one sentence: " + article.Body);
/// var seen = await db.Services.AI.GetChatCompletionAsync(new AIChatRequest("What does this show?", AIImage.FromBytes(photo)) { Instructions = "Answer in Norwegian." });
/// var cutout = await db.Services.Imaging.RemoveBackgroundAsync(photo);
/// var text = await db.Services.FileToText.ExtractTextAsync(bytes, "contract.pdf", ["nb", "en"]);
/// var norwegian = await db.Services.Translation.TranslateAsync("Good morning", "nb");
/// var spoken = await db.Services.Voice.SpeakAsync(article.Body, "nb");
/// await db.Services.SMS.SendAsync("+4712345678", "Your code is 1234");
/// await db.Services.Email.SendAsync("kari@example.com", "Your order", "Thank you for your order.");
/// var visitor = await db.Services.IPLookup.LookUpAsync(request.Ip, request.UserAgent);
/// </code>
/// <para>They are here so application code can use the accounts the database is already configured with - on a
/// server, the installation's own Relatude license - rather than holding vendor accounts of its own. Inside the
/// database, semantic search uses <see cref="AI"/>, and file analysis uses <see cref="Imaging"/> and
/// <see cref="FileToText"/> when it is turned on (LocalSettings.EnableImageMetaAnalysisByDefault, EnableImageCropModeAnalysisByDefault,
/// EnableFileTextIndexingByDefault, EnableVideoAndAudioFileTextIndexingByDefault, or the same switches on a
/// file property).</para>
/// <para>Each one throws when the database has none, so check its <c>Has</c> property first on a path that
/// has to work either way. The providers are owned by the store and disposed with it; a store made by
/// <see cref="NodeStore.Context"/> shares them.</para>
/// </summary>
public sealed class NodeStoreServices {
    readonly IDataStore _datastore;
    readonly ISMSProvider? _sms;
    readonly IImagingProvider? _imaging;
    readonly IFileToTextProvider? _fileToText;
    readonly ITranslationProvider? _translation;
    readonly IIPLookupProvider? _ipLookup;
    readonly IEmailProvider? _email;
    readonly IServiceAnswerCache? _aiAnswers;
    readonly PronouncingVoiceProvider? _voice;

    internal NodeStoreServices(IDataStore datastore, ISMSProvider? sms, IImagingProvider? imaging, IFileToTextProvider? fileToText, ITranslationProvider? translation,
        IIPLookupProvider? ipLookup, IEmailProvider? email, IServiceAnswerCache? aiAnswers = null, IVoiceProvider? voice = null) {
        _datastore = datastore;
        _sms = sms;
        _imaging = imaging;
        _fileToText = fileToText;
        _translation = translation;
        _ipLookup = ipLookup;
        _email = email;
        _aiAnswers = aiAnswers;
        _voice = voice == null ? null : new PronouncingVoiceProvider(voice);
    }

    /// <summary>
    /// The AI engine - embeddings and completions - as configured for this database. Semantic search uses
    /// it by itself; application code can use it for completions and embeddings of its own, and
    /// <see cref="AIEngine.GetChatCompletionAsync"/> for instructions kept apart from the user's text, and pictures.
    /// <para>Throws when no AI is configured, so check <see cref="HasAI"/> first on a path that has to work either way.</para>
    /// </summary>
    public AIEngine AI => _datastore.AI;
    /// <summary>Whether an AI engine is configured, and <see cref="AI"/> can therefore be used.</summary>
    public bool HasAI => _datastore.HasAIEngine;

    /// <summary>
    /// An AI provider the application calls itself, rather than <see cref="AI"/>, keeping the answers its requests ask
    /// to keep (<see cref="AIChatRequest.CacheAnswer"/>) where <see cref="AI"/> keeps them: a <see cref="CachingAIProvider"/>
    /// over this database's answer cache, the provider as it is on a database without one. Disposing what it answers
    /// disposes the provider, never the cache.
    /// </summary>
    /// <param name="provider">The provider asked when nothing is kept.</param>
    /// <param name="identity">What answers beside the request, so answers of other models are told apart:
    /// <see cref="CachingAIProvider.IdentityOf"/> of the provider's settings.</param>
    public IAIProvider WithAnswerCache(IAIProvider provider, string identity)
        => _aiAnswers == null ? provider : new CachingAIProvider(provider, _aiAnswers, identity, ownsCache: false);

    /// <summary>
    /// Sends text messages, as configured for this database: a confirmation, a one-time code, sent through
    /// the account the database is already configured with rather than a gateway account of its own.
    /// <para>Throws when no SMS provider is configured, so check <see cref="HasSMS"/> first on a path that
    /// has to work either way. The provider is owned by the store, so it is not something to dispose after a message.</para>
    /// </summary>
    public ISMSProvider SMS => _sms ?? throw new Exception("No SMS provider is configured for this database. Set one under Messaging in the admin UI, or as SMSSettings in relatude.db.json. ");
    /// <summary>Whether an SMS provider is configured, and <see cref="SMS"/> can therefore be used.</summary>
    public bool HasSMS => _sms != null;

    /// <summary>
    /// Sends e-mail, as configured for this database: a receipt, a password reset, a newsletter, sent
    /// through the account the database is already configured with rather than a mail account of its own.
    /// <para>Throws when no e-mail provider is configured, so check <see cref="HasEmail"/> first on a path that
    /// has to work either way. The provider is owned by the store, so it is not something to dispose after a message.</para>
    /// </summary>
    public IEmailProvider Email => _email ?? throw new Exception("No e-mail provider is configured for this database. Set one under Messaging in the admin UI, or as EmailSettings in relatude.db.json. ");
    /// <summary>Whether an e-mail provider is configured, and <see cref="Email"/> can therefore be used.</summary>
    public bool HasEmail => _email != null;

    /// <summary>
    /// Image AI - creating images, changing them, saying what they show - as configured for this database.
    /// On a server it is always there, calling the hosted Relatude Imaging service with the installation's
    /// license unless the database's ImagingSettings name another.
    /// <para>Throws when no imaging provider was given, so check <see cref="HasImaging"/> first on a path
    /// that has to work either way.</para>
    /// </summary>
    public IImagingProvider Imaging => _imaging ?? throw new Exception("No imaging provider is configured for this database. A database on a server has the Relatude Imaging service; a store built from code is given one in its constructor. ");
    /// <summary>Whether an imaging provider is configured, and <see cref="Imaging"/> can therefore be used.</summary>
    public bool HasImaging => _imaging != null;

    /// <summary>
    /// The text of files - documents, spreadsheets, PDFs, e-mails, and pictures read by OCR - as configured
    /// for this database, for application code to index or show. On a server it is always there, calling the
    /// hosted Relatude FileToText service with the installation's license unless the database's
    /// FileToTextSettings name another.
    /// <para>Throws when no provider was given, so check <see cref="HasFileToText"/> first on a path that has
    /// to work either way.</para>
    /// </summary>
    public IFileToTextProvider FileToText => _fileToText ?? throw new Exception("No file-to-text provider is configured for this database. A database on a server has the Relatude FileToText service; a store built from code is given one in its constructor. ");
    /// <summary>Whether a file-to-text provider is configured, and <see cref="FileToText"/> can therefore be used.</summary>
    public bool HasFileToText => _fileToText != null;

    /// <summary>
    /// Translation - texts translated, and the languages they are in found, many in one call - as configured
    /// for this database. On a server it is always there, calling the hosted Relatude Translation service
    /// with the installation's license unless the database's TranslationSettings name another.
    /// <para>Throws when no translation provider was given, so check <see cref="HasTranslation"/> first on a
    /// path that has to work either way.</para>
    /// </summary>
    public ITranslationProvider Translation => _translation ?? throw new Exception("No translation provider is configured for this database. A database on a server has the Relatude Translation service; a store built from code is given one in its constructor. ");
    /// <summary>Whether a translation provider is configured, and <see cref="Translation"/> can therefore be used.</summary>
    public bool HasTranslation => _translation != null;

    /// <summary>
    /// Texts read aloud, as sound files to store or play - as configured for this database. On a server it is
    /// always there, calling the hosted Relatude Voice service with the installation's license unless
    /// the database's VoiceSettings name another.
    /// <para>Throws when no voice provider was given, so check <see cref="HasVoice"/> first on a
    /// path that has to work either way.</para>
    /// </summary>
    public IVoiceProvider Voice => _voice ?? throw new Exception("No voice provider is configured for this database. A database on a server has the Relatude Voice service; a store built from code is given one in its constructor. ");
    /// <summary>Whether a voice provider is configured, and <see cref="Voice"/> can therefore be used.</summary>
    public bool HasVoice => _voice != null;

    /// <summary>
    /// How words are said in everything the database has read aloud, voice-overs too. Kept for as long as the store is open:
    /// set it as the store opens. With Relatude.DB.Web, the installation node's list is set here.
    /// </summary>
    public IReadOnlyList<Pronunciation> VoicePronunciations {
        get => _voice?.Words ?? [];
        set { if (_voice != null) _voice.Words = value; }
    }

    /// <summary>
    /// Who is behind a request - where its address is, whether it is a bot's, what its user agent says,
    /// and what the visitor's browser said about itself on the page (the bot check, <see cref="IIPLookupProvider.GetBotScriptTag"/>) -
    /// and the icons of sites, for code that logs or analyses traffic. On a server it is always there,
    /// calling the hosted Relatude IP lookup service with the installation's license, which needs the
    /// feature "iplookup", unless the database's IPLookupSettings name another. Nothing is charged.
    /// <para>Throws when no IP lookup provider was given, so check <see cref="HasIPLookup"/> first on a
    /// path that has to work either way.</para>
    /// </summary>
    public IIPLookupProvider IPLookup => _ipLookup ?? throw new Exception("No IP lookup provider is configured for this database. A database on a server has the Relatude IP lookup service; a store built from code is given one in its constructor. ");
    /// <summary>Whether an IP lookup provider is configured, and <see cref="IPLookup"/> can therefore be used.</summary>
    public bool HasIPLookup => _ipLookup != null;

    /// <summary>
    /// Empties the answer caches of the Imaging, FileToText, Translation and Voice providers that keep one
    /// (see <see cref="ICachingServiceProvider"/>) and the AI answers kept (<see cref="AIChatRequest.CacheAnswer"/>),
    /// so every question goes to the service again. The AI embedding cache is the data store's, and is cleared with it.
    /// Done by <c>NodeStore.MaintenanceAsync(MaintenanceAction.ClearAiCache)</c>.
    /// </summary>
    public void ClearCaches() {
        (_imaging as ICachingServiceProvider)?.ClearCache();
        (_fileToText as ICachingServiceProvider)?.ClearCache();
        (_translation as ICachingServiceProvider)?.ClearCache();
        (_voice as ICachingServiceProvider)?.ClearCache();
        _aiAnswers?.ClearAll();
    }

    // the AI engine is the data store's, and goes with it. Each is disposed even when one before it
    // throws: the caching providers hold their cache files, and a database opened again on this
    // machine - by a soft restart, say - would wait for files nothing is ever going to release
    internal void DisposeProviders() {
        try { _sms?.Dispose(); } finally {
            try { _email?.Dispose(); } finally {
                try { _imaging?.Dispose(); } finally {
                    try { _fileToText?.Dispose(); } finally {
                        try { _translation?.Dispose(); } finally {
                            try { _ipLookup?.Dispose(); } finally {
                                try { _voice?.Dispose(); } finally {
                                    _aiAnswers?.Dispose();
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}
