using System.Buffers.Binary;
using System.Text;
using Relatude.DB.Common;

namespace Relatude.DB.FileConversion;

public class FileIdWithAdjustment {
    public FileIdWithAdjustment(Guid fileId, FileAdjustmentBase adj, PropertyPath propertyPath, FileFormat? sharedSourceFormat = null) {
        FileId = fileId;
        Adjustment = adj;
        PropertyPath = propertyPath;
        SharedSourceFormat = sharedSourceFormat;
    }
    /// <summary>The conversion of a file value, keyed as <see cref="KeyOf"/> keys it.</summary>
    public static FileIdWithAdjustment Of(FileValue file, FileAdjustmentBase adj, PropertyPath propertyPath)
        => new(file.FileId, adj, propertyPath, sharedSourceFormatOf(file));
    public Guid FileId { get; }
    public FileAdjustmentBase Adjustment { get; }
    public PropertyPath PropertyPath { get; }
    /// <summary>Only for a file whose bytes other file values may share: the format its own name gives
    /// them, which is part of the key.</summary>
    public FileFormat? SharedSourceFormat { get; }
    Guid? _key = null;
    public Guid GetKey() => _key ??= keyOf(FileId, SharedSourceFormat, Adjustment);
    /// <summary>
    /// The key a conversion of the file is cached, run and reported under: the file id and the
    /// adjustment. Values sharing one copy of their bytes (<see cref="FileValue.IsKeptByHash"/>) share
    /// their conversions too, so the format the value's name gives the bytes is added - the same bytes
    /// named as another format convert differently or not at all, and a failure is cached under the
    /// key. Every other file keeps the key it always had, so no cached conversion is lost.
    /// </summary>
    public static Guid KeyOf(FileValue file, FileAdjustmentBase adj) => keyOf(file.FileId, sharedSourceFormatOf(file), adj);
    static FileFormat? sharedSourceFormatOf(FileValue file) => FileValue.IsKeptByHash(file) ? file.Format : null;
    static Guid keyOf(Guid fileId, FileFormat? sharedSourceFormat, FileAdjustmentBase adj) {
        var key = fileId.CombineHashGuid(adj.GetKey());
        return sharedSourceFormat is { } format ? key.CombineHashGuid(("source format " + format).GenerateHashGuid()) : key;
    }
}
public enum FileAdjustmentType { // the first byte of ToBytes: fixed numbers, like FileFormat
    Image = 0,
    Video = 1,
    Meta = 2,
    Audio = 3,
    Transcript = 4,
    VoiceOver = 5,
}
public abstract class FileAdjustmentBase {
    public FileFormat RequestedFormat { get; set; }
    /// <summary>A small result is kept in memory only, never written to the converted file cache. Part of
    /// the key, so a temporary request never decides whether a persistent one of the same picture is kept.</summary>
    public bool Temporary { get; set; } = false;
    public abstract FileAdjustmentType GetAdjustmentType();
    /// <summary>What a converter is found by, for a file of the format.</summary>
    public FormatPair FormatsFrom(FileFormat format) => new(format, RequestedFormat, this is FileAdjustmentVoiceOver);
    /// <summary>
    /// The key of the adjustment as it is now. Computed on every call rather than kept: the properties
    /// are settable, and a key kept from before a change would name another picture (an adjustment
    /// reused for a list of sizes would hand out the URL of the first size for all of them).
    /// </summary>
    public Guid GetKey() => GenerateStringKey().GenerateHashGuid();
    public virtual void BasicSanitization() {
        if (RequestedFormat == FileFormat.Unknown) RequestedFormat = FileFormat.Png;
    }
    /// <summary>
    /// A sanitized copy: values out of range clamped or dropped, and equivalent ways of asking for the
    /// same picture written one way. Conversions are keyed by this form whichever way the adjustment
    /// arrived (an encoded URL token, a readable URL, the admin UI, application code), so one picture
    /// is converted and cached once. This instance is never changed.
    /// </summary>
    public FileAdjustmentBase Normalized() {
        var copy = FromBytes(ToBytes()); // the round trip also turns NaN and other "not set" markers into null
        copy.BasicSanitization();
        return copy;
    }
    protected abstract string GenerateStringKey();
    public abstract byte[] ToBytes();
    public static FileAdjustmentBase FromBytes(byte[] bytes) {
        var adjustmentType = (FileAdjustmentType)bytes[0];
        return adjustmentType switch {
            FileAdjustmentType.Image => FileAdjustmentImage.FromBytes(bytes),
            FileAdjustmentType.Video => FileAdjustmentVideo.FromBytes(bytes),
            FileAdjustmentType.Meta => FileAdjustmentMeta.FromBytes(bytes),
            FileAdjustmentType.Audio => FileAdjustmentAudio.FromBytes(bytes),
            FileAdjustmentType.Transcript => FileAdjustmentTranscript.FromBytes(bytes),
            FileAdjustmentType.VoiceOver => FileAdjustmentVoiceOver.FromBytes(bytes),
            _ => throw new NotSupportedException($"Unsupported adjustment type: {adjustmentType}")
        };
    }
}
public class FileAdjustmentMeta : FileAdjustmentBase {
    public FileAdjustmentMeta() {
        RequestedFormat = FileFormat.FileMetaJson;
        Temporary = true;
    }
    public override FileAdjustmentType GetAdjustmentType() => FileAdjustmentType.Meta;
    public override byte[] ToBytes() {
        var buf = new byte[6];
        var s = buf.AsSpan();
        s[0] = (byte)FileAdjustmentType.Meta;
        BinaryPrimitives.WriteInt32LittleEndian(s[1..], (int)RequestedFormat);
        s[5] = Temporary ? (byte)1 : (byte)0;
        return buf;
    }
    public static new FileAdjustmentMeta FromBytes(byte[] bytes) {
        if (bytes.Length < 5) throw new ArgumentException("Invalid byte array length for FileAdjustmentMeta");
        var obj = new FileAdjustmentMeta { RequestedFormat = (FileFormat)BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan()[1..]) };
        if (bytes.Length >= 6) obj.Temporary = bytes[5] != 0;
        return obj;
    }
    // (this used to be Span<byte>.ToString(), which is the type name, so every meta key was the same)
    protected override string GenerateStringKey() => "Meta" + (int)RequestedFormat + (Temporary ? "Tmp" : string.Empty);
}
public class FileAdjustmentImage : FileAdjustmentBase {
    public FileAdjustmentImage() {
        RequestedFormat = FileFormat.Image; // adaptive: resolved against the original file and the store defaults, see ResolveAdaptiveFormat
    }
    public override FileAdjustmentType GetAdjustmentType() => FileAdjustmentType.Image;
    /// <summary>The least <see cref="Zoom"/>, in percent: the picture a hundredth of its canvas across.</summary>
    public const double MinZoom = 1;
    public int? Width { get; set; } // canvas width
    public int? Height { get; set; } // canvas height
    // The rectangle of the original to work from, in its own pixels; everything else applies to it.
    // A conversion that names its rectangle costs one resample whatever the magnification.
    public int? SourceX { get; set; }
    public int? SourceY { get; set; }
    public int? SourceWidth { get; set; }
    public int? SourceHeight { get; set; }
    public double? Zoom { get; set; } = null; // in percentage, 100 the whole picture; above it, the window about the focus point that fills the canvas; below it, the picture made smaller in the middle of its canvas, the background around it (IImageExt.InsetRect)
    public int? FocusX { get; set; } // in reference to the original image
    public int? FocusY { get; set; } // in reference to the original image
    public int? OffsetX { get; set; } // in reference to the original image
    public int? OffsetY { get; set; } // in reference to the original image
    public double? Rotation { get; set; } = null; // in degrees
    public double? Brightness { get; set; } // -100..100, where 0 means no change, -100 means completely black, and 100 means completely white.
    public double? Contrast { get; set; } // -100..100, where 0 means no change, -100 means completely black, and 100 means completely white.
    public double? Saturation { get; set; } // -100..100, where 0 means no change, -100 means completely desaturated, and 100 means fully saturated.
    public double? HueShift { get; set; } // -180..180, where 0 means no change, -180 means shift hue by -180 degrees, and 180 means shift hue by 180 degrees.
    public double? Sharpness { get; set; } // 0-100, where 0 means no change, -100 means completely blurred, and 100 means maximum sharpness.
    public bool? InvertLuminance { get; set; } = null; // Shifts the hue 180 degrees and inverts all colors. Light becomes dark and dark becomes light while hues are preserved, so artwork made for one background reads correctly on the opposite one.
    public AutoLightDarkSwitch? AutoLightDarkMode { get; set; } = null; // Analyzes the image and applies InvertLuminance only if it is likely to improve the result. Photographs are never inverted.
    public string? BackgroundColor { get; set; } = null; // Hex color code (e.g. "#RRGGBB" or "#RRGGBBAA"). Only used for certain crop modes when the output canvas is larger than the resized image.
    public bool? AutoBackgroundColor { get; set; } = null; // Automatically determine the background color based edge analysis of the image.
    public ImageCropMode? CropMode { get; set; }
    public int? Quality { get; set; } // 0-100, where 100 is the best quality. Only applicable for lossy formats like JPEG.

