using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Html;
using Relatude.DB.Common;
using Relatude.DB.FileConversion;
using Relatude.DB.FileToText;
using Relatude.DB.Native.Models;
using Relatude.DB.Nodes;
using Relatude.DB.NodeServer;
using Relatude.DB.Web.Models;

// In the namespace of FileValue, so the method shows wherever a file value is used, as GetDynamicImageHtml does.
namespace Relatude.DB.Common {
    /// <summary>How <see cref="VideoPlayerExtensions.GetVideoPlayerHtml"/> writes a video.</summary>
    public sealed record VideoPlayerOptions {
        /// <summary>The widest the player is, in CSS pixels; null fills the element it is in.</summary>
        public int? Width { get; init; }
        /// <summary>The picture shown before it plays, a URL; null takes the video's poster frame, which the server makes.</summary>
        public string? Poster { get; init; }
        /// <summary>Starts playing by itself, which a browser allows only without sound: muted too.</summary>
        public bool Autoplay { get; init; }
        public bool Loop { get; init; }
        public bool Muted { get; init; }
        /// <summary>Subtitles shown to begin with.</summary>
        public bool Captions { get; init; }
        /// <summary>The video's title, for screen readers and the player's label; null for none.</summary>
        public string? Title { get; init; }
        /// <summary>More attributes of the element (not src). An attribute whose value is null is left out.</summary>
        public IReadOnlyDictionary<string, string?>? Attributes { get; init; }
        /// <summary>Whether the video's URL is absolute.</summary>
        public bool Absolute { get; init; }
    }

    public static class VideoPlayerExtensions {
        /// <summary>
        /// HTML of a video in Relatude.DB.Web's player: <c>&lt;relatude-video src="…"&gt;</c> holding a plain
        /// <c>&lt;video controls&gt;</c> of the file, which the player's script (<see cref="Relatude.DB.Web.VideoPlayer"/>)
        /// makes a player of in the browser, with subtitles and qualities to choose. Without the script the video plays as
        /// it is. Nothing is converted as the HTML is made: the data the player asks for queues what it needs.
        /// </summary>
        /// <param name="file">A video. Anything else, or an empty value, gives no HTML.</param>
        /// <param name="db">The store the video is read with, which makes its URL: the request's.</param>
        /// <param name="options">The player's size, poster, start and title.</param>
        public static HtmlString GetVideoPlayerHtml(this FileValue? file, NodeStore db, VideoPlayerOptions? options = null) {
            ArgumentNullException.ThrowIfNull(db);
            if (file == null || file.IsEmpty || file.PropertyPath == null || file.FileType != FileType.Video) return HtmlString.Empty;
            return new HtmlString(Relatude.DB.Web.VideoPlayer.Html(db.GetUrl(file, (options ?? new()).Absolute), options ?? new()));
        }
    }
}

namespace Relatude.DB.Web {
    /// <summary>
    /// The video player: where its script and data are served and which qualities it offers. One instance in the
    /// service collection (<c>ConfigureVideoPlayer</c> on the builder AddRelatudeWeb() returns).
    /// </summary>
    public sealed class VideoPlayerSettings {
        /// <summary>Where the script and the player's data are served: {Path}/video.js, {Path}/video, {Path}/video/subtitles, {Path}/video/voice.</summary>
        public string Path { get; set; } = "/relatude.web";
        /// <summary>The heights, the shorter side in pixels, of the versions a video is offered in besides the file itself: those below the video's.</summary>
        public int[] Qualities { get; set; } = [360, 720, 1080];
        /// <summary>
        /// How many frames across the video the player has for scrubbing: shown by the scrubber as it is pointed at, and in
        /// the video's place while it is dragged. 2 to 200; 0 for none.
        /// </summary>
        public int ScrubFrames { get; set; } = 120;
        /// <summary>
        /// Whether a video can be heard in the languages its subtitles are offered in: the translated subtitles read aloud
        /// over its own sound, where the database has a voice service. Each language is made, and paid for, once, when the
        /// first visitor chooses it.
        /// </summary>
        public bool Voices { get; set; } = true;
        /// <summary>Whether the script is added to every HTML page holding a player. Off for a site that adds it itself (<see cref="VideoPlayer.ScriptTag"/>).</summary>
        public bool AddScript { get; set; } = true;
    }

