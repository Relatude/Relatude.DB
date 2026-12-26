using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Relatude.DB.FileToText;

namespace Relatude.DB.Voice;

/// <summary>What is said in one breath of a voice-over, in seconds from the start of the recording.</summary>
public readonly record struct VoiceOverPhrase(double Start, double End, string Text);

/// <summary>What of a voice-over one call to the voice service reads: phrases, and where in the recording its sound begins and how long it is.</summary>
public sealed record VoiceOverPart(double Start, double Length, IReadOnlyList<VoiceOverPhrase> Phrases);

/// <summary>A voice-over (<see cref="Relatude.DB.FileConversion.FileAdjustmentVoiceOver"/>) up to its mixing: what is said when, and how loud the original is meanwhile.</summary>
public static partial class VoiceOverSound {
    const double _longestPhrase = 20, _joinedPause = 1;
    const int _longestPhraseChars = 280;

    [GeneratedRegex(@"\[[^\]]*\]|♪")]
    private static partial Regex Sounds();
    [GeneratedRegex(@"[.!?…:;。！？][""'”’»)\]]*$")]
    private static partial Regex SentenceEnd();

    /// <summary>
    /// The lines of a transcript put together as they are said: subtitles cut a sentence in two or three, and read one by one
    /// each would end as a sentence does. What names a sound, such as "[music]", is not read.
    /// </summary>
    public static List<VoiceOverPhrase> PhrasesOf(IEnumerable<TranscriptCue> cues) {
        var phrases = new List<VoiceOverPhrase>();
        foreach (var cue in cues.OrderBy(c => c.Start)) {
            var text = Sounds().Replace(cue.Text, " ").Trim();
            if (!text.Any(char.IsLetterOrDigit)) continue;
            var (start, end) = (cue.Start.TotalSeconds, Math.Max(cue.Start.TotalSeconds, cue.End.TotalSeconds));
            if (phrases.Count > 0 && phrases[^1] is var last && start - last.End <= _joinedPause && end - last.Start <= _longestPhrase
                && last.Text.Length + text.Length < _longestPhraseChars && !SentenceEnd().IsMatch(last.Text)) {
                phrases[^1] = new(last.Start, end, last.Text + " " + text);
            } else {
                phrases.Add(new(start, end, text));
            }
        }
        return phrases;
    }

    /// <summary>The phrases in parts within what a call takes, cut at the longest pause near a part's end.</summary>
    public static List<VoiceOverPart> PartsOf(IReadOnlyList<VoiceOverPhrase> phrases, double length, double maxSeconds, int maxChars) {
        var parts = new List<VoiceOverPart>();
        phrases = [.. phrases.Where(p => p.Start < length)];
        var first = 0;
        while (first < phrases.Count) {
            var start = phrases[first].Start;
            var next = first;
            var chars = 0;
            while (next < phrases.Count && (next == first || chars + phrases[next].Text.Length <= maxChars && phrases[next].End - start <= maxSeconds)) chars += phrases[next++].Text.Length;
            if (next < phrases.Count && next - first > 3)
                next = Enumerable.Range((first + next) / 2 + 1, next - (first + next) / 2).MaxBy(i => phrases[i].Start - phrases[i - 1].End);
            var end = next < phrases.Count ? phrases[next].Start : length;
            parts.Add(new(start, Math.Min(end - start, maxSeconds), [.. phrases.Skip(first).Take(next - first)]));
            first = next;
        }
        return parts;
    }

    // ------------------------------------------------------------------ sound