    public double? TimeOffsetMs { get; set; } // only relevant for video files. Specifies the timestamp in milliseconds from which to extract the thumbnail image.
    public double? TimeOffsetPercentage { get; set; } // only relevant for video files. Specifies the timestamp in percentage from which to extract the thumbnail image.
    /// <summary>
    /// Where a store takes a video's picture when the adjustment names no time and the video has no poster frame
    /// (<see cref="VideoFileMeta.PosterTime"/>): a tenth of the way in, past a fade from black at its start.
    /// </summary>
    public const double DefaultTimeOffsetPercentage = 10;

    /// <summary>
    /// Only for video files: so many frames across the video rather than one, written as an animation
    /// (<see cref="FileFormat.Webp"/> or <see cref="FileFormat.Gif"/>) in which each frame is shown until the next one's
    /// time (or <see cref="FrameDuration"/>), so a frame's time in the video is the sum of the durations before it, the first at 0; in a WebP every frame
    /// is the whole picture, so a reader can take any one alone. For timelines and scrubbing, and as a preview that plays
    /// the video's frames. <see cref="Width"/> and <see cref="Height"/> bound each
    /// frame, which keeps the video's shape and is never enlarged (384 on its longer side when neither is given), and
    /// <see cref="Quality"/> is the frames' (75 when not given). 2 to 200; null (or 1) is one frame, as ever. Fewer
    /// frames than asked when the video has fewer, or keyframes are far apart (<see cref="KeyframesOnly"/>).
    /// </summary>
    public int? Frames { get; set; }
    /// <summary>
    /// With <see cref="Frames"/>: each frame is the keyframe at or before its time, which decodes alone, so the series
    /// is made in about a second whatever the video, its times the keyframes' own. Without it the converter decodes a
    /// short video once and takes its frames at even times, and takes keyframes of a long one, where decoding it all
    /// would cost too much.
    /// </summary>
    public bool? KeyframesOnly { get; set; }
    public const int MaxFrames = 200;
    /// <summary>
    /// With <see cref="Frames"/>: every frame shown so many milliseconds, so the animation plays the whole video through
    /// in Frames × FrameDuration whatever its length, as a moving thumbnail does. 20 to 10,000; null is the video's own times.
    /// </summary>
    public int? FrameDuration { get; set; }
    public const int MinFrameDuration = 20, MaxFrameDuration = 10_000;

    /// <summary>
    /// True when nothing is requested beyond the adaptive format: no dimensions, no quality, no
    /// edits. The store then serves the original file untouched instead of converting.
    /// </summary>
    public bool IsPlainRequest() => RequestedFormat == FileFormat.Image && Width == null && Height == null && !hasAdjustmentsBesideDimensions();

