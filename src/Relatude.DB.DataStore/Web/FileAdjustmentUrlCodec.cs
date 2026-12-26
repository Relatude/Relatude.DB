using Relatude.DB.Common;
using Relatude.DB.FileConversion;
using System.Globalization;
using System.Text;

namespace Relatude.DB.Web;

/// <summary>
/// Readable, lossless URL representations of <see cref="FileAdjustmentBase"/> - the alternative to
/// carrying the adjustment inside the opaque asset token (see <see cref="AssetUrlFormat"/>).
/// Two framings share one key set: query parameters ("w=100&amp;h=200&amp;f=jpeg") and a compact
/// path segment ("w100h200fjpeg"). Keys not set on the adjustment are omitted, unknown keys fail
/// the parse, and every property of the image, video, audio, meta and transcript adjustments has a key, so encode
/// followed by parse reproduces an equivalent adjustment.
/// </summary>
public static class FileAdjustmentUrlCodec {

    // one key table for both framings. Value kinds decide the characters a short-string value may
    // use, which is what makes the separator-free framing parseable: numeric and flag values stop
    // at the first letter, name values (enum names, hex colors) are resolved by backtracking.
    enum Kind { Int, Double, Flag, Name }
    sealed record keyDef(string Key, Kind kind);
    static readonly keyDef[] _keys = [
        new("k", Kind.Name),      // adjustment type: i (image, default), v (video), a (audio), m (meta), t (transcript), o (voice-over)
        new("f", Kind.Name),      // RequestedFormat, enum name
        new("w", Kind.Int),       // Width
        new("h", Kind.Int),       // Height
        new("q", Kind.Int),       // Quality
        new("crop", Kind.Name),   // CropMode, enum name
        new("zm", Kind.Double),   // Zoom
        new("sx", Kind.Int),      // SourceX
        new("sy", Kind.Int),      // SourceY
        new("sw", Kind.Int),      // SourceWidth
        new("sh", Kind.Int),      // SourceHeight
        new("fx", Kind.Int),      // FocusX
        new("fy", Kind.Int),      // FocusY
        new("ox", Kind.Int),      // OffsetX
        new("oy", Kind.Int),      // OffsetY
        new("rot", Kind.Double),  // Rotation
        new("bri", Kind.Double),  // Brightness
        new("con", Kind.Double),  // Contrast
        new("sat", Kind.Double),  // Saturation
        new("hue", Kind.Double),  // HueShift
        new("sha", Kind.Double),  // Sharpness
        new("inv", Kind.Flag),    // InvertLuminance
        new("ald", Kind.Name),    // AutoLightDarkMode, enum name
        new("bg", Kind.Name),     // BackgroundColor, hex without '#'
        new("abg", Kind.Flag),    // AutoBackgroundColor
        new("tms", Kind.Double),  // TimeOffsetMs
        new("tpc", Kind.Double),  // TimeOffsetPercentage
        new("frm", Kind.Int),     // Frames: a series of frames of a video
        new("kfo", Kind.Flag),    // KeyframesOnly
        new("fdu", Kind.Int),     // FrameDuration
        new("br", Kind.Double),   // TargetBitRateInMbps (video)
        new("cnz", Kind.Flag),    // CropNotZoom (video)
        new("ch", Kind.Int),      // Channels (audio)
        new("sr", Kind.Int),      // SampleRate (audio)
        new("kb", Kind.Int),      // BitRateKbps (audio)
        new("ss", Kind.Int),      // StartMs (audio)
        new("du", Kind.Int),      // DurationMs (audio)
        new("spc", Kind.Flag),    // Speech (audio)
        new("lng", Kind.Name),    // Language (transcript), a code of lower case letters
        new("nts", Kind.Flag),    // Timestamps left out (transcript)
        new("tto", Kind.Name),    // TranslateTo (transcript), a code of two or three lower case letters
        new("tmp", Kind.Flag),    // Temporary
    ];
    static readonly keyDef[] _keysLongestFirst = [.. _keys.OrderByDescending(k => k.Key.Length)];

    // encoding ///////////////////////////////////////////////////////////////////////////////////