    /// <summary>
    /// The video player of a site on Relatude.DB.Web. A page holds <c>&lt;relatude-video src="file URL"&gt;</c> with a plain
    /// <c>&lt;video&gt;</c> inside (<see cref="VideoPlayerExtensions.GetVideoPlayerHtml"/>, or HTML an editor stored), and the
    /// script, added to the page as it is written (<see cref="VideoScriptStream"/>), makes a player of it: subtitles on or
    /// off in the language spoken or a translation, its sound in another language, and a quality. Its data comes from <c>{Path}/video?src=</c>, read as the
    /// visitor, so a video the visitor may not read is not found.
    /// </summary>
    public static class VideoPlayer {
        public const string ElementName = "relatude-video";
        internal static readonly byte[] Marker = "<relatude-video"u8.ToArray();

        static readonly Lazy<byte[]> script = new(() => {
            using var stream = typeof(VideoPlayer).Assembly.GetManifestResourceStream("video/video.js") ?? throw new InvalidOperationException("The video player's script is not embedded.");
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        });
        /// <summary>The script's bytes.</summary>
        public static byte[] Script => script.Value;
        static readonly Lazy<string> hash = new(() => Convert.ToHexString(SHA256.HashData(Script))[..16].ToLowerInvariant());
        /// <summary>The script's version, in its address, which is cached for good.</summary>
        public static string ScriptHash => hash.Value;

        static string basePath(string? path) => "/" + (path ?? new VideoPlayerSettings().Path).Trim('/');
        /// <summary>The script's address.</summary>
        public static string ScriptUrl(string? path = null) => basePath(path) + "/video.js?v=" + ScriptHash;
        /// <summary>The tag a page that adds the script itself puts in (with <see cref="VideoPlayerSettings.AddScript"/> off).</summary>
        public static HtmlString ScriptTag(string? path = null) => new("<script src=\"" + ScriptUrl(path) + "\" async></script>");

        internal static string Html(string url, VideoPlayerOptions options) {
            static string a(string value) => WebUtility.HtmlEncode(value);
            var sb = new StringBuilder("<" + ElementName + " src=\"" + a(url) + "\"");
            if (!string.IsNullOrEmpty(options.Poster)) sb.Append(" poster=\"").Append(a(options.Poster)).Append('"');
            if (options.Width is > 0 and var w) sb.Append(" width=\"").Append(w.ToString(CultureInfo.InvariantCulture)).Append('"');
            if (options.Autoplay) sb.Append(" autoplay");
            if (options.Loop) sb.Append(" loop");
            if (options.Muted) sb.Append(" muted");
            if (options.Captions) sb.Append(" captions");
            if (!string.IsNullOrEmpty(options.Title)) sb.Append(" title=\"").Append(a(options.Title)).Append('"');
            if (options.Attributes != null) {
                foreach (var (name, value) in options.Attributes) {
                    if (value == null || string.Equals(name, "src", StringComparison.OrdinalIgnoreCase)) continue;
                    sb.Append(' ').Append(a(name)).Append("=\"").Append(a(value)).Append('"');
                }
            }
            sb.Append("><video src=\"").Append(a(url)).Append("\" controls preload=\"none\"");
            if (!string.IsNullOrEmpty(options.Poster)) sb.Append(" poster=\"").Append(a(options.Poster)).Append('"');
            if (options.Autoplay) sb.Append(" autoplay muted playsinline");
            else if (options.Muted) sb.Append(" muted");
            if (options.Loop) sb.Append(" loop");
            sb.Append("></video></").Append(ElementName).Append('>');
            return sb.ToString();
        }

        /// <summary>The routes of the player, which MapRelatudeWeb() maps.</summary>
        internal static void Map(IEndpointRouteBuilder endpoints) {
            var settings = endpoints.ServiceProvider.GetService<VideoPlayerSettings>() ?? new VideoPlayerSettings();
            var root = basePath(settings.Path);
            endpoints.MapGet(root + "/video.js", (Delegate)serveScript).WithDisplayName("Relatude video player script");
            endpoints.MapGet(root + "/video", (Delegate)dataAsync).WithDisplayName("Relatude video player data");
            endpoints.MapPost(root + "/video/subtitles", (Delegate)subtitlesAsync).WithDisplayName("Relatude video player subtitles");
            endpoints.MapPost(root + "/video/voice", (Delegate)voiceAsync).WithDisplayName("Relatude video player voice");
        }

