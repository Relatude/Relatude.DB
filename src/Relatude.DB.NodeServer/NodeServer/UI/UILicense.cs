using Relatude.DB.AI;
using Relatude.DB.Email;
using Relatude.DB.NodeServer.Settings;
using Relatude.DB.SMS;

namespace Relatude.DB.NodeServer.UI;

/// <summary>
/// The Relatude Services page: where this installation stands with Relatude.License, and the keys that put it
/// there. Reading is <see cref="LicenseLogin.DescribeAsync"/>; writing goes through the settings
/// accessor, so a key decided by configuration is refused here exactly as it is on the settings
/// page rather than being written to a file the overlay would win over at the next start. The one
/// key the page takes is the API key; the license key is looked up from it (<c>license.lookUp</c>).
///
/// <para>Deliberately not cached. It is asked when the page opens and after anything changes, which
/// is rare, and a stale answer about whether a license is valid is worse than a round trip.</para>
/// </summary>
sealed class UILicense(RelatudeDBServer server) {
    /// <summary>The settings the page edits. The API key is secret, so it is written but never read back - only its first five characters, to tell which one is saved.</summary>
    static readonly string[] _paths = [
        nameof(RelatudeDBServerSettings.LicenseKey),
        nameof(RelatudeDBServerSettings.ApiKey),
        nameof(RelatudeDBServerSettings.AllowLicenseeAdminLogin),
        nameof(RelatudeDBServerSettings.DoNotShareUsageCounts),
#if DEBUG
        nameof(RelatudeDBServerSettings.ServicesServerUrl),
#endif
    ];

    /// <summary>
    /// Whether the page shows and edits the license server address. Only a debug build of the server
    /// does, matching the settings catalog: the address is still sent, since the page builds its
    /// portal links from it, but a release build does not put it on screen.
    /// </summary>
#if DEBUG
    const bool _showLicenseServer = true;
#else
    const bool _showLicenseServer = false;
#endif

    internal void Register(UICommands commands) {
        commands.Register("license.status", async ctx => await describe());
        // Only the API key is pasted in. Before it is saved it is checked with the license server,
        // whose answer names the license - and so the license key, which is saved beside it. A key
        // the server does not take is refused here with its reason rather than saved.
        commands.Register("license.lookUp", async ctx => await lookUp(ctx.Payload<LookUpPayload>().ApiKey, ctx.Http.RequestAborted));
        // Whether Cloud sign-in works on the address the page is open on, which only the page knows:
        // behind a proxy the request's host name may be another.
        commands.Register("license.signInAddress", async ctx => await server.LicenseLogin.CheckSignInAddressAsync(ctx.Payload<SignInAddressPayload>().Url, ctx.Http.RequestAborted));
        // Getting a license without copying a key by hand: the page opens the claim url in a tab and
        // asks here every couple of seconds until somebody has answered it. The keys come back to the
        // page, which saves them the way it saves any other setting.
        commands.Register("license.pairStart", async ctx => await server.LicenseLogin.StartPairingAsync(ctx.Http.Request.Host.Value, ctx.Http.RequestAborted));
        commands.Register("license.pairPoll", async ctx => await server.LicenseLogin.PollPairingAsync(ctx.Payload<PairingPayload>().PairingId ?? "", ctx.Http.RequestAborted));
        commands.Register("license.pairCancel", async ctx => {
            await server.LicenseLogin.CancelPairingAsync(ctx.Payload<PairingPayload>().PairingId ?? "", ctx.Http.RequestAborted);
            return null;
        });
        commands.Register("license.smsTest", async ctx => await sendTestSms(ctx.Payload<SmsTestPayload>(), ctx.Http.RequestAborted));
        commands.Register("license.emailTest", async ctx => await sendTestEmail(ctx.Payload<EmailTestPayload>(), ctx.Http.RequestAborted));
        commands.Register("license.aiEmbedTest", async ctx => await embedTest(ctx.Payload<AiTestPayload>(), ctx.Http.RequestAborted));
        commands.Register("license.aiCompleteTest", async ctx => await completeTest(ctx.Payload<AiTestPayload>(), ctx.Http.RequestAborted));
    }