    /// <summary>The adjustment as query parameters without a leading "?", e.g. "w=100&amp;h=200&amp;f=jpeg". False for adjustment types the codec does not know.</summary>
    public static bool TryToQueryString(FileAdjustmentBase adjustment, out string query) {
        return tryEncode(adjustment, pair: (sb, key, value) => {
            if (sb.Length > 0) sb.Append('&');
            sb.Append(key).Append('=').Append(value);
        }, out query);
    }
    /// <summary>The adjustment as a compact path segment, e.g. "w100h200fjpeg". False for adjustment types the codec does not know.</summary>
    public static bool TryToShortString(FileAdjustmentBase adjustment, out string shortString) {
        return tryEncode(adjustment, pair: (sb, key, value) => sb.Append(key).Append(value), out shortString);
    }
    // keys whose value equals the fresh-instance default of the adjustment type are omitted,
    // and parsing starts from a fresh instance, so the round trip stays lossless
    static readonly FileFormat _defaultImageFormat = new FileAdjustmentImage().RequestedFormat;
    static readonly FileFormat _defaultVideoFormat = new FileAdjustmentVideo().RequestedFormat;
    static readonly FileFormat _defaultMetaFormat = new FileAdjustmentMeta().RequestedFormat;
    static readonly FileFormat _defaultAudioFormat = new FileAdjustmentAudio().RequestedFormat;
    static readonly FileFormat _defaultTranscriptFormat = new FileAdjustmentTranscript().RequestedFormat;

