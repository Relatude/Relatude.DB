using LibAvifSharp;
using LibAvifSharp.NativeTypes;
using Relatude.DB.Common;
using SkiaSharp;
using System.Text.Json;

namespace Relatude.DB.FileConversion;

/// <summary>SkiaSharp-backed implementation of <see cref="IImage"/>.</summary>
internal sealed class SkiaImage : IImage {
    readonly SKBitmap _bitmap;

    public int Width => _bitmap.Width;
    public int Height => _bitmap.Height;

    public SkiaImage(SKBitmap bitmap) => _bitmap = bitmap;

    // the size is read from the header first: a file declaring a huge picture is refused before it is allocated
    public static SkiaImage Load(Stream stream) {
        using var codec = SKCodec.Create(stream) ?? throw new InvalidOperationException("Failed to decode image.");
        ImageLimits.ThrowIfTooLarge(codec.Info.Width, codec.Info.Height);
        var decoded = SKBitmap.Decode(codec) ?? throw new InvalidOperationException("Failed to decode image.");
        return new(Oriented(decoded, codec.EncodedOrigin));
    }

    // turned as the file's EXIF orientation says, as the native decoder and browsers do: SKBitmap.Decode leaves it as stored
    static SKBitmap Oriented(SKBitmap src, SKEncodedOrigin origin) {
        if (origin == SKEncodedOrigin.TopLeft) return src;
        float w = src.Width, h = src.Height;
        // where a stored pixel goes: x' = a x + b y + c, y' = d x + e y + f
        var (a, b, c, d, e, f) = origin switch {
            SKEncodedOrigin.TopRight => (-1f, 0f, w, 0f, 1f, 0f),     // mirrored
            SKEncodedOrigin.BottomRight => (-1f, 0f, w, 0f, -1f, h),  // upside down
            SKEncodedOrigin.BottomLeft => (1f, 0f, 0f, 0f, -1f, h),   // mirrored upside down
            SKEncodedOrigin.LeftTop => (0f, 1f, 0f, 1f, 0f, 0f),      // across the diagonal
            SKEncodedOrigin.RightTop => (0f, -1f, h, 1f, 0f, 0f),     // a quarter turn clockwise
            SKEncodedOrigin.RightBottom => (0f, -1f, h, -1f, 0f, w),  // across the other diagonal
            SKEncodedOrigin.LeftBottom => (0f, 1f, 0f, -1f, 0f, w),   // a quarter turn counterclockwise
            _ => (1f, 0f, 0f, 0f, 1f, 0f),
        };
        var swaps = origin >= SKEncodedOrigin.LeftTop;
        var dst = new SKBitmap(src.Info.WithSize(swaps ? src.Height : src.Width, swaps ? src.Width : src.Height));
        using (var canvas = new SKCanvas(dst)) {
            canvas.SetMatrix(new SKMatrix(a, b, c, d, e, f, 0, 0, 1));
            canvas.DrawBitmap(src, 0, 0);
        }
        src.Dispose();
        return dst;
    }

    // ── Metadata  ──────────────────────────────────────────────────────────
    public string? GetJsonDetails() {
        if (_bitmap == null) return null;
        var cs = _bitmap.Info.ColorSpace;
        var meta = new {
            Width = _bitmap.Width,
            Height = _bitmap.Height,
            AspectRatio = Math.Round((double)_bitmap.Width / _bitmap.Height, 4),
            TotalPixels = _bitmap.Width * _bitmap.Height,
            ColorType = _bitmap.ColorType.ToString(),
            AlphaType = _bitmap.AlphaType.ToString(),
            IsOpaque = _bitmap.Info.IsOpaque,
            BitsPerPixel = _bitmap.Info.BitsPerPixel,
            BytesPerPixel = _bitmap.BytesPerPixel,
            RowBytes = _bitmap.RowBytes,
            ByteCount = _bitmap.ByteCount,
            MemorySizeMB = Math.Round(_bitmap.ByteCount / (1024.0 * 1024.0), 4),
            IsImmutable = _bitmap.IsImmutable,
            IsEmpty = _bitmap.IsEmpty,
            IsNull = _bitmap.IsNull,
            ColorSpaceIsSRgb = cs?.IsSrgb ?? true,
            ColorSpaceGammaIsLinear = cs?.GammaIsLinear ?? false,
        };
        return JsonSerializer.Serialize(meta, new JsonSerializerOptions());
    }


    // ── Geometry ────────────────────────────────────────────────────────────