        static IResult serveScript(HttpContext http) {
            var versioned = http.Request.Query["v"] == ScriptHash;
            http.Response.Headers.CacheControl = versioned ? "public, max-age=31536000, immutable" : "no-cache";
            http.Response.Headers.ETag = "\"" + ScriptHash + "\"";
            return Results.Bytes(Script, "text/javascript; charset=utf-8");
        }

        static async Task<IResult> dataAsync(HttpContext http) {
            http.Response.Headers.CacheControl = "no-store";
            if (await videoOf(http) is not { } video) return Results.NotFound();
            return Results.Json(await DataOf(video, http.RequestServices.GetService<VideoPlayerSettings>() ?? new()));
        }

        static async Task<IResult> subtitlesAsync(HttpContext http) {
            http.Response.Headers.CacheControl = "no-store";
            if (await videoOf(http) is not { } video) return Results.NotFound();
            var language = FileAdjustmentTranscript.TranslationCodeOf(http.Request.Query["language"]);
            var listed = language != null && languagesOf(video, await spokenOfAsync(video)).Any(l => l.Code == language);
            if (!listed) return Results.BadRequest(new { state = "failed", message = "Subtitles are not offered in that language." });
            return Results.Json(Subtitles(video, language!));
        }

        static async Task<IResult> voiceAsync(HttpContext http) {
            http.Response.Headers.CacheControl = "no-store";
            if (await videoOf(http) is not { } video) return Results.NotFound();
            var settings = http.RequestServices.GetService<VideoPlayerSettings>() ?? new();
            var language = FileAdjustmentTranscript.TranslationCodeOf(http.Request.Query["language"]);
            var listed = language != null && languagesOf(video, await spokenOfAsync(video)).Any(l => l.Code == language)
                && (await voicesOfAsync(video, settings)).Contains(language);
            if (!listed) return Results.BadRequest(new { state = "failed", message = "The video is not offered in that language." });
            return Results.Json(Voice(video, language!));
        }

        /// <summary>A video the request's <c>src</c> names, read as the visitor would.</summary>
        internal sealed record Video(NodeStore Db, FileValue File, PropertyPath Path, RelatudeRequest Request);

        static Task<Video?> videoOf(HttpContext http) {
            var current = http.RequestServices.GetService<RelatudeRequest>();
            if (current == null || !current.IsOpen || http.Request.Query["src"].ToString() is not { Length: > 0 } src) return Task.FromResult<Video?>(null);
            return Task.FromResult(Find(current, src));
        }

        /// <summary>
        /// The video at the URL, read as the visitor: a stored video file named with no adjustment, which the visitor reads;
        /// else, as for a file request, as the user who may read the request's files besides (an editor's preview). Null otherwise.
        /// </summary>
        internal static Video? Find(RelatudeRequest current, string src) {
            var request = current.Http.Request;
            var absolute = Uri.TryCreate(src, UriKind.Absolute, out var given) && given.Scheme is "http" or "https"
                ? src : request.Scheme + "://" + request.Host.Value + (src.StartsWith('/') ? "" : "/") + src;
            var admin = current.Http.RequestServices.GetRequiredService<IRelatudeDB>().AdminDB;
            if (!admin.TryParseUrl(absolute, out var keys, Relatude.DB.Datamodels.QueryContext.MasterAdmin) || keys.Target != UrlTarget.Property || keys.PropertyPath is not { } path) return null;
            foreach (var db in readers(current, path)) {
                FileValue file;
                try {
                    file = db.Datastore.GetValue<FileValue>(path, db.QueryContext);
                } catch {
                    continue;
                }
                if (!file.IsEmpty && file.FileType == FileType.Video) return new Video(db, file, path, current);
            }
            return null;
        }

