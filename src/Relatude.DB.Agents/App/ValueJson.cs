using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Relatude.DB.Common;
using Relatude.DB.NodeServer.Json;

namespace Relatude.DB.Agents.App;

/// <summary>Nodes and results of queries much as the application's own API would answer them, with enum values by name and files in short.</summary>
static class ValueJson {
    static readonly JsonSerializerOptions options = new(RelatudeDBJsonOptions.SSE) {
        Encoder = ToolJson.Options.Encoder,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new FileJson(), new IdJson() },
    };

    /// <summary>A file by what it is: where it is kept is of no use to whoever reads.</summary>
    sealed class FileJson : JsonConverter<FileValue> {
        public override FileValue Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, FileValue file, JsonSerializerOptions options) {
            if (file.IsEmpty) {
                writer.WriteNullValue();
                return;
            }
            writer.WriteStartObject();
            writer.WriteString("name", file.Name);
            writer.WriteString("contentType", file.ContentType);
            writer.WriteNumber("size", file.Size);
            if (file.Width > 0) writer.WriteNumber("width", file.Width);
            if (file.Height > 0) writer.WriteNumber("height", file.Height);
            writer.WriteEndObject();
        }
    }

    /// <summary>An id, and null for the empty one, which names nothing.</summary>
    sealed class IdJson : JsonConverter<Guid> {
        public override Guid Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => throw new NotSupportedException();
        public override void Write(Utf8JsonWriter writer, Guid id, JsonSerializerOptions options) {
            if (id == Guid.Empty) writer.WriteNullValue();
            else writer.WriteStringValue(id);
        }
        public override void WriteAsPropertyName(Utf8JsonWriter writer, Guid id, JsonSerializerOptions options) => writer.WritePropertyName(id.ToString());
    }

    /// <summary>The value as JSON; null where it is longer than the most given, which ends the reading of it.</summary>
    public static JsonElement? Write(object? value, int mostChars, CancellationToken cancellation) {
        using var stream = new Bounded(mostChars * 2L, cancellation); // in bytes, and a letter may take more than one
        try {
            JsonSerializer.Serialize(stream, value, options);
        } catch (Exception) when (stream.IsFull) {
            return null;
        }
        using var document = JsonDocument.Parse(stream.Written);
        return document.RootElement.Clone();
    }

    sealed class Bounded(long most, CancellationToken cancellation) : Stream {
        readonly MemoryStream _to = new();
        public bool IsFull { get; private set; }
        public ReadOnlyMemory<byte> Written => _to.GetBuffer().AsMemory(0, (int)_to.Length);
        public override void Write(ReadOnlySpan<byte> bytes) {
            cancellation.ThrowIfCancellationRequested();
            if (_to.Length + bytes.Length > most) {
                IsFull = true;
                throw new IOException("Too long. ");
            }
            _to.Write(bytes);
        }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Flush() { }
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _to.Length;
        public override long Position { get => _to.Length; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