    static bool tryEncode(FileAdjustmentBase adjustment, Action<StringBuilder, string, string> pair, out string result) {
        result = string.Empty;
        var sb = new StringBuilder(48);
        switch (adjustment) {
            case FileAdjustmentImage img:
                if (img.RequestedFormat != _defaultImageFormat) pair(sb, "f", name(img.RequestedFormat));
                num(sb, "w", img.Width); num(sb, "h", img.Height); num(sb, "q", img.Quality);
                if (img.CropMode != null) pair(sb, "crop", name(img.CropMode.Value));
                dbl(sb, "zm", img.Zoom);
                num(sb, "sx", img.SourceX); num(sb, "sy", img.SourceY);
                num(sb, "sw", img.SourceWidth); num(sb, "sh", img.SourceHeight);
                num(sb, "fx", img.FocusX); num(sb, "fy", img.FocusY);
                num(sb, "ox", img.OffsetX); num(sb, "oy", img.OffsetY);
                dbl(sb, "rot", img.Rotation);
                dbl(sb, "bri", img.Brightness); dbl(sb, "con", img.Contrast);
                dbl(sb, "sat", img.Saturation); dbl(sb, "hue", img.HueShift); dbl(sb, "sha", img.Sharpness);
                flag(sb, "inv", img.InvertLuminance);
                if (img.AutoLightDarkMode != null) pair(sb, "ald", name(img.AutoLightDarkMode.Value));
                if (!string.IsNullOrEmpty(img.BackgroundColor)) pair(sb, "bg", img.BackgroundColor.TrimStart('#').ToLowerInvariant());
                flag(sb, "abg", img.AutoBackgroundColor);
                dbl(sb, "tms", img.TimeOffsetMs); dbl(sb, "tpc", img.TimeOffsetPercentage);
                num(sb, "frm", img.Frames); flag(sb, "kfo", img.KeyframesOnly); num(sb, "fdu", img.FrameDuration);
                if (img.Temporary) pair(sb, "tmp", "1");
                break;
            case FileAdjustmentVideo vid:
                pair(sb, "k", "v");
                if (vid.RequestedFormat != _defaultVideoFormat) pair(sb, "f", name(vid.RequestedFormat));
                num(sb, "w", vid.Width); num(sb, "h", vid.Height);
                if (vid.TargetBitRateInMbps != 0) pair(sb, "br", dblString(vid.TargetBitRateInMbps));
                if (vid.CropNotZoom) pair(sb, "cnz", "1");
                if (vid.Temporary) pair(sb, "tmp", "1");
                break;
            case FileAdjustmentAudio aud:
                pair(sb, "k", "a");
                if (aud.RequestedFormat != _defaultAudioFormat) pair(sb, "f", name(aud.RequestedFormat));
                num(sb, "ch", aud.Channels); num(sb, "sr", aud.SampleRate); num(sb, "kb", aud.BitRateKbps);
                num(sb, "ss", aud.StartMs); num(sb, "du", aud.DurationMs);
                if (aud.Speech) pair(sb, "spc", "1");
                if (aud.Temporary) pair(sb, "tmp", "1");
                break;
            case FileAdjustmentMeta meta:
                pair(sb, "k", "m");
                if (meta.RequestedFormat != _defaultMetaFormat) pair(sb, "f", name(meta.RequestedFormat));
                if (!meta.Temporary) pair(sb, "tmp", "0"); // meta defaults to temporary
                break;
            case FileAdjustmentTranscript transcript:
                pair(sb, "k", "t");
                // first, and held to three letters, so a short string tells where it ends ("ttodelngnb")
                if (FileAdjustmentTranscript.TranslationCodeOf(transcript.TranslateTo) is { } to) pair(sb, "tto", to);
                if (transcript.RequestedFormat != _defaultTranscriptFormat) pair(sb, "f", name(transcript.RequestedFormat));
                if (FileAdjustmentTranscript.LanguageCodeOf(transcript.Language) is { } language) pair(sb, "lng", language);
                if (!transcript.Timestamps) pair(sb, "nts", "1");
                if (transcript.Temporary) pair(sb, "tmp", "1");
                break;
            case FileAdjustmentVoiceOver over:
                pair(sb, "k", "o");
                if (FileAdjustmentTranscript.TranslationCodeOf(over.SpeakIn) is { } speakIn) pair(sb, "tto", speakIn);
                if (FileAdjustmentTranscript.LanguageCodeOf(over.Language) is { } spoken) pair(sb, "lng", spoken);
                if (over.Temporary) pair(sb, "tmp", "1");
                break;
            default:
                return false; // an adjustment type the codec does not know: keep it inside the token
        }
        result = sb.ToString();
        return true;

        void num(StringBuilder b, string key, int? value) { if (value != null) pair(b, key, value.Value.ToString(CultureInfo.InvariantCulture)); }
        void dbl(StringBuilder b, string key, double? value) { if (value != null) pair(b, key, dblString(value.Value)); }
        void flag(StringBuilder b, string key, bool? value) { if (value != null) pair(b, key, value.Value ? "1" : "0"); }
    }
    static string name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
    static string dblString(double value) => value.ToString("0.############", CultureInfo.InvariantCulture); // never scientific notation, so values stay in the short-string charset

    // decoding ///////////////////////////////////////////////////////////////////////////////////