    /// <summary>
    /// Resolves the adaptive <see cref="FileFormat.Image"/> against the original file and the store
    /// defaults, returning a resolved copy (this instance is never changed - its conversion cache
    /// key may already be handed out). A gif stays a gif, preserving animations, when it keeps its
    /// original dimensions and has no other adjustments, or when the default format cannot animate
    /// (anything but webp); everything else becomes the default format, with the default quality
    /// when none is given. Returns this instance unchanged when the requested format is already concrete.
    /// </summary>
    public FileAdjustmentImage ResolveAdaptiveFormat(FileFormat originalFormat, int originalWidth, int originalHeight, FileFormat defaultFormat, int defaultQuality) {
        if (RequestedFormat != FileFormat.Image) return this;
        var resolved = FromBytes(ToBytes());
        if (Frames != null) {
            resolved.RequestedFormat = FileFormat.Webp; // a series is an animation, which only webp and gif hold
        } else if (originalFormat == FileFormat.Gif && (defaultFormat != FileFormat.Webp || KeepsOriginalGif(originalFormat, originalWidth, originalHeight))) {
            resolved.RequestedFormat = FileFormat.Gif;
        } else {
            resolved.RequestedFormat = defaultFormat;
            resolved.Quality ??= defaultQuality;
        }
        return resolved;
    }
    /// <summary>An adaptive request for a gif at its own size with nothing else changed: the original file is the answer.</summary>
    public bool KeepsOriginalGif(FileFormat originalFormat, int originalWidth, int originalHeight) =>
        RequestedFormat == FileFormat.Image && originalFormat == FileFormat.Gif && !hasAdjustmentsBesideDimensions() && dimensionsSameOrAbsent(originalWidth, originalHeight);
    bool hasAdjustmentsBesideDimensions() =>
        Zoom != null || FocusX != null || FocusY != null || OffsetX != null || OffsetY != null
        || Rotation != null || Brightness != null || Contrast != null || Saturation != null
        || HueShift != null || Sharpness != null || InvertLuminance != null || AutoLightDarkMode != null
        || BackgroundColor != null || AutoBackgroundColor != null || CropMode != null || Quality != null
        || TimeOffsetMs != null || TimeOffsetPercentage != null || Frames != null || KeyframesOnly != null || FrameDuration != null
        || SourceX != null || SourceY != null || SourceWidth != null || SourceHeight != null;
    bool dimensionsSameOrAbsent(int originalWidth, int originalHeight) =>
        (Width == null || (originalWidth > 0 && Width == originalWidth))
        && (Height == null || (originalHeight > 0 && Height == originalHeight));