    sealed record PairingPayload(string? PairingId);
    sealed record SmsTestPayload(string? From, string? To, string? Message);
    sealed record EmailTestPayload(string? From, string? To, string? Subject, string? Text);
    sealed record AiTestPayload(string? ServiceUrl, string? Model, string? Text);
    sealed record LookUpPayload(string? ApiKey);
    sealed record SignInAddressPayload(string? Url);

    /// <summary>
    /// The license a pasted API key belongs to, with the key written the one way the settings hold
    /// it. Nothing is saved here: the page saves both keys through the settings command, as it does
    /// every other setting, so a key configuration decides stays locked.
    /// </summary>
    async Task<object> lookUp(string? apiKey, CancellationToken cancellationToken) {
        var text = apiKey?.Trim() ?? "";
        if (text.Length == 0) throw new Exception("Paste an API key first.");
        if (!Guid.TryParse(text, out var key)) throw new Exception("That is not an API key. An API key looks like 3f2504e0-4f89-11d3-9a0c-0305e82c3301; copy it from the license's page in Relatude Services.");
        var lookup = await server.LicenseLogin.LookUpAsync(key, cancellationToken);
        if (lookup.License is { } license) return new { ApiKey = key.ToString("D"), LicenseKey = license.Id.ToString("D"), license.Name };
        throw new Exception(lookup.State == "invalid"
            ? "Relatude Services does not accept this API key: " + lookup.Reason + " Nothing was saved."
            : "Relatude Services could not be reached to check the API key, so nothing was saved. " + lookup.Reason);
    }

    /// <summary>The key of the credit account a license needs for the Relatude SMS service to send with its API key: every message is charged to it. No feature is needed.</summary>
    internal const string SmsAccountKey = "sms";

    internal static bool CarriesSms(LicenseLogin.LicenseInfo? license) => CarriesAccount(license, SmsAccountKey);

    /// <summary>
    /// Sends one real message through the hosted Relatude SMS service with this installation's own
    /// API key, so whoever set up the license can see it works before any code depends on it. It is
    /// the service, not a database: no database's SMS settings are read, and the message is charged
    /// to the license like any other. Asked of the license server first, so a license without the "sms"
    /// account is told so here rather than by a refusal from the service. A sender goes through the
    /// same check a database's messages do (<see cref="LicenseLogin.CheckSmsSenderAsync"/>), so one
    /// that is not approved for the license is refused with the license server's reason, and nothing is sent.
    /// </summary>
    async Task<SmsReceipt> sendTestSms(SmsTestPayload payload, CancellationToken cancellationToken) {
        if (string.IsNullOrWhiteSpace(payload.To)) throw new Exception("A recipient number is required.");
        if (string.IsNullOrWhiteSpace(payload.Message)) throw new Exception("A message is required.");
        var status = await server.LicenseLogin.DescribeAsync(cancellationToken);
        if (status.State != "valid" || status.License == null) throw new Exception("There is no valid license to send with. " + status.Reason);
        if (!status.License.Active) throw new Exception("The license is " + (status.License.Expired ? "expired." : "disabled."));
        if (!CarriesSms(status.License)) throw new Exception($"This license has no '{SmsAccountKey}' credit account to charge the message to.");
        var from = string.IsNullOrWhiteSpace(payload.From) ? null : payload.From.Trim();
        using var provider = new RelatudeServicesSMSProvider(new SMSProviderSettings { ApiKey = server.Settings.ApiKey }, null, server.LicenseLogin.CheckSmsSenderAsync);
        return await provider.SendAsync(payload.To.Trim(), payload.Message, from, reference: "admin-ui-test", cancellationToken: cancellationToken);
    }

    /// <summary>The key of the credit account a license needs for the Relatude Email service to send with its API key: every recipient is charged to it. No feature is needed.</summary>
    internal const string EmailAccountKey = "email";

    internal static bool CarriesEmail(LicenseLogin.LicenseInfo? license) => CarriesAccount(license, EmailAccountKey);