        static IEnumerable<NodeStore> readers(RelatudeRequest current, PropertyPath path) {
            if (current.CanRead(path.NodePath.NodeKey)) yield return current.VisitorDB;
            if (current.Http.RequestServices.GetService<IRequestFileReader>()?.UserOf(current.Http) is not { } userId) yield break;
            NodeStore? editor = null;
            try {
                var admin = current.Http.RequestServices.GetRequiredService<IRelatudeDB>().AdminDB;
                editor = admin.Context.User(userId).CultureFallbacks(true).Unpublished(true).EditView(true).Create();
                if (!(path.NodePath.NodeKey.Guid != Guid.Empty ? editor.Datastore.TryGet(path.NodePath.NodeKey.Guid, out _) : editor.Datastore.TryGet(path.NodePath.NodeKey.Int, out _))) editor = null;
            } catch {
                editor = null; // a user the store does not have
            }
            if (editor != null) yield return editor;
        }

        /// <summary>The player's data of a video, as {Path}/video answers it.</summary>
        internal static async Task<object> DataOf(Video video, VideoPlayerSettings settings) {
            var (db, file, path, _) = video;
            var store = db.Datastore;
            var ctx = db.QueryContext;
            var meta = file.GetMeta();
            var (width, height) = await shownSizeOf(store, file);
            var poster = new FileAdjustmentImage { Width = Math.Clamp(width > 0 ? width : 1280, 2, 1280) };
            // queued here and offered once made: until then its URL answers a waiting picture, which is no poster
            var posterUrl = store.CanConvert(path, poster, ctx) && store.TryGetConversionInfo(path, poster, true, out var frame, ctx) && frame.Status == FileConversionStatus.Ready
                ? db.GetUrl(file, poster) : null;
            var qualities = new List<object>();
            var shorter = Math.Min(width, height);
            foreach (var h in settings.Qualities.Where(h => h > 0 && h < shorter).Distinct().OrderBy(h => h)) {
                var scale = (double)h / shorter;
                var adjustment = new FileAdjustmentVideo { RequestedFormat = FileFormat.Mp4, Width = Math.Max(2, (int)Math.Round(width * scale / 2) * 2) };
                if (!store.CanConvert(path, adjustment, ctx)) continue;
                var ready = store.TryGetConversionInfo(path, adjustment, true, out var state, ctx) && state.Status == FileConversionStatus.Ready;
                qualities.Add(new { height = h, label = h.ToString(CultureInfo.InvariantCulture) + "p", url = db.GetUrl(file, adjustment), ready });
            }
            // the scrubber's frames: two series of the video's frames, each one animated WebP, queued here and offered once
            // made, as until then its URL answers a waiting picture. The keyframes come within a second, the whole after
            object? frames = null;
            if (settings.ScrubFrames > 0) {
                string? made(FileAdjustmentImage series) =>
                    store.CanConvert(path, series, ctx) && store.TryGetConversionInfo(path, series, true, out var state, ctx) && state.Status == FileConversionStatus.Ready
                        ? db.GetUrl(file, series) : null;
                var quick = made(ScrubSeries(settings.ScrubFrames, true));
                frames = new { quick, all = made(ScrubSeries(settings.ScrubFrames, false)) };
            }
            var spoken = await spokenOfAsync(video);
            object? subtitles = null;
            if (spoken != null) {
                var vtt = new FileAdjustmentTranscript { RequestedFormat = FileFormat.Vtt };
                // written from the transcript made, at no cost: asked for and waited for a moment, so the URL serves it
                for (var waited = 0; waited < 3000 && !(store.TryGetConversionInfo(path, vtt, true, out var made, ctx) && made.Status != FileConversionStatus.InProgress); waited += 50) await Task.Delay(50);
                subtitles = new { language = spoken.Code, label = spoken.Label, url = db.GetUrl(file, vtt) };
            }
            var voices = spoken == null ? [] : await voicesOfAsync(video, settings);
            var languages = spoken == null ? [] : languagesOf(video, spoken).Select(l => new {
                code = l.Code,
                label = l.Label,
                url = isReady(video, new FileAdjustmentTranscript { RequestedFormat = FileFormat.Vtt, TranslateTo = l.Code }) ? db.GetUrl(file, new FileAdjustmentTranscript { RequestedFormat = FileFormat.Vtt, TranslateTo = l.Code }) : null,
                voice = voices.Contains(l.Code) ? new { url = isReady(video, new FileAdjustmentVoiceOver { SpeakIn = l.Code }) ? db.GetUrl(file, new FileAdjustmentVoiceOver { SpeakIn = l.Code }) : null } : null,
            }).ToArray();
            return new {
                name = file.Name,
                title = string.IsNullOrWhiteSpace(meta.Title) ? null : meta.Title,
                duration = meta is MediaFileMeta { Duration: { } length } ? length.TotalSeconds : (double?)null,
                width,
                height,
                poster = posterUrl,
                original = new { url = db.GetUrl(file), type = file.ContentType },
                qualities,
                frames,
                subtitles,
                languages,
            };
        }