    protected override string GenerateStringKey() {
        Span<byte> buf = stackalloc byte[112];
        int p = 0;
        BitConverter.TryWriteBytes(buf[p..], (int)RequestedFormat); p += 4;
        BitConverter.TryWriteBytes(buf[p..], Width ?? int.MinValue); p += 4;
        BitConverter.TryWriteBytes(buf[p..], Height ?? int.MinValue); p += 4;
        BitConverter.TryWriteBytes(buf[p..], Zoom ?? double.NaN); p += 8;
        BitConverter.TryWriteBytes(buf[p..], FocusX ?? int.MinValue); p += 4;
        BitConverter.TryWriteBytes(buf[p..], FocusY ?? int.MinValue); p += 4;
        BitConverter.TryWriteBytes(buf[p..], OffsetX ?? int.MinValue); p += 4;
        BitConverter.TryWriteBytes(buf[p..], OffsetY ?? int.MinValue); p += 4;
        BitConverter.TryWriteBytes(buf[p..], Rotation ?? double.NaN); p += 8;
        BitConverter.TryWriteBytes(buf[p..], Brightness ?? double.NaN); p += 8;
        BitConverter.TryWriteBytes(buf[p..], Contrast ?? double.NaN); p += 8;
        BitConverter.TryWriteBytes(buf[p..], Saturation ?? double.NaN); p += 8;
        BitConverter.TryWriteBytes(buf[p..], HueShift ?? double.NaN); p += 8;
        BitConverter.TryWriteBytes(buf[p..], Sharpness ?? double.NaN); p += 8;
        BitConverter.TryWriteBytes(buf[p..], (int)(CropMode ?? (ImageCropMode)(-1))); p += 4;
        BitConverter.TryWriteBytes(buf[p..], Quality ?? int.MinValue); p += 4;
        BitConverter.TryWriteBytes(buf[p..], TimeOffsetMs ?? double.NaN); p += 8;
        BitConverter.TryWriteBytes(buf[p..], TimeOffsetPercentage ?? double.NaN); p += 8;
        BitConverter.TryWriteBytes(buf[p..], (int)(AutoLightDarkMode ?? (AutoLightDarkSwitch)(-1)));
        var key = Convert.ToHexString(buf);
        // appended only when asked for, so every key handed out before the rectangle existed still holds
        if (SourceWidth.HasValue || SourceHeight.HasValue) key += "S" + SourceX + "," + SourceY + "," + SourceWidth + "," + SourceHeight;
        if (AutoBackgroundColor.HasValue) key += AutoBackgroundColor.Value.ToString();
        if (InvertLuminance.HasValue) key += "Inv" + InvertLuminance.Value.ToString();
        if (Frames.HasValue) key += "Frames" + Frames.Value + (KeyframesOnly == true ? "Key" : string.Empty) + (FrameDuration is int ms ? "Dur" + ms : string.Empty);
        if (Temporary) key += "Tmp"; // before the free text color; a persistent key stays what it always was
        if (BackgroundColor != null) key += BackgroundColor;
        return key;
    }
    public override void BasicSanitization() {
        if (RequestedFormat == FileFormat.Unknown) RequestedFormat = FileFormat.Image; // for images, unknown means adaptive
        base.BasicSanitization();
        if (Width.HasValue) Width = Width <= 0 ? null : Math.Clamp(Width.Value, 1, 10_000);
        if (Height.HasValue) Height = Height <= 0 ? null : Math.Clamp(Height.Value, 1, 10_000);
        if (Zoom.HasValue) Zoom = Zoom == 100 || Zoom <= 0 || double.IsNaN(Zoom.Value) ? null : Math.Clamp(Zoom.Value, MinZoom, 1_000_000);
        if (SourceX.HasValue) SourceX = Math.Max(0, SourceX.Value);
        if (SourceY.HasValue) SourceY = Math.Max(0, SourceY.Value);
        if (SourceWidth.HasValue) SourceWidth = SourceWidth <= 0 ? null : SourceWidth;
        if (SourceHeight.HasValue) SourceHeight = SourceHeight <= 0 ? null : SourceHeight;
        if (FocusX.HasValue) FocusX = Math.Clamp(FocusX.Value, -10_000, 10_000);
        if (FocusY.HasValue) FocusY = Math.Clamp(FocusY.Value, -10_000, 10_000);
        if (OffsetX.HasValue) OffsetX = Math.Clamp(OffsetX.Value, -10_000, 10_000);
        if (OffsetY.HasValue) OffsetY = Math.Clamp(OffsetY.Value, -10_000, 10_000);
        if (Rotation.HasValue) Rotation = Math.Clamp(Rotation.Value, -360, 360);
        if (Quality.HasValue) Quality = Math.Clamp(Quality.Value, 0, 100);
        if (Brightness.HasValue) Brightness = Math.Clamp(Brightness.Value, -100, 100);
        if (Contrast.HasValue) Contrast = Math.Clamp(Contrast.Value, -100, 100);
        if (Saturation.HasValue) Saturation = Math.Clamp(Saturation.Value, -100, 100);
        if (HueShift.HasValue) HueShift = Math.Clamp(HueShift.Value, -180, 180);
        if (Sharpness.HasValue) Sharpness = Math.Clamp(Sharpness.Value, -100, 100);
        if (TimeOffsetMs.HasValue) TimeOffsetMs = TimeOffsetMs < 0 ? null : TimeOffsetMs.Value;
        if (TimeOffsetPercentage.HasValue) TimeOffsetPercentage = Math.Clamp(TimeOffsetPercentage.Value, 0, 100);
        // one frame is no series; KeyframesOnly false is the default and says nothing, so it has one key either way
        if (Frames.HasValue) Frames = Frames <= 1 ? null : Math.Min(Frames.Value, MaxFrames);
        if (Frames == null || KeyframesOnly == false) KeyframesOnly = null;
        if (FrameDuration.HasValue) FrameDuration = Frames == null || FrameDuration <= 0 ? null : Math.Clamp(FrameDuration.Value, MinFrameDuration, MaxFrameDuration);
        if (CropMode.HasValue && !Enum.IsDefined(CropMode.Value)) CropMode = null;
        if (AutoLightDarkMode.HasValue && !Enum.IsDefined(AutoLightDarkMode.Value)) AutoLightDarkMode = null;
        BackgroundColor = canonicalColor(BackgroundColor);
    }
    // a hex color written the way the readable URL formats write it ("#aabbcc"), so "AABBCC",
    // "#AABBCC" and "#aabbcc" are one picture; anything else is left to the color parser as it is
    static string? canonicalColor(string? color) {
        if (color == null) return null;
        var hex = color.Trim().TrimStart('#');
        if (hex.Length == 0) return null;
        return hex.All(char.IsAsciiHexDigit) ? "#" + hex.ToLowerInvariant() : color.Trim();
    }
    const int CURRENT_VERSION = 6;
    // as below: version 4 ends with the four source rectangle ints, version 5 adds Frames and KeyframesOnly, version 6
    // FrameDuration. Each is written only for an adjustment that asks for what it adds, so the bytes, and the URL tokens
    // made of them, of every other picture stay what they were.
    const int FIXED_SIZE_4 = 136;
    const int FIXED_SIZE_5 = 141;
    const int FIXED_SIZE_6 = 145;
    public override byte[] ToBytes() {
        var bgBytes = BackgroundColor != null ? System.Text.Encoding.UTF8.GetBytes(BackgroundColor) : [];
        var version = FrameDuration != null ? 6 : Frames != null || KeyframesOnly != null ? 5 : 4;
        var buf = new byte[(version >= 6 ? FIXED_SIZE_6 : version >= 5 ? FIXED_SIZE_5 : FIXED_SIZE_4) + 2 + bgBytes.Length];
        var s = buf.AsSpan();
        int p = 0;
        s[p++] = (byte)FileAdjustmentType.Image;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], version); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], (int)RequestedFormat); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], Width ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], Height ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], Zoom ?? double.NaN); p += 8;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], FocusX ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], FocusY ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], OffsetX ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], OffsetY ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], Rotation ?? double.NaN); p += 8;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], Brightness ?? double.NaN); p += 8;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], Contrast ?? double.NaN); p += 8;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], Saturation ?? double.NaN); p += 8;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], HueShift ?? double.NaN); p += 8;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], Sharpness ?? double.NaN); p += 8;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], (int)(CropMode ?? (ImageCropMode)(-1))); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], Quality ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], TimeOffsetMs ?? double.NaN); p += 8;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], TimeOffsetPercentage ?? double.NaN); p += 8;
        s[p++] = AutoBackgroundColor.HasValue ? (byte)(AutoBackgroundColor.Value ? 2 : 1) : (byte)0;
        s[p++] = Temporary ? (byte)1 : (byte)0;
        s[p++] = InvertLuminance.HasValue ? (byte)(InvertLuminance.Value ? 2 : 1) : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], (int)(AutoLightDarkMode ?? (AutoLightDarkSwitch)(-1))); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], SourceX ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], SourceY ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], SourceWidth ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], SourceHeight ?? int.MinValue); p += 4;
        if (version >= 5) {
            BinaryPrimitives.WriteInt32LittleEndian(s[p..], Frames ?? int.MinValue); p += 4;
            s[p++] = KeyframesOnly.HasValue ? (byte)(KeyframesOnly.Value ? 2 : 1) : (byte)0;
        }
        if (version >= 6) {
            BinaryPrimitives.WriteInt32LittleEndian(s[p..], FrameDuration ?? int.MinValue); p += 4;
        }
        BinaryPrimitives.WriteUInt16LittleEndian(s[p..], (ushort)bgBytes.Length); p += 2;
        bgBytes.CopyTo(s[p..]);
        return buf;
    }
    static public new FileAdjustmentImage FromBytes(byte[] bytes) {
        var s = bytes.AsSpan();
        int p = 1; // skip type byte
        var version = BinaryPrimitives.ReadInt32LittleEndian(s[p..]); p += 4;
        if (version < 1 || version > CURRENT_VERSION) throw new NotSupportedException($"Unsupported FileAdjustmentImage version: {version}");
        int ri; double rd;
        var obj = new FileAdjustmentImage {
            RequestedFormat = (FileFormat)BinaryPrimitives.ReadInt32LittleEndian(s[p..])
        }; p += 4;
        obj.Width = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        obj.Height = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        obj.Zoom = double.IsNaN(rd = BinaryPrimitives.ReadDoubleLittleEndian(s[p..])) ? null : rd; p += 8;
        obj.FocusX = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        obj.FocusY = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        obj.OffsetX = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        obj.OffsetY = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        obj.Rotation = double.IsNaN(rd = BinaryPrimitives.ReadDoubleLittleEndian(s[p..])) ? null : rd; p += 8;
        obj.Brightness = double.IsNaN(rd = BinaryPrimitives.ReadDoubleLittleEndian(s[p..])) ? null : rd; p += 8;
        obj.Contrast = double.IsNaN(rd = BinaryPrimitives.ReadDoubleLittleEndian(s[p..])) ? null : rd; p += 8;
        obj.Saturation = double.IsNaN(rd = BinaryPrimitives.ReadDoubleLittleEndian(s[p..])) ? null : rd; p += 8;
        obj.HueShift = double.IsNaN(rd = BinaryPrimitives.ReadDoubleLittleEndian(s[p..])) ? null : rd; p += 8;
        obj.Sharpness = double.IsNaN(rd = BinaryPrimitives.ReadDoubleLittleEndian(s[p..])) ? null : rd; p += 8;
        obj.CropMode = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == -1 ? null : (ImageCropMode)ri; p += 4;
        obj.Quality = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        obj.TimeOffsetMs = double.IsNaN(rd = BinaryPrimitives.ReadDoubleLittleEndian(s[p..])) ? null : rd; p += 8;
        obj.TimeOffsetPercentage = double.IsNaN(rd = BinaryPrimitives.ReadDoubleLittleEndian(s[p..])) ? null : rd; p += 8;
        var abc = s[p++]; obj.AutoBackgroundColor = abc == 0 ? null : abc == 2;
        if (version >= 2) obj.Temporary = s[p++] != 0;
        if (version >= 3) {
            var inv = s[p++]; obj.InvertLuminance = inv == 0 ? null : inv == 2;
            obj.AutoLightDarkMode = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == -1 ? null : (AutoLightDarkSwitch)ri; p += 4;
        }
        if (version >= 4) {
            obj.SourceX = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
            obj.SourceY = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
            obj.SourceWidth = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
            obj.SourceHeight = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        }
        if (version >= 5) {
            obj.Frames = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
            var kfo = s[p++]; obj.KeyframesOnly = kfo == 0 ? null : kfo == 2;
        }
        if (version >= 6) {
            obj.FrameDuration = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        }
        var bgLen = BinaryPrimitives.ReadUInt16LittleEndian(s[p..]); p += 2;
        obj.BackgroundColor = bgLen == 0 ? null : System.Text.Encoding.UTF8.GetString(s.Slice(p, bgLen));
        return obj;
    }
}
public class FileAdjustmentVideo : FileAdjustmentBase {
    public int? Width { get; set; } // canvas width
    public int? Height { get; set; } // canvas height
    public double TargetBitRateInMbps { get; set; } // in bits per second
    public bool CropNotZoom { get; set; } = false; // If true, the video will be cropped to fit the target aspect ratio instead of being zoomed.
    public override void BasicSanitization() {
        base.BasicSanitization();
        if (Width.HasValue) Width = Width <= 0 ? null : Math.Clamp(Width.Value, 1, 10_000);
        if (Height.HasValue) Height = Height <= 0 ? null : Math.Clamp(Height.Value, 1, 10_000);
        // 0 (or less) is "not set": the converter picks the bit rate. Clamping it to the minimum asked for 10 kbps.
        TargetBitRateInMbps = TargetBitRateInMbps > 0 ? Math.Clamp(TargetBitRateInMbps, 0.01, 100) : 0;
    }
    public override FileAdjustmentType GetAdjustmentType() => FileAdjustmentType.Video;
    const int CURRENT_VERSION = 2;
    protected override string GenerateStringKey() {
        Span<byte> buf = stackalloc byte[20];
        int p = 0;
        BitConverter.TryWriteBytes(buf[p..], (int)RequestedFormat); p += 4;
        BitConverter.TryWriteBytes(buf[p..], Width ?? int.MinValue); p += 4;
        BitConverter.TryWriteBytes(buf[p..], Height ?? int.MinValue); p += 4;
        BitConverter.TryWriteBytes(buf[p..], TargetBitRateInMbps); p += 8;
        var key = Convert.ToHexString(buf);
        if (CropNotZoom) key += "CropNotZoom";
        if (Temporary) key += "Tmp";
        return key;
    }

