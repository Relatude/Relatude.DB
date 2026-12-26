using System.Text.Json;
using System.Text.Json.Serialization;

namespace Relatude.DB.Common;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FileType {
    Unknown,
    Document,
    Image,
    Video,
    Audio,
    Meta,
}

// The numbers are written into conversion cache keys and into the adjustment inside encoded asset
// URLs, so they are fixed: renumbering one gives every conversion of it a new key (all of them are
// converted again) and makes URLs already handed out decode to another format. Add new formats at
// the end with the next free number, wherever they read best in the list.
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FileFormat {
    // Image formats
    Jpeg = 0,
    Png = 1,
    Gif = 2,
    Bmp = 3,
    Svg = 4,
    Webp = 5,
    Avif = 6,
    Image = 7, // adaptive format for images, can be any of the above
    // Video formats
    Mp4 = 8,
    Avi = 9,
    Mov = 10,
    Wmv = 11,
    Mkv = 12,
    Flv = 13,
    // Audio formats
    Mp3 = 14,
    Wav = 15,
    Aac = 16,
    Flac = 17,
    // Document formats
    Pdf = 18,
    Doc = 19,
    Docx = 20,
    Xls = 21,
    Xlsx = 22,
    Ppt = 23,
    Pptx = 24,
    Txt = 25,
    // Meta formats
    FileMetaJson = 26,
    //AiMeta,    
    // Other formats can be added here
    Unknown = 27,
    // Added later, numbered on: Ogg is Opus or Vorbis sound in an Ogg file, M4a sound in an MPEG-4 file
    Ogg = 28,
    Webm = 29,
    M4a = 30,
    // OpenRaster: a zip of layers (PNG, or SVG in the extended format), stack.xml saying how they stack, and the
    // picture they make (mergedimage.png), which is what is converted and shown; the layers are the editor's
    Ora = 31,
    // Text made of a recording's speech (FileAdjustmentTranscript), and what else it may be asked as
    Vtt = 32, // WebVTT, the subtitles of a <track>
    Srt = 33, // SubRip subtitles
    Json = 34,
}
public static class FileFormatUtil {
    public static FileType GetFileType(string fileNameWithExtension) {
        var detailedFormat = GetDetailedFormat(fileNameWithExtension);
        return GetFileType(detailedFormat);
    }
    public static FileFormat GetDetailedFormat(string fileNameWithExtension) {
        var ext = Path.GetExtension(fileNameWithExtension).ToLower();
        return ext switch {
            ".jpg" or ".jpeg" => FileFormat.Jpeg,
            ".png" => FileFormat.Png,
            ".gif" => FileFormat.Gif,
            ".bmp" => FileFormat.Bmp,
            ".svg" => FileFormat.Svg,
            ".webp" => FileFormat.Webp,
            ".avif" => FileFormat.Avif,
            ".ora" => FileFormat.Ora,
            ".mp4" => FileFormat.Mp4,
            ".mkv" => FileFormat.Mkv,
            ".avi" => FileFormat.Avi,
            ".mov" => FileFormat.Mov,
            ".wmv" => FileFormat.Wmv,
            ".flv" => FileFormat.Flv,
            ".webm" => FileFormat.Webm,
            ".mp3" => FileFormat.Mp3,
            ".wav" => FileFormat.Wav,
            ".aac" => FileFormat.Aac,
            ".flac" => FileFormat.Flac,
            ".ogg" or ".oga" or ".opus" => FileFormat.Ogg,
            ".m4a" => FileFormat.M4a,
            ".pdf" => FileFormat.Pdf,
            ".doc" => FileFormat.Doc,
            ".docx" => FileFormat.Docx,
            ".xls" => FileFormat.Xls,
            ".xlsx" => FileFormat.Xlsx,
            ".ppt" => FileFormat.Ppt,
            ".pptx" => FileFormat.Pptx,
            ".txt" => FileFormat.Txt,
            ".vtt" => FileFormat.Vtt,
            ".srt" => FileFormat.Srt,
            ".json" => FileFormat.Json,
            ".filemeta" => FileFormat.FileMetaJson,
            _ => FileFormat.Unknown, // This should probably be a different value or throw an exception since it's not a detailed format
        };
    }
    public static FileType GetFileType(FileFormat format) {
        return format switch {
            FileFormat.Jpeg or FileFormat.Png or FileFormat.Gif or FileFormat.Bmp or FileFormat.Svg or FileFormat.Webp or FileFormat.Avif or FileFormat.Ora or FileFormat.Image => FileType.Image,
            FileFormat.Mp4 or FileFormat.Avi or FileFormat.Mov or FileFormat.Wmv or FileFormat.Flv or FileFormat.Mkv or FileFormat.Webm => FileType.Video,
            FileFormat.Mp3 or FileFormat.Wav or FileFormat.Aac or FileFormat.Flac or FileFormat.Ogg or FileFormat.M4a => FileType.Audio,
            FileFormat.Pdf or FileFormat.Doc or FileFormat.Docx or FileFormat.Xls or FileFormat.Xlsx or FileFormat.Ppt or FileFormat.Pptx or FileFormat.Txt
                or FileFormat.Vtt or FileFormat.Srt or FileFormat.Json => FileType.Document,
            FileFormat.FileMetaJson => FileType.Meta,
            FileFormat.Unknown => FileType.Unknown,
            _ => throw new Exception("Internal error. Unhandled FileFormat value: " + format.ToString()), // This should never happen if all FileFormat values are covered
        };
    }