        /// <summary>
        /// The frames a scrubber shows, as one converted file: an animated WebP in which a frame is shown until the next
        /// one's time (<see cref="FileAdjustmentImage.Frames"/>), 384 on its longer side. The quick one is the keyframes
        /// before ten times across the video, made in about a second whatever the video. With 120 frames they are the
        /// series Relatude.CMS's video editor asks for, so a video's are made once for both.
        /// </summary>
        public static FileAdjustmentImage ScrubSeries(int frames, bool quick) => quick
            ? new() { RequestedFormat = FileFormat.Webp, Frames = 10, KeyframesOnly = true, Width = 384, Height = 384, Quality = 70 }
            : new() { RequestedFormat = FileFormat.Webp, Frames = Math.Clamp(frames, 2, 200), Width = 384, Height = 384, Quality = 70 };

        /// <summary>A translation of the video's subtitles: made, being made (started now when not asked for before), or failed.</summary>
        internal static object Subtitles(Video video, string language) {
            var (db, file, path, _) = video;
            var vtt = new FileAdjustmentTranscript { RequestedFormat = FileFormat.Vtt, TranslateTo = language };
            if (db.Datastore.TryGetConversionInfo(path, vtt, false, out var state, db.QueryContext)) {
                if (state.Status == FileConversionStatus.Ready) return new { state = "ready", url = db.GetUrl(file, vtt) };
                if (state.Status == FileConversionStatus.Error) return new { state = "failed", message = state.Message ?? "The subtitles could not be translated." };
                return new { state = "working" };
            }
            db.Datastore.TryGetConversionInfo(path, vtt, true, out _, db.QueryContext); // the one place a visitor's choice spends translation credits
            return new { state = "working" };
        }

        /// <summary>The video's sound in another language: made, being made (started now when not asked for before), or failed.</summary>
        internal static object Voice(Video video, string language) {
            var (db, file, path, _) = video;
            var voice = new FileAdjustmentVoiceOver { SpeakIn = language };
            if (!db.Datastore.TryGetConversionInfo(path, voice, true, out var state, db.QueryContext)) return new { state = "working", percent = 0 }; // here too a visitor's choice spends credits
            return state.Status switch {
                FileConversionStatus.Ready => new { state = "ready", url = db.GetUrl(file, voice) },
                FileConversionStatus.Error => new { state = "failed", message = "The voice could not be made." },
                _ => new { state = "working", percent = state.ProgressPercentage },
            };
        }

        static async Task<IReadOnlyCollection<string>> voicesOfAsync(Video video, VideoPlayerSettings settings) =>
            settings.Voices && video.Db.Services.HasVoice && video.Db.Services.HasTranslation ? await VideoVoices.LanguagesAsync(video.Db.Services.Voice) : [];

        internal sealed record Language(string Code, string Label);

        static bool isReady(Video video, FileAdjustmentBase adjustment) =>
            video.Db.Datastore.TryGetConversionInfo(video.Path, adjustment, false, out var state, video.Db.QueryContext) && state.Status == FileConversionStatus.Ready;

        /// <summary>The language of the transcript as spoken, when one is made; null otherwise.</summary>
        static async Task<Language?> spokenOfAsync(Video video) {
            var json = new FileAdjustmentTranscript();
            if (!isReady(video, json)) return null;
            try {
                // the URL's way, which never starts one
                var made = await video.Db.Datastore.GetFileStreamAndStateForUrl(video.Path, json, 0, video.Db.QueryContext);
                await using var stream = made.Stream;
                if (!made.IsReady) return null;
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy);
                var code = codeOf(TranscriptData.FromBytes(copy.ToArray()).Language) ?? "und";
                return new Language(code, labelOf(code));
            } catch {
                return null;
            }
        }