    public override byte[] ToBytes() {
        var buf = new byte[27]; // 1+4+4+4+4+8+1+1
        var s = buf.AsSpan();
        int p = 0;
        s[p++] = (byte)FileAdjustmentType.Video;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], CURRENT_VERSION); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], (int)RequestedFormat); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], Width ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], Height ?? int.MinValue); p += 4;
        BinaryPrimitives.WriteDoubleLittleEndian(s[p..], TargetBitRateInMbps); p += 8;
        s[p++] = CropNotZoom ? (byte)1 : (byte)0;
        s[p] = Temporary ? (byte)1 : (byte)0;
        return buf;
    }
    static public new FileAdjustmentVideo FromBytes(byte[] bytes) {
        var s = bytes.AsSpan();
        int p = 1; // skip type byte
        var version = BinaryPrimitives.ReadInt32LittleEndian(s[p..]); p += 4;
        if (version < 1 || version > CURRENT_VERSION) throw new NotSupportedException($"Unsupported FileAdjustmentVideo version: {version}");
        int ri;
        var obj = new FileAdjustmentVideo {
            RequestedFormat = (FileFormat)BinaryPrimitives.ReadInt32LittleEndian(s[p..])
        }; p += 4;
        obj.Width = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        obj.Height = (ri = BinaryPrimitives.ReadInt32LittleEndian(s[p..])) == int.MinValue ? null : ri; p += 4;
        obj.TargetBitRateInMbps = BinaryPrimitives.ReadDoubleLittleEndian(s[p..]); p += 8;
        obj.CropNotZoom = s[p++] != 0;
        if (version >= 2) obj.Temporary = s[p] != 0;
        return obj;
    }

}
/// <summary>
/// The sound of a video or a recording, in an audio format (<see cref="FileAdjustmentBase.RequestedFormat"/>:
/// Mp3, the default, Ogg, Aac, M4a, Flac or Wav). What is not set is left as the source has it, or to
/// the encoder. <see cref="StartMs"/> and <see cref="DurationMs"/> take a stretch of it rather than the
/// whole. <see cref="Speech"/> tunes the encoder for speech rather than music, where it can be tuned:
/// what a recording for speech to text is made with, as the FileToText provider makes it (mono, 16 kHz,
/// Ogg Opus at 24 kbps). The same adjustment of the same file gives the same bytes every time.
/// </summary>
public class FileAdjustmentAudio : FileAdjustmentBase {
    public FileAdjustmentAudio() {
        RequestedFormat = FileFormat.Mp3;
    }
    /// <summary>1 for mono, 2 for stereo; null keeps the source's.</summary>
    public int? Channels { get; set; }
    /// <summary>Samples per second, such as 16000; null keeps the source's. Opus takes 8, 12, 16, 24 and 48 kHz, and the nearest is used.</summary>
    public int? SampleRate { get; set; }
    /// <summary>The bit rate of a lossy format, in kbps; null leaves it to the encoder. Flac and Wav ignore it.</summary>
    public int? BitRateKbps { get; set; }
    /// <summary>Where the stretch taken starts, in milliseconds from the start; null is the start.</summary>
    public int? StartMs { get; set; }
    /// <summary>How long the stretch taken lasts, in milliseconds; null is to the end.</summary>
    public int? DurationMs { get; set; }
    /// <summary>Encodes for speech rather than music, where the encoder can be told: Opus (Ogg) can.</summary>
    public bool Speech { get; set; }
    public override void BasicSanitization() {
        if (FileFormatUtil.GetFileType(RequestedFormat) != FileType.Audio) RequestedFormat = FileFormat.Mp3;
        base.BasicSanitization();
        if (Channels.HasValue) Channels = Channels <= 0 ? null : Math.Clamp(Channels.Value, 1, 8);
        if (SampleRate.HasValue) SampleRate = SampleRate <= 0 ? null : Math.Clamp(SampleRate.Value, 8_000, 192_000);
        if (BitRateKbps.HasValue) BitRateKbps = BitRateKbps <= 0 ? null : Math.Clamp(BitRateKbps.Value, 6, 512);
        if (StartMs.HasValue) StartMs = StartMs <= 0 ? null : StartMs;
        if (DurationMs.HasValue) DurationMs = DurationMs <= 0 ? null : DurationMs;
    }
    public override FileAdjustmentType GetAdjustmentType() => FileAdjustmentType.Audio;
    const int CURRENT_VERSION = 1;
    protected override string GenerateStringKey() {
        var key = "Audio" + (int)RequestedFormat + "|" + Channels + "|" + SampleRate + "|" + BitRateKbps + "|" + StartMs + "|" + DurationMs;
        if (Speech) key += "Speech";
        if (Temporary) key += "Tmp";
        return key;
    }
    public override byte[] ToBytes() {
        var buf = new byte[31]; // 1+4+4+4*5+1+1
        var s = buf.AsSpan();
        int p = 0;
        s[p++] = (byte)FileAdjustmentType.Audio;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], CURRENT_VERSION); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], (int)RequestedFormat); p += 4;
        foreach (var value in new[] { Channels, SampleRate, BitRateKbps, StartMs, DurationMs }) {
            BinaryPrimitives.WriteInt32LittleEndian(s[p..], value ?? int.MinValue); p += 4;
        }
        s[p++] = Speech ? (byte)1 : (byte)0;
        s[p] = Temporary ? (byte)1 : (byte)0;
        return buf;
    }
    static public new FileAdjustmentAudio FromBytes(byte[] bytes) {
        if (bytes.Length < 31) throw new ArgumentException("Invalid byte array length for FileAdjustmentAudio");
        var s = bytes.AsSpan();
        int p = 1; // skip type byte
        var version = BinaryPrimitives.ReadInt32LittleEndian(s[p..]); p += 4;
        if (version < 1 || version > CURRENT_VERSION) throw new NotSupportedException($"Unsupported FileAdjustmentAudio version: {version}");
        var obj = new FileAdjustmentAudio { RequestedFormat = (FileFormat)BinaryPrimitives.ReadInt32LittleEndian(s[p..]) }; p += 4;
        int? next(Span<byte> span) {
            var value = BinaryPrimitives.ReadInt32LittleEndian(span[p..]); p += 4;
            return value == int.MinValue ? null : value;
        }
        obj.Channels = next(s);
        obj.SampleRate = next(s);
        obj.BitRateKbps = next(s);
        obj.StartMs = next(s);
        obj.DurationMs = next(s);
        obj.Speech = s[p++] != 0;
        obj.Temporary = s[p] != 0;
        return obj;
    }
}