    public IImage Crop(int x, int y, int width, int height) {
        var w = Math.Clamp(width, 1, Width);
        var h = Math.Clamp(height, 1, Height);
        return new SkiaImage(CropBitmap(_bitmap, Math.Clamp(x, 0, Width - w), Math.Clamp(y, 0, Height - h), w, h));
    }

    public IImage Rotate(double degrees) {
        double norm = ((degrees % 360) + 360) % 360;
        if (norm == 0) return new SkiaImage(_bitmap.Copy());

        // Fast paths for cardinal angles
        if (norm == 90) return new SkiaImage(Rotate90CW(_bitmap));
        if (norm == 180) return new SkiaImage(Rotate180(_bitmap));
        if (norm == 270) return new SkiaImage(Rotate90CCW(_bitmap));

        // Arbitrary angle: rotate around centre, expand canvas to fit
        float rad = (float)(degrees * Math.PI / 180.0);
        float cos = MathF.Abs(MathF.Cos(rad)), sin = MathF.Abs(MathF.Sin(rad));
        int newW = (int)MathF.Ceiling(Width * cos + Height * sin);
        int newH = (int)MathF.Ceiling(Width * sin + Height * cos);
        using var surface = SKSurface.Create(new SKImageInfo(newW, newH));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        c.Translate(newW / 2f, newH / 2f);
        c.RotateDegrees((float)degrees);
        c.Translate(-Width / 2f, -Height / 2f);
        c.DrawBitmap(_bitmap, 0, 0);
        return new SkiaImage(SKBitmap.FromImage(surface.Snapshot()));
    }

    public IImage Resize(int? width, int? height, ImageCropMode cropMode = ImageCropMode.Fill, CropHints hints = default) {
        int srcW = Width, srcH = Height;
        // Derive missing dimension preserving aspect ratio (unless Stretch)
        int targetW, targetH;
        if (cropMode == ImageCropMode.Stretch) {
            targetW = width ?? srcW;
            targetH = height ?? srcH;
        } else if (width.HasValue && !height.HasValue) {
            targetW = width.Value;
            targetH = Math.Max(1, (int)Math.Round(targetW * (double)srcH / srcW));
        } else if (height.HasValue && !width.HasValue) {
            targetH = height.Value;
            targetW = Math.Max(1, (int)Math.Round(targetH * (double)srcW / srcH));
        } else {
            targetW = width ?? srcW;
            targetH = height ?? srcH;
        }

        if (targetW == srcW && targetH == srcH) return new SkiaImage(_bitmap.Copy());

        var bg = ParseColor(hints.BackgroundColor);

        return cropMode switch {
            ImageCropMode.Stretch => new SkiaImage(ResizeBitmap(_bitmap, targetW, targetH)),
            ImageCropMode.Fill => new SkiaImage(ResizeAndCrop(_bitmap, targetW, targetH, hints.FocusX, hints.FocusY, hints.OffsetX, hints.OffsetY)),
            ImageCropMode.Fit => new SkiaImage(ResizeToFit(_bitmap, targetW, targetH, bg)),
            _ => new SkiaImage(ResizeAuto(_bitmap, targetW, targetH, hints.FocusX, hints.FocusY, hints.OffsetX, hints.OffsetY, bg)),
        };
    }

    // ── Colour adjustments ──────────────────────────────────────────────────

    public IImage AdjustBrightness(double brightness) => ApplyColorMatrix(ColorMatrix.ContrastBrightness(1f, (float)(brightness / 100.0)));
    public IImage AdjustContrast(double contrast) => ApplyColorMatrix(ColorMatrix.ContrastBrightness((float)((contrast + 100.0) / 100.0), 0f));
    public IImage AdjustSaturation(double saturation) => ApplyColorMatrix(ColorMatrix.Saturation((float)((saturation + 100.0) / 100.0)));
    public IImage AdjustHue(double hueShift) => ApplyColorMatrix(ColorMatrix.HueRotation((float)hueShift));

    public IImage InvertLuminance() {
        // Invert first, then rotate the hue back: inverting red gives cyan, and rotating cyan by 180
        // returns it to red — at the inverted lightness, which is the whole point. The other order
        // would simply undo itself.
        using var inverted = ApplyColorMatrix(ColorMatrix.Invert());
        return inverted.AdjustHue(180);
    }

    public ImageToneAnalysis AnalyzeTone() {
        var bitmap = _bitmap;
        return ImageToneAnalysis.Analyze(Width, Height, (int x, int y, out byte r, out byte g, out byte b, out byte a) => {
            var c = bitmap.GetPixel(x, y);
            r = c.Red; g = c.Green; b = c.Blue; a = c.Alpha;
        });
    }