    public static string GetContentType(FileFormat fileFormat) => fileFormat switch {
        FileFormat.Jpeg => "image/jpeg",
        FileFormat.Png => "image/png",
        FileFormat.Gif => "image/gif",
        FileFormat.Bmp => "image/bmp",
        FileFormat.Svg => "image/svg+xml",
        FileFormat.Webp => "image/webp",
        FileFormat.Avif => "image/avif",
        FileFormat.Ora => "image/openraster",
        FileFormat.Mp4 => "video/mp4",
        FileFormat.Mkv => "video/x-matroska",
        FileFormat.Avi => "video/x-msvideo",
        FileFormat.Mov => "video/quicktime",
        FileFormat.Wmv => "video/x-ms-wmv",
        FileFormat.Flv => "video/x-flv",
        FileFormat.Webm => "video/webm",
        FileFormat.Mp3 => "audio/mpeg",
        FileFormat.Wav => "audio/wav",
        FileFormat.Aac => "audio/aac",
        FileFormat.Flac => "audio/flac",
        FileFormat.Ogg => "audio/ogg",
        FileFormat.M4a => "audio/mp4",
        FileFormat.Pdf => "application/pdf",
        FileFormat.Doc => "application/msword",
        FileFormat.Docx => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        FileFormat.Xls => "application/vnd.ms-excel",
        FileFormat.Xlsx => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        FileFormat.Ppt => "application/vnd.ms-powerpoint",
        FileFormat.Pptx => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        FileFormat.Txt => "text/plain",
        FileFormat.Vtt => "text/vtt",
        FileFormat.Srt => "application/x-subrip",
        FileFormat.Json => "application/json",
        FileFormat.FileMetaJson => "application/json",
        _ => "application/octet-stream",
    };

    public static string? GetExtensionWithDot(FileFormat fmt) {
        return fmt switch {
            FileFormat.Jpeg => ".jpeg",
            FileFormat.Png => ".png",
            FileFormat.Gif => ".gif",
            FileFormat.Bmp => ".bmp",
            FileFormat.Svg => ".svg",
            FileFormat.Webp => ".webp",
            FileFormat.Avif => ".avif",
            FileFormat.Ora => ".ora",
            FileFormat.Mp4 => ".mp4",
            FileFormat.Mkv => ".mkv",
            FileFormat.Avi => ".avi",
            FileFormat.Mov => ".mov",
            FileFormat.Wmv => ".wmv",
            FileFormat.Flv => ".flv",
            FileFormat.Webm => ".webm",
            FileFormat.Mp3 => ".mp3",
            FileFormat.Wav => ".wav",
            FileFormat.Aac => ".aac",
            FileFormat.Flac => ".flac",
            FileFormat.Ogg => ".ogg",
            FileFormat.M4a => ".m4a",
            FileFormat.Pdf => ".pdf",
            FileFormat.Doc => ".doc",
            FileFormat.Docx => ".docx",
            FileFormat.Xls => ".xls",
            FileFormat.Xlsx => ".xlsx",
            FileFormat.Ppt => ".ppt",
            FileFormat.Pptx => ".pptx",
            FileFormat.Txt => ".txt",
            FileFormat.Vtt => ".vtt",
            FileFormat.Srt => ".srt",
            FileFormat.Json => ".json",
            FileFormat.FileMetaJson => ".filemeta",
            _ => null,
        };
    }
    public static bool AsAttachement(FileFormat requestedFormat) {
        if (requestedFormat is FileFormat.Vtt or FileFormat.Json) return false; // a player's subtitles, and data a page reads
        var basicType = GetFileType(requestedFormat);
        return basicType switch {
            FileType.Image => false,
            FileType.Video => false,
            FileType.Audio => false,
            FileType.Document => true,
            FileType.Meta => false,
            _ => true,
        };
    }
    public static bool? AsAttachement(string fileName) => AsAttachement(GetDetailedFormat(fileName));
}
public struct FormatPair : IEquatable<FormatPair> {
    public FormatPair(FileFormat from, FileFormat to, bool voiceOver = false) {
        From = from;
        To = to;
        VoiceOver = voiceOver;
    }
    public FormatPair(FileFormat fromAndTo) {
        From = fromAndTo;
        To = fromAndTo;
    }

    public FileFormat From { get; }
    public FileFormat To { get; }
    /// <summary>A voice-over (FileAdjustmentVoiceOver), which another converter makes than one that converts a sound to the same format.</summary>
    public bool VoiceOver { get; }

    // Strongly-typed equality (no boxing)
    public bool Equals(FormatPair other) {
        return From.Equals(other.From) && To.Equals(other.To) && VoiceOver == other.VoiceOver;
    }

    // Object override (required)
    public override bool Equals(object? obj) {
        return obj is FormatPair other && Equals(other);
    }

    // Hash code (important for dictionaries, sets, etc.)
    public override int GetHashCode() {
        return HashCode.Combine(From, To, VoiceOver);
    }

    // Operator overloads
    public static bool operator ==(FormatPair left, FormatPair right) {
        return left.Equals(right);
    }

    public static bool operator !=(FormatPair left, FormatPair right) {
        return !(left == right);
    }
}

public class BasicFileMeta {
    public int Width { get; set; }
    public int Height { get; set; }
    public TimeSpan Duration { get; set; }
    public string Author { get; set; } = string.Empty;
    public string FormatDetails { get; set; } = string.Empty;
    public string? AllMetaJson { get; set; } = null;
    static JsonSerializerOptions _options = new() {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };
    public byte[] ToBytes() {
        var json = JsonSerializer.Serialize(this, _options);
        return System.Text.Encoding.UTF8.GetBytes(json);
    }
    public static BasicFileMeta? FromBytes(byte[] bytes) {
        var json = System.Text.Encoding.UTF8.GetString(bytes);
        try {
            return JsonSerializer.Deserialize<BasicFileMeta>(json, _options);
        } catch (JsonException) {
            return null; // Or throw a custom exception if you prefer
        }
    }
}