/// <summary>
/// The transcript of a recording or of the sound of a video: what is said, as text. One adjustment, though made in
/// steps inside the conversions (the speech taken out part by part, each a cached <see cref="FileAdjustmentAudio"/>,
/// sent to the database's File to text provider, the parts joined), and like any conversion queued, listed and cached,
/// so the service is paid once a file and language. <see cref="FileAdjustmentBase.RequestedFormat"/> is
/// <see cref="FileFormat.Json"/> (the default: the transcript with what was learnt of it, <c>TranscriptData</c>),
/// <see cref="FileFormat.Txt"/> (a line for each stretch of speech, beginning with when it is spoken, as the database
/// keeps it; <see cref="Timestamps"/> false leaves the times out), <see cref="FileFormat.Vtt"/> (a player's subtitles)
/// or <see cref="FileFormat.Srt"/>. Every format is written from the one Json transcript, at no cost.
/// <para>A request by URL never starts a transcript, which costs credits: it serves one already made, and a status
/// otherwise. Code asking the store starts it, as the text analysis does.</para>
/// <para><see cref="TranslateTo"/> asks for the transcript in another language: each stretch of speech translated by the
/// database's translation provider, its times kept, made from the transcript as spoken, which must be made already
/// (a translation never starts the speech to text).</para>
/// </summary>
public class FileAdjustmentTranscript : FileAdjustmentBase {
    public FileAdjustmentTranscript() {
        RequestedFormat = FileFormat.Json;
    }
    /// <summary>The formats a transcript is given in.</summary>
    public static bool IsTranscriptFormat(FileFormat format) => format is FileFormat.Json or FileFormat.Txt or FileFormat.Vtt or FileFormat.Srt;
    /// <summary>
    /// The language spoken, as a code of two or three letters such as "en" or "nb"; null is the language the store's
    /// text analysis asks for (its default culture's), so a transcript asked for here is the one the analysis made.
    /// </summary>
    public string? Language { get; set; }
    /// <summary>For <see cref="FileFormat.Txt"/>: false gives the lines of speech without when each is spoken.</summary>
    public bool Timestamps { get; set; } = true;
    /// <summary>
    /// The language the transcript is translated into, a code of two or three letters such as "de"; null is the transcript
    /// as spoken. Made from the transcript as spoken (<see cref="AsSpoken"/>) by the database's translation provider.
    /// </summary>
    public string? TranslateTo { get; set; }
    /// <summary>
    /// Which transcript a translation is made from: a mark the store sets (when the transcript as spoken was made), part
    /// of the key, so a transcript made again has its translations made again too. Not a caller's to set.
    /// </summary>
    public string? TranslatedFrom { get; set; }
    /// <summary>The same transcript in the canonical form, <see cref="FileFormat.Json"/>, which every other format is written from.</summary>
    public FileAdjustmentTranscript AsJson() => new() { Language = Language, TranslateTo = TranslateTo, TranslatedFrom = TranslatedFrom, Temporary = Temporary };
    /// <summary>The transcript as spoken, as <see cref="FileFormat.Json"/>: what a translation is made from.</summary>
    public FileAdjustmentTranscript AsSpoken() => new() { Language = Language, Temporary = Temporary };
    /// <summary>A code to translate into as the adjustment keeps it: two or three lower case letters, else none.</summary>
    public static string? TranslationCodeOf(string? code) => LanguageCodeOf(code) is { Length: <= 3 } c ? c : null;
    /// <summary>A language code as the adjustment keeps it: lower case letters, 2 to 8 of them, else none.</summary>
    public static string? LanguageCodeOf(string? code) {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var trimmed = code.Trim().ToLowerInvariant();
        return trimmed.Length is >= 2 and <= 8 && trimmed.All(char.IsAsciiLetterLower) ? trimmed : null;
    }
    public override void BasicSanitization() {
        if (!IsTranscriptFormat(RequestedFormat)) RequestedFormat = FileFormat.Json;
        base.BasicSanitization();
        Language = LanguageCodeOf(Language);
        TranslateTo = TranslationCodeOf(TranslateTo);
        if (TranslateTo != null && TranslateTo == Language) TranslateTo = null; // into the language spoken: the transcript itself
        TranslatedFrom = TranslateTo == null ? null : markOf(TranslatedFrom);
        if (RequestedFormat != FileFormat.Txt) Timestamps = true; // only text leaves them out: one key for the others
    }
    public override FileAdjustmentType GetAdjustmentType() => FileAdjustmentType.Transcript;
    internal static string? markOf(string? mark) => !string.IsNullOrEmpty(mark) && mark.Length <= 32 && mark.All(char.IsAsciiLetterOrDigit) ? mark : null;
    // version 2 adds TranslateTo, written only for a translation, so every other transcript keeps its bytes and URL tokens;
    // version 3 adds TranslatedFrom, written only when set
    const int CURRENT_VERSION = 3;
    protected override string GenerateStringKey() {
        var key = "Transcript" + (int)RequestedFormat + "|" + Language;
        if (TranslateTo != null) key += "|to" + TranslateTo;
        if (TranslateTo != null && TranslatedFrom != null) key += "@" + TranslatedFrom;
        if (!Timestamps) key += "NoTimes";
        if (Temporary) key += "Tmp";
        return key;
    }
    public override byte[] ToBytes() {
        var language = Encoding.ASCII.GetBytes(LanguageCodeOf(Language) ?? string.Empty);
        var to = Encoding.ASCII.GetBytes(TranslationCodeOf(TranslateTo) ?? string.Empty);
        var from = Encoding.ASCII.GetBytes(to.Length > 0 ? markOf(TranslatedFrom) ?? string.Empty : string.Empty);
        var version = from.Length > 0 ? 3 : to.Length > 0 ? 2 : 1;
        var buf = new byte[1 + 4 + 4 + 1 + 1 + language.Length + (version >= 2 ? 1 + to.Length : 0) + (version >= 3 ? 1 + from.Length : 0)];
        var s = buf.AsSpan();
        int p = 0;
        s[p++] = (byte)FileAdjustmentType.Transcript;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], version); p += 4;
        BinaryPrimitives.WriteInt32LittleEndian(s[p..], (int)RequestedFormat); p += 4;
        s[p++] = (byte)((Timestamps ? 0 : 1) | (Temporary ? 2 : 0));
        s[p++] = (byte)language.Length;
        language.CopyTo(s[p..]); p += language.Length;
        if (version >= 2) {
            s[p++] = (byte)to.Length;
            to.CopyTo(s[p..]); p += to.Length;
        }
        if (version >= 3) {
            s[p++] = (byte)from.Length;
            from.CopyTo(s[p..]);
        }
        return buf;
    }
    static public new FileAdjustmentTranscript FromBytes(byte[] bytes) {
        if (bytes.Length < 11) throw new ArgumentException("Invalid byte array length for FileAdjustmentTranscript");
        var s = bytes.AsSpan();
        int p = 1; // skip type byte
        var version = BinaryPrimitives.ReadInt32LittleEndian(s[p..]); p += 4;
        if (version < 1 || version > CURRENT_VERSION) throw new NotSupportedException($"Unsupported FileAdjustmentTranscript version: {version}");
        var obj = new FileAdjustmentTranscript { RequestedFormat = (FileFormat)BinaryPrimitives.ReadInt32LittleEndian(s[p..]) }; p += 4;
        var flags = s[p++];
        obj.Timestamps = (flags & 1) == 0;
        obj.Temporary = (flags & 2) != 0;
        int length = s[p++];
        if (bytes.Length < p + length) throw new ArgumentException("Invalid byte array length for FileAdjustmentTranscript");
        obj.Language = length == 0 ? null : Encoding.ASCII.GetString(s.Slice(p, length)); p += length;
        if (version >= 2) {
            if (bytes.Length < p + 1) throw new ArgumentException("Invalid byte array length for FileAdjustmentTranscript");
            int toLength = s[p++];
            if (bytes.Length < p + toLength) throw new ArgumentException("Invalid byte array length for FileAdjustmentTranscript");
            obj.TranslateTo = toLength == 0 ? null : Encoding.ASCII.GetString(s.Slice(p, toLength)); p += toLength;
        }
        if (version >= 3) {
            if (bytes.Length < p + 1) throw new ArgumentException("Invalid byte array length for FileAdjustmentTranscript");
            int fromLength = s[p++];
            if (bytes.Length < p + fromLength) throw new ArgumentException("Invalid byte array length for FileAdjustmentTranscript");
            obj.TranslatedFrom = fromLength == 0 ? null : Encoding.ASCII.GetString(s.Slice(p, fromLength));
        }
        return obj;
    }
}
/// <summary>
/// The sound of a video or a recording with its transcript read aloud in another language over it, the original turned down
/// while somebody speaks. As long as the file, so a player gives it in place of the file's own sound. Made by the database's
/// voice provider from the transcript translated (<see cref="FileAdjustmentTranscript.TranslateTo"/>), and paid for once a
/// language. A URL never starts one: code asking the store does.
/// </summary>
public class FileAdjustmentVoiceOver : FileAdjustmentBase {
    public FileAdjustmentVoiceOver() {
        RequestedFormat = FileFormat.Mp3;
    }
    /// <summary>The language to speak, a code of two or three letters such as "nb".</summary>
    public string? SpeakIn { get; set; }
    /// <summary>The language of the recording, as <see cref="FileAdjustmentTranscript.Language"/>.</summary>
    public string? Language { get; set; }
    /// <summary>Which transcript it is made from, as <see cref="FileAdjustmentTranscript.TranslatedFrom"/>. Not a caller's to set.</summary>
    public string? MadeFrom { get; set; }
    /// <summary>The transcript it reads aloud.</summary>
    public FileAdjustmentTranscript AsTranscript() => new() { Language = Language, TranslateTo = SpeakIn, TranslatedFrom = MadeFrom };
    public override void BasicSanitization() {
        RequestedFormat = FileFormat.Mp3;
        Language = FileAdjustmentTranscript.LanguageCodeOf(Language);
        SpeakIn = FileAdjustmentTranscript.TranslationCodeOf(SpeakIn);
        MadeFrom = SpeakIn == null ? null : FileAdjustmentTranscript.markOf(MadeFrom);
    }
    public override FileAdjustmentType GetAdjustmentType() => FileAdjustmentType.VoiceOver;
    protected override string GenerateStringKey() => "VoiceOver1|" + Language + "|" + SpeakIn + "@" + MadeFrom + (Temporary ? "Tmp" : "");
    public override byte[] ToBytes() {
        var texts = new[] { FileAdjustmentTranscript.LanguageCodeOf(Language), FileAdjustmentTranscript.TranslationCodeOf(SpeakIn), FileAdjustmentTranscript.markOf(MadeFrom) }
            .Select(t => Encoding.ASCII.GetBytes(t ?? "")).ToArray();
        // the type, the version of these bytes, and then each text with its length before it
        return [(byte)FileAdjustmentType.VoiceOver, 1, (byte)(Temporary ? 1 : 0), .. texts.SelectMany(t => t.Prepend((byte)t.Length))];
    }
    static public new FileAdjustmentVoiceOver FromBytes(byte[] bytes) {
        if (bytes.Length < 6 || bytes[1] != 1) throw new ArgumentException("Not the bytes of a FileAdjustmentVoiceOver");
        var at = 3;
        string? next() {
            int length = at < bytes.Length ? bytes[at++] : 0;
            if (at + length > bytes.Length) throw new ArgumentException("Not the bytes of a FileAdjustmentVoiceOver");
            at += length;
            return length == 0 ? null : Encoding.ASCII.GetString(bytes, at - length, length);
        }
        return new() { Temporary = bytes[2] == 1, Language = next(), SpeakIn = next(), MadeFrom = next() };
    }
}