    /// <summary>The adjustment carried in the query string of the URL, or null when no adjustment keys are present or a value is invalid. Unknown query parameters are ignored.</summary>
    public static FileAdjustmentBase? TryParseQuery(string completeUrl) {
        Dictionary<string, string>? found = null;
        foreach (var def in _keys) {
            var value = UrlUtil.GetQueryParameter(completeUrl, def.Key);
            if (value == null) continue;
            found ??= [];
            found[def.Key] = value;
        }
        return found == null ? null : build(found);
    }
    /// <summary>The adjustment encoded in a short string produced by <see cref="TryToShortString"/>, or null when the string is not one.</summary>
    public static FileAdjustmentBase? TryParseShortString(string shortString) {
        if (string.IsNullOrEmpty(shortString)) return null;
        var found = new Dictionary<string, string>();
        return tryParseShort(shortString, 0, found) ? build(found) : null;
    }
    static bool tryParseShort(string s, int pos, Dictionary<string, string> found) {
        if (pos >= s.Length) return found.Count > 0;
        foreach (var def in _keysLongestFirst) {
            if (found.ContainsKey(def.Key)) continue; // a key appears at most once
            if (string.CompareOrdinal(s, pos, def.Key, 0, def.Key.Length) != 0) continue;
            var valueStart = pos + def.Key.Length;
            var max = valueStart;
            while (max < s.Length && isValueChar(s[max], def.kind)) max++;
            if (max == valueStart) continue; // no value, try a shorter key
            if (def.kind == Kind.Name) {
                // a name value may run into the next key ("fjpegw100"): backtrack from the longest
                // run, accepting only valid names so the right split is found
                for (var end = max; end > valueStart; end--) {
                    var value = s[valueStart..end];
                    if (!isValidNameValue(def.Key, value)) continue;
                    found[def.Key] = value;
                    if (tryParseShort(s, end, found)) return true;
                    found.Remove(def.Key);
                }
            } else {
                // numeric and flag values stop at the first letter, so the run is unambiguous
                found[def.Key] = s[valueStart..max];
                if (tryParseShort(s, max, found)) return true;
                found.Remove(def.Key);
            }
        }
        return false;
    }
    static bool isValidNameValue(string key, string value) => key switch {
        "f" => tryEnumName<FileFormat>(value, out _),
        "crop" => tryEnumName<ImageCropMode>(value, out _),
        "ald" => tryEnumName<AutoLightDarkSwitch>(value, out _),
        "k" => value is "i" or "v" or "a" or "m" or "t" or "o",
        "lng" => FileAdjustmentTranscript.LanguageCodeOf(value) == value,
        "tto" => FileAdjustmentTranscript.TranslationCodeOf(value) == value,
        "bg" => value.All(char.IsAsciiHexDigit),
        _ => true,
    };
    static bool tryEnumName<T>(string value, out T result) where T : struct, Enum {
        result = default;
        // names only: Enum.TryParse would also accept numeric strings like "100"
        if (value.Length == 0 || !char.IsAsciiLetter(value[0])) return false;
        return Enum.TryParse(value, true, out result);
    }
    static bool isValueChar(char c, Kind k) => k switch {
        Kind.Int => char.IsAsciiDigit(c) || c == '-',
        Kind.Double => char.IsAsciiDigit(c) || c == '-' || c == '.',
        Kind.Flag => c == '0' || c == '1',
        Kind.Name => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c),
        _ => false,
    };

    static FileAdjustmentBase? build(Dictionary<string, string> found) {
        found.TryGetValue("k", out var adjustmentKind);
        try {
            switch (adjustmentKind) {
                case null or "i": {
                        var img = new FileAdjustmentImage();
                        if (!apply(found, img)) return null;
                        return img;
                    }
                case "v": {
                        var vid = new FileAdjustmentVideo();
                        if (found.TryGetValue("f", out var f) && !fmt(f, vid)) return null;
                        if (found.TryGetValue("w", out var w)) vid.Width = int.Parse(w, CultureInfo.InvariantCulture);
                        if (found.TryGetValue("h", out var h)) vid.Height = int.Parse(h, CultureInfo.InvariantCulture);
                        if (found.TryGetValue("br", out var br)) vid.TargetBitRateInMbps = double.Parse(br, CultureInfo.InvariantCulture);
                        if (found.TryGetValue("cnz", out var cnz)) vid.CropNotZoom = cnz == "1";
                        if (found.TryGetValue("tmp", out var tmp)) vid.Temporary = tmp == "1";
                        return vid;
                    }
                case "a": {
                        var aud = new FileAdjustmentAudio();
                        foreach (var (key, value) in found) {
                            switch (key) {
                                case "k": break;
                                case "f": if (!fmt(value, aud)) return null; break;
                                case "ch": aud.Channels = int.Parse(value, CultureInfo.InvariantCulture); break;
                                case "sr": aud.SampleRate = int.Parse(value, CultureInfo.InvariantCulture); break;
                                case "kb": aud.BitRateKbps = int.Parse(value, CultureInfo.InvariantCulture); break;
                                case "ss": aud.StartMs = int.Parse(value, CultureInfo.InvariantCulture); break;
                                case "du": aud.DurationMs = int.Parse(value, CultureInfo.InvariantCulture); break;
                                case "spc": aud.Speech = value == "1"; break;
                                case "tmp": aud.Temporary = value == "1"; break;
                                default: return null; // a key the audio adjustment does not have
                            }
                        }
                        return aud;
                    }
                case "m": {
                        var meta = new FileAdjustmentMeta();
                        if (found.TryGetValue("f", out var f) && !fmt(f, meta)) return null;
                        if (found.TryGetValue("tmp", out var tmp)) meta.Temporary = tmp == "1";
                        return meta;
                    }
                case "t": {
                        var transcript = new FileAdjustmentTranscript();
                        foreach (var (key, value) in found) {
                            switch (key) {
                                case "k": break;
                                case "f": if (!fmt(value, transcript) || !FileAdjustmentTranscript.IsTranscriptFormat(transcript.RequestedFormat)) return null; break;
                                case "lng": if (FileAdjustmentTranscript.LanguageCodeOf(value) is not { } language) return null; transcript.Language = language; break;
                                case "nts": transcript.Timestamps = value != "1"; break;
                                case "tto": if (FileAdjustmentTranscript.TranslationCodeOf(value) is not { } to) return null; transcript.TranslateTo = to; break;
                                case "tmp": transcript.Temporary = value == "1"; break;
                                default: return null; // a key the transcript does not have
                            }
                        }
                        return transcript;
                    }
                case "o": {
                        var over = new FileAdjustmentVoiceOver();
                        foreach (var (key, value) in found) {
                            switch (key) {
                                case "k": break;
                                case "tto": over.SpeakIn = value; break;
                                case "lng": over.Language = value; break;
                                case "tmp": over.Temporary = value == "1"; break;
                                default: return null;
                            }
                        }
                        over.BasicSanitization();
                        return over.SpeakIn == null ? null : over;
                    }
                default: return null;
            }
        } catch {
            return null; // an unparsable value is a non-match, not an error
        }
    }
    static bool apply(Dictionary<string, string> found, FileAdjustmentImage img) {
        foreach (var (key, value) in found) {
            switch (key) {
                case "f": if (!fmt(value, img)) return false; break;
                case "w": img.Width = i(value); break;
                case "h": img.Height = i(value); break;
                case "q": img.Quality = i(value); break;
                case "crop": if (!tryEnumName<ImageCropMode>(value, out var crop)) return false; img.CropMode = crop; break;
                case "zm": img.Zoom = d(value); break;
                case "sx": img.SourceX = i(value); break;
                case "sy": img.SourceY = i(value); break;
                case "sw": img.SourceWidth = i(value); break;
                case "sh": img.SourceHeight = i(value); break;
                case "fx": img.FocusX = i(value); break;
                case "fy": img.FocusY = i(value); break;
                case "ox": img.OffsetX = i(value); break;
                case "oy": img.OffsetY = i(value); break;
                case "rot": img.Rotation = d(value); break;
                case "bri": img.Brightness = d(value); break;
                case "con": img.Contrast = d(value); break;
                case "sat": img.Saturation = d(value); break;
                case "hue": img.HueShift = d(value); break;
                case "sha": img.Sharpness = d(value); break;
                case "inv": img.InvertLuminance = value == "1"; break;
                case "ald": if (!tryEnumName<AutoLightDarkSwitch>(value, out var ald)) return false; img.AutoLightDarkMode = ald; break;
                case "bg": img.BackgroundColor = "#" + value; break;
                case "abg": img.AutoBackgroundColor = value == "1"; break;
                case "tms": img.TimeOffsetMs = d(value); break;
                case "tpc": img.TimeOffsetPercentage = d(value); break;
                case "frm": img.Frames = i(value); break;
                case "kfo": img.KeyframesOnly = value == "1"; break;
                case "fdu": img.FrameDuration = i(value); break;
                case "tmp": img.Temporary = value == "1"; break;
                case "k": break;
                default: return false;
            }
        }
        return true;

        static int i(string v) => int.Parse(v, CultureInfo.InvariantCulture);
        static double d(string v) => double.Parse(v, CultureInfo.InvariantCulture);
    }
    static bool fmt(string value, FileAdjustmentBase adjustment) {
        if (!tryEnumName<FileFormat>(value, out var format)) return false;
        adjustment.RequestedFormat = format;
        return true;
    }
}
