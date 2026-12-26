using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using Relatude.DB.Common;
using Relatude.DB.FileConversion;
using Relatude.DB.FileConversion.FFMpeg;
using Relatude.DB.FileToText;

namespace Relatude.DB.Voice;

/// <summary>
/// Makes voice-overs (<see cref="FileAdjustmentVoiceOver"/>): the transcript in the language asked for, which is translated
/// where it is not yet, read aloud by the database's voice provider and laid over the file's own sound. Never calls the
/// file-to-text provider: a file with no transcript has no voice-over.
/// </summary>
public sealed class VoiceOverConverter(Func<IVoiceProvider?> provider) : IFileConverter {
    /// <summary>What one call reads at most. The service may take less.</summary>
    const int _partSeconds = 900, _partChars = 15_000;

    FileConversionEngine? _engine;
    readonly ConcurrentDictionary<Guid, Working> _working = new();

    public int ThreadCount { get; set; } = 2;
    public int CallDelayMs { get; set; } = 0;
    public bool MakesVoiceOvers => true;
    public void Initialize(FileConversionEngine conversionEngine) => _engine = conversionEngine;
    public bool SupportsConversion(FileType inBase, FileFormat inDetailed, FileType outBase, FileFormat outDetailed)
        => inBase is FileType.Audio or FileType.Video && outDetailed == FileFormat.Mp3;

    public Task<bool> CancelAsync(Guid key) {
        if (!_working.TryGetValue(key, out var working)) return Task.FromResult(false);
        try { working.Cancellation.Cancel(); } catch (ObjectDisposedException) { }
        return Task.FromResult(true);
    }

    public async Task<ConversionProgress> DoConvertWork(InputFileSource source, FileConversionInfo info) {
        var engine = _engine ?? throw new InvalidOperationException("The converter was not initialized. ");
        if (info.IdWithAdjustment.Adjustment is not FileAdjustmentVoiceOver { SpeakIn: { } language } adjustment) return failed("A voice-over is asked for with the language to speak in. ");
        if (provider() is not { } voice) return failed("The database has no voice service, which reads transcripts aloud. ");
        var key = info.IdWithAdjustment.GetKey();
        using var working = new Working();
        _working[key] = working;
        var folder = Path.Combine(engine.LocalTempFolderPath, Guid.NewGuid().ToString());
        try {
            Directory.CreateDirectory(folder);
            return new(new(FileConversionStatus.Ready, 100), null, await makeAsync(engine, voice, source, info, adjustment, language, folder, working));
        } catch (OperationCanceledException) when (working.Cancellation.IsCancellationRequested) {
            throw;
        } catch (RelatudeServiceException error) {
            return failed(error.Reason ?? error.Message);
        } catch (Exception error) {
            return failed(error.Message);
        } finally {
            _working.TryRemove(new KeyValuePair<Guid, Working>(key, working));
            try { Directory.Delete(folder, true); } catch { }
        }
    }
    static ConversionProgress failed(string why) => new(new FileConversionProgressInfo(FileConversionStatus.Error, 0, 0, why));