    /// <summary>The samples of a WAV file of 16 bit mono sound, and their rate.</summary>
    public static (int Rate, short[] Samples) ReadWav(ReadOnlySpan<byte> wav) {
        if (wav.Length < 44 || !wav.StartsWith("RIFF"u8) || !wav[8..].StartsWith("WAVE"u8)) throw new InvalidDataException("The voice service gave something other than a WAV file. ");
        var rate = 0;
        for (var at = 12; at + 8 <= wav.Length;) {
            var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(wav[(at + 4)..]), wav.Length - at - 8);
            var chunk = wav.Slice(at + 8, size);
            if (wav[at..].StartsWith("fmt "u8)) {
                rate = BinaryPrimitives.ReadInt32LittleEndian(chunk[4..]);
                if (BinaryPrimitives.ReadInt16LittleEndian(chunk[2..]) != 1 || BinaryPrimitives.ReadInt16LittleEndian(chunk[14..]) != 16)
                    throw new InvalidDataException("The voice service gave sound other than 16 bit mono. ");
            } else if (wav[at..].StartsWith("data"u8)) {
                return (rate, MemoryMarshal.Cast<byte, short>(chunk[..(size / 2 * 2)]).ToArray());
            }
            at += 8 + size + size % 2;
        }
        throw new InvalidDataException("The voice service gave a WAV file with no sound in it. ");
    }

    /// <summary>A WAV file of 16 bit mono sound written as it is made, so an hour of it is never held in memory.</summary>
    public sealed class WavWriter : IDisposable {
        readonly FileStream _file;
        readonly long _samples;
        long _written;

        public WavWriter(string path, int rate, long samples) {
            _file = File.Create(path);
            (Rate, _samples) = (rate, samples);
            Span<byte> h = stackalloc byte[44];
            Encoding.ASCII.GetBytes("RIFF----WAVEfmt ", h);
            BinaryPrimitives.WriteUInt32LittleEndian(h[4..], (uint)(samples * 2 + 36));
            BinaryPrimitives.WriteInt32LittleEndian(h[16..], 16);
            BinaryPrimitives.WriteInt16LittleEndian(h[20..], 1);
            BinaryPrimitives.WriteInt16LittleEndian(h[22..], 1);
            BinaryPrimitives.WriteInt32LittleEndian(h[24..], rate);
            BinaryPrimitives.WriteInt32LittleEndian(h[28..], rate * 2);
            BinaryPrimitives.WriteInt16LittleEndian(h[32..], 2);
            BinaryPrimitives.WriteInt16LittleEndian(h[34..], 16);
            Encoding.ASCII.GetBytes("data", h[36..]);
            BinaryPrimitives.WriteUInt32LittleEndian(h[40..], (uint)(samples * 2));
            _file.Write(h);
        }

        public int Rate { get; }

        /// <summary>The samples from a time on, silence before them; what is past the end is left out.</summary>
        public void Write(double at, ReadOnlySpan<short> samples) {
            silence((long)(at * Rate) - _written);
            var room = (int)Math.Clamp(_samples - _written, 0, samples.Length);
            _file.Write(MemoryMarshal.AsBytes(samples[..room]));
            _written += room;
        }

        void silence(long count) {
            count = Math.Min(count, _samples - _written);
            Span<byte> zeros = stackalloc byte[4096];
            zeros.Clear();
            for (var left = count * 2; left > 0; left -= zeros.Length) _file.Write(zeros[..(int)Math.Min(left, zeros.Length)]);
            if (count > 0) _written += count;
        }

        public void Dispose() {
            silence(_samples - _written);
            _file.Dispose();
        }
    }

    /// <summary>Where there is sound, in seconds from <paramref name="offset"/>.</summary>
    public static IEnumerable<(double Start, double End)> HeardIn(short[] samples, int rate, double offset) {
        var window = rate / 50;
        double? since = null;
        for (var at = 0; at < samples.Length; at += window) {
            var loud = samples.AsSpan(at, Math.Min(window, samples.Length - at)).ContainsAnyExceptInRange((short)-300, (short)300);
            var time = offset + at / (double)rate;
            if (loud) since ??= time;
            else if (since is { } start) {
                yield return (start, time);
                since = null;
            }
        }
        if (since is { } open) yield return (open, offset + samples.Length / (double)rate);
    }

    /// <summary>How loud the original is while it is talked over, and the time it takes to go down and come up again.</summary>
    const double _under = 0.14, _down = 0.25, _up = 0.6;
    /// <summary>A pause shorter than this is talked through: the original would only come up to go down again.</summary>
    const double _talkedThrough = 1.5;
    /// <summary>The rate of the gain's file: ffmpeg multiplies the original by it.</summary>
    public const int GainRate = 8_000;

    /// <summary>
    /// Writes how loud the original is over time, as a sound: 1 where nobody speaks, low while either the original does or
    /// its translation. Runs past the length, as a sound multiplied by one that ends, ends with it.
    /// </summary>
    public static void WriteGain(string path, double length, IEnumerable<(double Start, double End)> spoken) {
        var spans = new List<(double Start, double End)>();
        foreach (var s in spoken.OrderBy(s => s.Start)) {
            if (spans.Count > 0 && s.Start - spans[^1].End < _talkedThrough) spans[^1] = (spans[^1].Start, Math.Max(spans[^1].End, s.End));
            else spans.Add(s);
        }
        const int step = GainRate / 100;
        var steps = (long)Math.Ceiling((length + 5) * 100);
        using var file = new WavWriter(path, GainRate, steps * step);
        var block = new short[step];
        var from = 1d;
        var span = 0;
        for (long i = 0; i < steps; i++) {
            var time = (i + 1) / 100d;
            while (span < spans.Count && time > spans[span].End + _up) span++;
            var to = 1d;
            if (span < spans.Count) {
                var (start, end) = spans[span];
                var share = time < start ? 1 - (start - time) / _down : time > end ? 1 - (time - end) / _up : 1;
                to = 1 - (1 - _under) * Math.Clamp(share, 0, 1);
            }
            for (var j = 0; j < step; j++) block[j] = (short)((from + (to - from) * (j + 1) / step) * short.MaxValue);
            file.Write(i / 100d, block);
            from = to;
        }
    }
}