    public IImage AdjustSharpness(double sharpness) {
        if (sharpness == 0) return new SkiaImage(_bitmap.Copy());
        if (sharpness < 0) {
            // Gaussian blur: map -1..-100 → sigma 0.5..20
            float sigma = (float)(-sharpness / 100.0 * 19.5 + 0.5);
            using var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(sigma, sigma) };
            return DrawWithPaint(paint);
        }
        // Unsharp-mask sharpening: amount 0..1
        float amount = (float)(sharpness / 100.0);
        using var sharpenPaint = new SKPaint {
            ImageFilter = SKImageFilter.CreateMatrixConvolution(
            new SKSizeI(3, 3),
            [  0, -amount,        0,
              -amount, 1 + 4 * amount, -amount,
               0, -amount,        0 ],
            1f, 0f, new SKPointI(1, 1), SKShaderTileMode.Clamp, true)
        };
        return DrawWithPaint(sharpenPaint);
    }

    // ── Drawing ─────────────────────────────────────────────────────────────

    public IImage DrawLine(int x1, int y1, int x2, int y2, int width, string color) {
        var dst = new SKBitmap(Width, Height);
        using var c = new SKCanvas(dst);
        c.DrawBitmap(_bitmap, 0, 0);
        using var paint = new SKPaint { Color = ParseColor(color), StrokeWidth = width, IsAntialias = false, IsStroke = true };
        c.DrawLine(x1, y1, x2, y2, paint);
        return new SkiaImage(dst);
    }

    public IImage DrawText(int x, int y, string text, int fontSizeInPixels, string color, bool sansSerif) {
        var dst = new SKBitmap(Width, Height);
        using var c = new SKCanvas(dst);
        c.DrawBitmap(_bitmap, 0, 0);
        using var font = new SKFont(sansSerif ? SKTypeface.FromFamilyName("Arial") : SKTypeface.FromFamilyName("Georgia"), fontSizeInPixels);
        using var paint = new SKPaint { Color = ParseColor(color) };
        c.DrawText(text, x, y + fontSizeInPixels, font, paint);
        return new SkiaImage(dst);
    }

    public IImage DrawBox(int x1, int y1, int x2, int y2, int borderWidth, string borderColor, bool filled, string fillColor) {
        var dst = new SKBitmap(Width, Height);
        using var c = new SKCanvas(dst);
        c.DrawBitmap(_bitmap, 0, 0);
        var rect = new SKRect(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
        if (filled) {
            using var fillPaint = new SKPaint { Color = ParseColor(fillColor), IsStroke = false };
            var inner = SKRect.Inflate(rect, -borderWidth, -borderWidth);
            if (inner.Width > 0 && inner.Height > 0) c.DrawRect(inner, fillPaint);
        }
        if (borderWidth > 0) {
            using var borderPaint = new SKPaint { Color = ParseColor(borderColor), StrokeWidth = borderWidth, IsStroke = true, IsAntialias = false };
            var borderRect = SKRect.Inflate(rect, -borderWidth / 2f, -borderWidth / 2f);
            c.DrawRect(borderRect, borderPaint);
        }
        return new SkiaImage(dst);
    }

    // ── Encode ──────────────────────────────────────────────────────────────

    public byte[] Encode(FileFormat format, int? quality = null) {
        var (skFormat, q) = ToSkiaFormat(format, quality);
        if (format == FileFormat.Avif) {
            using var ds = AvifEncoder.Encode(_bitmap, settings => {
                settings.PixelFormat = AvifPixelFormat.AVIF_PIXEL_FORMAT_YUV420;
                settings.CodecChoice = AvifCodecChoice.AVIF_CODEC_CHOICE_SVT;
            });
            return ds.MemorySpan.ToArray();
        } else {
            using var data = _bitmap.Encode(skFormat, q);
            if (data == null) throw new Exception("Unable to encode format: " + skFormat);
            return data.ToArray();
        }
    }

    public void Dispose() => _bitmap.Dispose();

    // ── Helpers ─────────────────────────────────────────────────────────────

    static SKBitmap ResizeBitmap(SKBitmap src, int w, int h) {
        var dst = new SKBitmap(w, h);
        //src.ScalePixels(dst, SKSamplingOptions.Default);
        //src.ScalePixels(dst, new SKSamplingOptions(SKCubicResampler.Mitchell));
        src.ScalePixels(dst, new SKSamplingOptions(SKCubicResampler.CatmullRom));
        return dst;
    }

    static SKBitmap ResizeAndCrop(SKBitmap src, int targetW, int targetH, int? focusX, int? focusY, int? offsetX, int? offsetY) {
        double scale = Math.Max((double)targetW / src.Width, (double)targetH / src.Height);
        int scaledW = Math.Max(1, (int)Math.Round(src.Width * scale));
        int scaledH = Math.Max(1, (int)Math.Round(src.Height * scale));
        using var scaled = ResizeBitmap(src, scaledW, scaledH);
        // Map focus point into scaled space
        int fx = focusX.HasValue ? (int)Math.Round(focusX.Value * scale) : scaledW / 2;
        int fy = focusY.HasValue ? (int)Math.Round(focusY.Value * scale) : scaledH / 2;
        int x = Math.Clamp(fx - targetW / 2 + (offsetX ?? 0), 0, Math.Max(0, scaledW - targetW));
        int y = Math.Clamp(fy - targetH / 2 + (offsetY ?? 0), 0, Math.Max(0, scaledH - targetH));
        return CropBitmap(scaled, x, y, targetW, targetH);
    }

    static SKBitmap ResizeToFit(SKBitmap src, int canvasW, int canvasH, SKColor bg) {
        double scale = Math.Min((double)canvasW / src.Width, (double)canvasH / src.Height);
        int scaledW = Math.Max(1, (int)Math.Round(src.Width * scale));
        int scaledH = Math.Max(1, (int)Math.Round(src.Height * scale));
        using var scaled = ResizeBitmap(src, scaledW, scaledH);
        var canvas = new SKBitmap(canvasW, canvasH);
        using var c = new SKCanvas(canvas);
        c.Clear(bg);
        c.DrawBitmap(scaled, (canvasW - scaledW) / 2f, (canvasH - scaledH) / 2f);
        return canvas;
    }

    static SKBitmap ResizeAuto(SKBitmap src, int targetW, int targetH, int? focusX, int? focusY, int? offsetX, int? offsetY, SKColor bg) {
        // Auto: use Fit when edges are mostly uniform, otherwise Fill
        double canvasAspect = (double)targetW / targetH;
        double imgAspect = (double)src.Width / src.Height;
        bool useFit = Math.Abs(canvasAspect - imgAspect) < 0.05; // close enough aspect → fit
        return useFit
            ? ResizeToFit(src, targetW, targetH, bg)
            : ResizeAndCrop(src, targetW, targetH, focusX, focusY, offsetX, offsetY);
    }

    static SKBitmap CropBitmap(SKBitmap src, int x, int y, int w, int h) {
        var dst = new SKBitmap(w, h);
        using var c = new SKCanvas(dst);
        c.DrawBitmap(src, new SKRect(x, y, x + w, y + h), new SKRect(0, 0, w, h));
        return dst;
    }

    static SKBitmap Rotate90CW(SKBitmap src) {
        var dst = new SKBitmap(src.Height, src.Width);
        using var c = new SKCanvas(dst);
        c.Translate(dst.Width, 0);
        c.RotateDegrees(90);
        c.DrawBitmap(src, 0, 0);
        return dst;
    }

    static SKBitmap Rotate90CCW(SKBitmap src) {
        var dst = new SKBitmap(src.Height, src.Width);
        using var c = new SKCanvas(dst);
        c.Translate(0, dst.Height);
        c.RotateDegrees(-90);
        c.DrawBitmap(src, 0, 0);
        return dst;
    }

    static SKBitmap Rotate180(SKBitmap src) {
        var dst = new SKBitmap(src.Width, src.Height);
        using var c = new SKCanvas(dst);
        c.Translate(src.Width, src.Height);
        c.RotateDegrees(180);
        c.DrawBitmap(src, 0, 0);
        return dst;
    }

    IImage ApplyColorMatrix(float[] matrix) {
        using var filter = SKColorFilter.CreateColorMatrix(matrix);
        using var paint = new SKPaint { ColorFilter = filter };
        return DrawWithPaint(paint);
    }

    IImage DrawWithPaint(SKPaint paint) {
        var dst = new SKBitmap(Width, Height);
        using var c = new SKCanvas(dst);
        c.DrawBitmap(_bitmap, 0, 0, paint);
        return new SkiaImage(dst);
    }

    // "#RRGGBBAA", the alpha last as CSS and the native images have it (SKColor.TryParse reads eight digits as ARGB)
    static SKColor ParseColor(string? hex) =>
        IImageExt.TryParseHexColor(hex, out var r, out var g, out var b, out var a) ? new SKColor(r, g, b, a)
        : string.IsNullOrWhiteSpace(hex) ? SKColors.Transparent
        : SKColor.TryParse(hex, out var c) ? c : SKColors.Transparent;

    public IImage Inset(int x, int y, int width, int height) {
        int w = Math.Clamp(width, 1, Width), h = Math.Clamp(height, 1, Height);
        int left = Math.Clamp(x, 0, Width - w), top = Math.Clamp(y, 0, Height - h);
        using var scaled = ResizeBitmap(_bitmap, w, h);
        var canvas = new SKBitmap(Width, Height);
        using var c = new SKCanvas(canvas);
        c.Clear(SKColors.Transparent);
        c.DrawBitmap(scaled, left, top);
        return new SkiaImage(canvas);
    }

    public IImage Underlay(string color) {
        var background = ParseColor(color);
        var result = new SKBitmap(_bitmap.Width, _bitmap.Height);
        using var c = new SKCanvas(result);
        c.Clear(background);
        c.DrawBitmap(_bitmap, 0, 0);
        return new SkiaImage(result);
    }

    static (SKEncodedImageFormat format, int quality) ToSkiaFormat(FileFormat fmt, int? quality) => fmt switch {
        FileFormat.Jpeg => (SKEncodedImageFormat.Jpeg, quality ?? 85),
        FileFormat.Png => (SKEncodedImageFormat.Png, 100),
        FileFormat.Gif => (SKEncodedImageFormat.Gif, 100),
        FileFormat.Bmp => (SKEncodedImageFormat.Bmp, 100),
        FileFormat.Webp => (SKEncodedImageFormat.Webp, quality ?? 85),
        FileFormat.Avif => (SKEncodedImageFormat.Avif, quality ?? 85),
        _ => (SKEncodedImageFormat.Png, 100),
    };

    internal static SkiaImage Create(int width, int height) {
        var bitmap = new SKBitmap(width, height);
        return new SkiaImage(bitmap);
    }

    // ── Colour matrix helpers ────────────────────────────────────────────────
    // All matrices are 4×5 (row-major) as expected by SKColorFilter.CreateColorMatrix.

    static class ColorMatrix {
        static float[] Identity() => [
            1, 0, 0, 0, 0,
            0, 1, 0, 0, 0,
            0, 0, 1, 0, 0,
            0, 0, 0, 1, 0,
        ];

        /// <param name="contrast">1 = no change, 0 = grey, 2 = double contrast</param>
        /// <param name="brightness">0 = no change, 1 = white, -1 = black (pre-scaled from -1..1)</param>
        public static float[] ContrastBrightness(float contrast, float brightness) {
            float t = (1f - contrast) / 2f + brightness;
            return [
                contrast, 0, 0, 0, t,
                0, contrast, 0, 0, t,
                0, 0, contrast, 0, t,
                0, 0, 0,        1, 0,
            ];
        }

        /// <summary>Invert every colour channel, leaving alpha alone.</summary>
        public static float[] Invert() => [
            -1,  0,  0, 0, 1,
             0, -1,  0, 0, 1,
             0,  0, -1, 0, 1,
             0,  0,  0, 1, 0,
        ];

        /// <param name="s">1 = no change, 0 = greyscale, 2 = double saturation</param>
        public static float[] Saturation(float s) {
            float r = 0.213f * (1 - s), g = 0.715f * (1 - s), b = 0.072f * (1 - s);
            return [
                r + s,     g,     b, 0, 0,
                    r, g + s,     b, 0, 0,
                    r,     g, b + s, 0, 0,
                    0,     0,     0, 1, 0,
            ];
        }

        public static float[] HueRotation(float degrees) {
            float rad = degrees * MathF.PI / 180f;
            float cos = MathF.Cos(rad), sin = MathF.Sin(rad);
            return [
                0.213f + cos * 0.787f - sin * 0.213f,  0.715f - cos * 0.715f - sin * 0.715f,  0.072f - cos * 0.072f + sin * 0.928f, 0, 0,
                0.213f - cos * 0.213f + sin * 0.143f,  0.715f + cos * 0.285f + sin * 0.140f,  0.072f - cos * 0.072f - sin * 0.283f, 0, 0,
                0.213f - cos * 0.213f - sin * 0.787f,  0.715f - cos * 0.715f + sin * 0.715f,  0.072f + cos * 0.928f + sin * 0.072f, 0, 0,
                0, 0, 0, 1, 0,
            ];
        }
    }
}