    /// <summary>
    /// Sends one real e-mail through the hosted Relatude Email service with this installation's own
    /// API key, the twin of <see cref="sendTestSms"/>: no database's e-mail settings are read, and the
    /// message is charged to the license like any other. Asked of the license server first, so a license
    /// without the "email" account is told so here rather than by a refusal from the service. A sender
    /// goes through the same check a database's messages do (<see cref="LicenseLogin.CheckEmailSenderAsync"/>),
    /// so an address that is not approved for the license, nor at a domain that is, is refused with the
    /// license server's reason, and nothing is sent.
    /// </summary>
    async Task<EmailReceipt> sendTestEmail(EmailTestPayload payload, CancellationToken cancellationToken) {
        if (string.IsNullOrWhiteSpace(payload.To)) throw new Exception("A recipient address is required.");
        if (string.IsNullOrWhiteSpace(payload.Subject)) throw new Exception("A subject is required.");
        if (string.IsNullOrWhiteSpace(payload.Text)) throw new Exception("A message is required.");
        var status = await server.LicenseLogin.DescribeAsync(cancellationToken);
        if (status.State != "valid" || status.License == null) throw new Exception("There is no valid license to send with. " + status.Reason);
        if (!status.License.Active) throw new Exception("The license is " + (status.License.Expired ? "expired." : "disabled."));
        if (!CarriesEmail(status.License)) throw new Exception($"This license has no '{EmailAccountKey}' credit account to charge the message to.");
        var from = string.IsNullOrWhiteSpace(payload.From) ? null : payload.From.Trim();
        // as the interface: the one-recipient SendAsync is its default method, which the class does not repeat
        using IEmailProvider provider = new RelatudeServicesEmailProvider(new EmailProviderSettings { ApiKey = server.Settings.ApiKey }, null, server.LicenseLogin.CheckEmailSenderAsync);
        return await provider.SendAsync(payload.To.Trim(), payload.Subject.Trim(), payload.Text, from: from, reference: "admin-ui-test", cancellationToken: cancellationToken);
    }

    /// <summary>The key of the credit account the Relatude AI service charges embeddings to. It is what licenses them: no feature is needed.</summary>
    internal const string AiEmbeddingsAccountKey = "ai_embeddings";

    /// <summary>The key of the credit account the Relatude AI service charges completions to, prompt and answer.</summary>
    internal const string AiCompletionAccountKey = "ai_completion";