    static async Task<string> makeAsync(FileConversionEngine engine, IVoiceProvider voice, InputFileSource source, FileConversionInfo info,
        FileAdjustmentVoiceOver adjustment, string language, string folder, Working working) {
        var cancellation = working.Cancellation.Token;
        // first what costs nothing: a translation paid for and then not read would be a waste
        var transcript = adjustment.AsTranscript();
        if (!engine.TryGetProgressInfo(FileConversionEngine.InfoOf(info, transcript.AsSpoken()), false, source, out var made) || made.Status != FileConversionStatus.Ready)
            throw new InvalidOperationException("No transcript of this file has been made in the language spoken, which a voice-over is made from. ");
        var spoken = TranscriptData.FromBytes((await engine.ConvertAsync(info, transcript.AsSpoken(), source, null, cancellation)).Bytes);
        if (!spoken.Timed) throw new InvalidOperationException("The transcript of this file does not say when each line is spoken, which a voice-over needs. ");
        if (TranscriptTranslation.SameLanguage(spoken.Language, language)) throw new InvalidOperationException("This file is spoken in that language already. ");
        var voices = await voice.GetVoicesAsync(cancellation);
        if (voices.MaxTrackSeconds <= 0) throw new InvalidOperationException("The voice service here does not read transcripts aloud. ");
        if (!voices.Speaks(language)) throw new InvalidOperationException("The voice service has no voice for \"" + language + "\". ");

        working.Tell("Translating into " + language, 0, 20, 10);
        var translated = TranscriptData.FromBytes((await engine.ConvertAsync(info, transcript, source, null, cancellation)).Bytes);
        var phrases = VoiceOverSound.PhrasesOf(Transcript.Parse(translated.Text));
        if (phrases.Count == 0) throw new InvalidOperationException("Nothing is said in this file. ");

        await FFmpeg.EnsureAsync();
        string input;
        if (source.HasLocalFilePath) input = source.GetLocalFilePathOrThrow();
        else {
            input = Path.Combine(folder, "input" + FileFormatUtil.GetExtensionWithDot(info.FromFormat));
            await using var from = await source.OpenInputStream();
            await using var to = File.Create(input);
            await from.CopyToAsync(to, cancellation);
        }
        var probe = await FFmpegProcess.ProbeAsync(input, cancellation);
        if (!probe.HasAudio) throw new InvalidOperationException("The file has no sound. ");
        var length = probe.Duration > TimeSpan.Zero ? probe.Duration.TotalSeconds : phrases[^1].End;

        var parts = VoiceOverSound.PartsOf(phrases, length, Math.Min(voices.MaxTrackSeconds, _partSeconds), Math.Min(voices.MaxTextChars, _partChars));
        var read = Path.Combine(folder, "voice.wav");
        var heard = phrases.Select(p => (p.Start, p.End)).ToList();
        VoiceOverSound.WavWriter? file = null;
        try {
            for (var i = 0; i < parts.Count; i++) {
                var part = parts[i];
                working.Tell("Reading it aloud" + (parts.Count > 1 ? $", part {i + 1} of {parts.Count}" : ""), 20 + 60 * i / parts.Count, 20 + 60 * (i + 1) / parts.Count, 5 + part.Length / 12);
                var sound = await voice.SpeakTrackAsync([.. part.Phrases.Select(p => new SpeechCue(TimeSpan.FromSeconds(p.Start - part.Start), p.Text))],
                    TimeSpan.FromSeconds(part.Length), new SpeechOptions { Language = language, Format = SpeechFormat.Wav }, false, cancellation);
                var (rate, samples) = VoiceOverSound.ReadWav(sound.Bytes);
                file ??= new(read, rate, (long)(length * rate));
                if (rate != file.Rate) throw new InvalidDataException("The voice service gave parts of different kinds. ");
                file.Write(part.Start, samples);
                heard.AddRange(VoiceOverSound.HeardIn(samples, rate, part.Start));
            }
        } finally {
            file?.Dispose();
        }

        var gain = Path.Combine(folder, "gain.wav");
        VoiceOverSound.WriteGain(gain, length, heard);
        working.Tell("Mixing it with the original", 80, 100, 5 + length / 60);
        Directory.CreateDirectory(engine.LocalTempFolderPath);
        var output = Path.Combine(engine.LocalTempFolderPath, Guid.NewGuid() + ".mp3");
        try {
            await FFmpegProcess.RunAsync(["-i", input, "-i", read, "-i", gain, "-filter_complex",
                "[0:a:0]aresample=48000:async=1:first_pts=0," + (isMono(probe) ? "pan=stereo|c0=c0|c1=c0," : "") + "aformat=sample_fmts=fltp:channel_layouts=stereo[original];" +
                "[2:a]aresample=48000,pan=stereo|c0=c0|c1=c0,aformat=sample_fmts=fltp[gain];" +
                "[original][gain]amultiply[under];" +
                "[1:a]aresample=48000,pan=stereo|c0=c0|c1=c0,aformat=sample_fmts=fltp[voice];" +
                "[under][voice]amix=inputs=2:duration=first:normalize=0,alimiter=limit=0.95:level=0[mixed]",
                "-map", "[mixed]", "-map_metadata", "-1", "-t", length.ToString("0.###", CultureInfo.InvariantCulture),
                "-c:a", "libmp3lame", "-b:a", "128k", "-f", "mp3", output], cancellation, TimeSpan.FromSeconds(length), working.Mixed);
            return output;
        } catch {
            try { File.Delete(output); } catch { }
            throw;
        }
    }

    // ffmpeg takes 3 dB off a mono sound it makes stereo by itself
    static bool isMono(MediaProbe probe) {
        using var json = JsonDocument.Parse(probe.Json);
        return json.RootElement.GetProperty("streams").EnumerateArray().FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "audio") is { ValueKind: JsonValueKind.Object } sound
            && sound.TryGetProperty("channels", out var channels) && channels.GetInt32() == 1;
    }

    public bool TryGetLiveStatus(Guid key, [MaybeNullWhen(false)] out FileConversionProgressInfo status) {
        status = _working.TryGetValue(key, out var working) ? working.Now() : null;
        return status != null;
    }

    // a second of silence: a player asked for one that is not made has something to play
    public byte[] CreateStatusResponse(FileFormat requestedFormat, int width, int height, List<string> text, string textColor, string fillColor) => Silence();
    internal static byte[] Silence() {
        var sound = new byte[42 * 288];
        for (var at = 0; at < sound.Length; at += 288) new byte[] { 0xFF, 0xF3, 0xA4, 0xC4 }.CopyTo(sound, at);
        return sound;
    }

    /// <summary>A voice-over being made: how to stop it, and how far it has come, crept through while a service works, which says nothing until it answers.</summary>
    sealed class Working : IDisposable {
        public readonly CancellationTokenSource Cancellation = new();
        readonly object _lock = new();
        (string Message, double From, double To, double Expected) _step = ("Starting", 0, 0, 1);
        Stopwatch _since = Stopwatch.StartNew();
        double? _mixed;

        public void Tell(string message, double from, double to, double expectedSeconds) {
            lock (_lock) (_step, _since) = ((message, from, to, expectedSeconds), Stopwatch.StartNew());
        }
        public void Mixed(double percent) {
            lock (_lock) _mixed = percent;
        }
        public FileConversionProgressInfo Now() {
            lock (_lock) {
                var share = _mixed is { } mixed ? Math.Clamp(mixed / 100, 0, 1) : 0.95 * (1 - Math.Exp(-_since.Elapsed.TotalSeconds / _step.Expected));
                return new(FileConversionStatus.InProgress, (int)(_step.From + (_step.To - _step.From) * share), -1, _step.Message);
            }
        }
        public void Dispose() => Cancellation.Dispose();
    }
}