        /// <summary>
        /// The languages subtitles are offered in besides the one spoken: the cultures of the request's site (a site naming
        /// none: the database's) and its <see cref="ISite.SubtitleLanguages"/>, each once, as language codes. None without a
        /// translation provider.
        /// </summary>
        static IReadOnlyList<Language> languagesOf(Video video, Language? spoken) {
            if (spoken == null || !video.Db.Services.HasTranslation) return [];
            var admin = video.Request.Http.RequestServices.GetRequiredService<IRelatudeDB>().AdminDB.Context.CultureFallbacks().Create();
            var dm = admin.Datastore.Datamodel;
            var codes = new List<string>();
            ISite? site = null;
            if (dm.NodeTypesByFullName.ContainsKey(typeof(ISite).FullName!)) {
                var siteId = SiteRoots.Of(admin).RootOf(video.Request.Http.Request.Host.Value?.ToLowerInvariant());
                if (siteId != Guid.Empty && admin.TryGet<ISite>(siteId, out var found)) site = found;
            }
            var cultures = site?.Cultures.Get().Select(c => c.CultureCode).ToList() ?? [];
            if (cultures.Count == 0 && dm.NodeTypesByFullName.ContainsKey(typeof(ISystemCulture).FullName!)) cultures = admin.Query<ISystemCulture>().Execute().Select(c => c.CultureCode).ToList();
            codes.AddRange(cultures);
            if (site?.SubtitleLanguages is { } more) codes.AddRange(more);
            return codes.Select(codeOf).OfType<string>().Distinct().Where(c => c != spoken.Code).Select(c => new Language(c, labelOf(c))).ToList();
        }

        /// <summary>A language code as subtitles are named by: "nb-NO" is "nb"; null for none, or a language .NET does not know.</summary>
        static string? codeOf(string? code) {
            if (string.IsNullOrWhiteSpace(code)) return null;
            try {
                var culture = CultureInfo.GetCultureInfo(code.Trim(), predefinedOnly: true);
                return FileAdjustmentTranscript.TranslationCodeOf(culture.TwoLetterISOLanguageName is { Length: > 0 } two && two != "iv" ? two : null);
            } catch (CultureNotFoundException) {
                return null;
            }
        }

        /// <summary>The language's name in itself, "Deutsch" for "de"; the code when it has none.</summary>
        static string labelOf(string code) {
            try {
                var culture = CultureInfo.GetCultureInfo(code);
                var name = culture.NativeName;
                return string.IsNullOrEmpty(name) || culture.ThreeLetterISOLanguageName == "ivl" ? code : char.ToUpper(name[0], culture) + name[1..];
            } catch (CultureNotFoundException) {
                return code;
            }
        }

        static readonly ConcurrentDictionary<string, Task<(int, int)>> shownSizes = new();

        /// <summary>
        /// The video's size as it is shown: from ffprobe where FFmpeg is here already and the file is on this server's disk,
        /// as a phone's video is stored turned, else as the store measured it.
        /// </summary>
        static async Task<(int Width, int Height)> shownSizeOf(Relatude.DB.DataStores.IDataStore store, FileValue file) {
            var stored = (file.Width, file.Height);
            if (!Relatude.DB.FileConversion.FFMpeg.FFmpeg.IsReady || !store.TryGetLocalFilePath(file, out var local)) return stored;
            if (shownSizes.Count > 500) shownSizes.Clear();
            var key = file.Hash + ":" + file.Size.ToString(CultureInfo.InvariantCulture);
            var probing = shownSizes.GetOrAdd(key, _ => Task.Run(async () => {
                var probe = await Relatude.DB.FileConversion.FFMpeg.FFmpeg.ProbeAsync(local);
                return probe.DisplayWidth > 0 && probe.DisplayHeight > 0 ? (probe.DisplayWidth, probe.DisplayHeight) : stored;
            }));
            try {
                return await probing.WaitAsync(TimeSpan.FromSeconds(2));
            } catch (TimeoutException) {
                return stored; // asked again next time, when it may be known
            } catch {
                shownSizes.TryRemove(new(key, probing));
                return stored;
            }
        }
    }
}