    /// <summary>Whether the license has the credit account with this key. Matched on the key, trimmed and ignoring case, never on the name, which is only for display.</summary>
    internal static bool CarriesAccount(LicenseLogin.LicenseInfo? license, string accountKey) =>
        license != null && license.Accounts.Any(a => string.Equals(a.Key?.Trim(), accountKey, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether the license has the feature with this key, matched as an account is: on the key, trimmed and ignoring case.</summary>
    internal static bool CarriesFeature(LicenseLogin.LicenseInfo? license, string featureKey) =>
        license != null && license.Features.Any(f => string.Equals(f.Key?.Trim(), featureKey, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The Relatude AI service a database here is set up to use, so the test panel starts from the
    /// address the installation really calls rather than from the hosted default. Null when no
    /// database uses the service, or one does with the default address.
    /// </summary>
    internal static string? ConfiguredAiServiceUrl(RelatudeDBServer server) => server.GetContainers()
        .Select(c => c.Settings.AISettings)
        .Where(a => a != null && RelatudeServicesAIProvider.IsProviderName(a.TypeName))
        .Select(a => a!.ServiceUrl)
        .FirstOrDefault(url => !string.IsNullOrWhiteSpace(url));

    /// <summary>
    /// A provider for one test call, with this installation's own API key, as the SMS test uses. It is
    /// the service, not a database: no database's AI settings are read beyond the address the page
    /// sends, and the call is charged to the license like any other. Asked of the license server
    /// first, so a license without the account the call is charged to is told so here rather than
    /// by a refusal from the service.
    /// </summary>
    async Task<RelatudeServicesAIProvider> aiTestProvider(AiTestPayload payload, string what, string accountKey, CancellationToken cancellationToken) {
        if (string.IsNullOrWhiteSpace(payload.Text)) throw new Exception(what + " is required.");
        if (await AccountRefusalAsync(server, accountKey, "AI service", cancellationToken) is { } refusal) throw new Exception(refusal);
        var url = string.IsNullOrWhiteSpace(payload.ServiceUrl) ? null : payload.ServiceUrl.Trim();
        return new RelatudeServicesAIProvider(new AIProviderSettings { ServiceUrl = url }, () => server.Settings.ApiKey);
    }

    internal static async Task<string?> AccountRefusalAsync(RelatudeDBServer server, string accountKey, string service, CancellationToken cancellationToken) {
        var status = await server.LicenseLogin.DescribeAsync(cancellationToken);
        if (status.State != "valid" || status.License == null) return $"There is no valid license to call the {service} with. " + status.Reason;
        if (!status.License.Active) return "The license is " + (status.License.Expired ? "expired." : "disabled.");
        if (!CarriesAccount(status.License, accountKey)) return $"This license has no '{accountKey}' credit account to charge the call to.";
        return null;
    }

    static string? modelOf(AiTestPayload payload) => string.IsNullOrWhiteSpace(payload.Model) ? null : payload.Model.Trim();

    /// <summary>One text turned into a vector: the model, its length, the first few values and what it cost. The whole vector is not sent back, since it says nothing to a reader.</summary>
    async Task<object> embedTest(AiTestPayload payload, CancellationToken cancellationToken) {
        using var provider = await aiTestProvider(payload, "A text to embed", AiEmbeddingsAccountKey, cancellationToken);
        var result = await provider.EmbedAsync([payload.Text!], modelOf(payload));
        var vector = result.Embeddings.Length > 0 ? result.Embeddings[0] : [];
        return new {
            result.Model,
            Dimensions = result.Dimensions > 0 ? result.Dimensions : vector.Length,
            Preview = vector.Take(8).ToArray(),
            Norm = Math.Sqrt(vector.Sum(v => (double)v * v)),
            result.Credits,
            result.CreditsLeft,
        };
    }

    /// <summary>One prompt answered: the text, the model and what it cost, prompt and answer together.</summary>
    async Task<RelatudeServicesCompletion> completeTest(AiTestPayload payload, CancellationToken cancellationToken) {
        using var provider = await aiTestProvider(payload, "A prompt", AiCompletionAccountKey, cancellationToken);
        return await provider.CompleteAsync(payload.Text!, modelOf(payload));
    }

    async Task<object> describe() {
        var status = await server.LicenseLogin.DescribeAsync();
        return new {
            status.State,
            status.Reason,
            status.ServicesServerUrl,
            ShowLicenseServer = _showLicenseServer,
            status.HasLicenseKey,
            status.HasApiKey,
            status.ApiKeyStart,
            status.LicenseKey,
            status.SignInEnabled,
            ShareUsageData = !server.Settings.DoNotShareUsageCounts,
            // reporting in (DisableHeartbeat) is left out on purpose: it is a json-file setting only
            status.LastContactUtc,
            status.License,
            status.Pairing,
            // what Relatude Services knows this installation by, so it can be found there
            status.Installation,
            // where the AI test panel sends its calls, when a database here names an address of its own
            AiServiceUrl = ConfiguredAiServiceUrl(server),
            // and the Imaging, FileToText, Translation, Voice and IP lookup test panels, likewise
            ImagingServiceUrl = UIServiceTests.ConfiguredImagingUrl(server),
            FileToTextServiceUrl = UIServiceTests.ConfiguredFileToTextUrl(server),
            TranslationServiceUrl = UIServiceTests.ConfiguredTranslationUrl(server),
            VoiceServiceUrl = UIServiceTests.ConfiguredVoiceUrl(server),
            IPLookupServiceUrl = UIServiceTests.ConfiguredIPLookupUrl(server),
            // which of the fields the page offers are decided by configuration, and so cannot be
            // edited here: the same rule the settings page shows, on the same paths
            Locked = _paths.Where(isOverridden).ToArray(),
        };
    }

    bool isOverridden(string path) => server.DecidedOutsideTheSettingsFiles(SettingsOverlay.OverridePath(null, path)) != null;
}
