using System.Runtime.CompilerServices;
using Relatude.DB.NodeServer;
using Relatude.DB.Voice;

namespace Relatude.DB.Web;

/// <summary>
/// The languages a voice service reads transcripts aloud in, by the first part of their codes: none where the license has
/// no credits for it. Kept and asked about again behind the visitors, who wait a moment for it at most.
/// </summary>
static class VideoVoices {
    /// <summary>The credit account of the license that the Relatude Voice service charges.</summary>
    const string _account = "voice";
    static readonly TimeSpan _keptFor = TimeSpan.FromMinutes(30), _failedFor = TimeSpan.FromMinutes(2), _waited = TimeSpan.FromSeconds(1.5);

    sealed class Known {
        public IReadOnlyCollection<string> Languages = [];
        public DateTime AskAgainUtc;
        public Task? Asking;
    }
    static readonly ConditionalWeakTable<IVoiceProvider, Known> _known = new();

    public static async Task<IReadOnlyCollection<string>> LanguagesAsync(IVoiceProvider voice) {
        var known = _known.GetValue(voice, _ => new());
        Task? asking;
        bool first;
        lock (known) {
            first = known.AskAgainUtc == default;
            if (DateTime.UtcNow >= known.AskAgainUtc) known.Asking ??= Task.Run(() => askAsync(voice, known));
            asking = known.Asking;
        }
        if (first && asking != null) await Task.WhenAny(asking, Task.Delay(_waited));
        return known.Languages;
    }

    static async Task askAsync(IVoiceProvider voice, Known known) {
        var again = _failedFor;
        try {
            if (await licensedAsync(voice) is { } licensed) {
                var voices = licensed ? await voice.GetVoicesAsync() : null;
                known.Languages = voices is { MaxTrackSeconds: > 0 } ? voices.Voices.Select(v => v.Language.Split('-')[0].ToLowerInvariant()).ToHashSet() : [];
                again = _keptFor;
            }
        } catch {
            // what was known stays known
        }
        lock (known) (known.AskAgainUtc, known.Asking) = (DateTime.UtcNow + again, null);
    }

    /// <summary>Whether the service may be called; null when the license server does not answer. A provider of the site's own, or the service on this machine, needs no license.</summary>
    static async Task<bool?> licensedAsync(IVoiceProvider voice) {
        if (voice.Service is not RelatudeServicesVoiceProvider relatude) return true;
        if (Uri.TryCreate(relatude.ServiceUrl, UriKind.Absolute, out var at) && at.IsLoopback) return true;
        if (!RelatudeDBRuntime.IsInitialized) return false;
        var status = await RelatudeDBRuntime.Server.LicenseLogin.DescribeAsync();
        return status.State == "unreachable" ? null : status.License is { Active: true } license && license.Accounts.Any(a => string.Equals(a.Key.Trim(), _account, StringComparison.OrdinalIgnoreCase));
    }
}
