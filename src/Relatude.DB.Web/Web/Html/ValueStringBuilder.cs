using System.Buffers;

namespace Relatude.DB.Web.Html;

/// <summary>
/// A grow-as-you-go character buffer that starts on the stack and moves to the array pool only
/// when it has to. Used by <see cref="HtmlRewriter"/>, where the common case is "copy the document
/// through with a few attributes changed" - a <c>StringBuilder</c> would allocate a chunk list and
/// then a second full copy on <c>ToString</c>.
/// <para>
/// It is a <c>ref struct</c> so it cannot outlive its stack frame or be captured, which is what
/// makes the pooled buffer safe to return in <see cref="Dispose"/>. Always use it with
/// <c>using</c>; forgetting only loses the buffer back to the GC, it does not corrupt anything.
/// </para>
/// </summary>
internal ref struct ValueStringBuilder {
    char[]? _rented;
    Span<char> _buffer;
    int _length;

    public ValueStringBuilder(Span<char> initialBuffer) {
        _rented = null;
        _buffer = initialBuffer;
        _length = 0;
    }

    public readonly int Length => _length;

    public void Append(scoped ReadOnlySpan<char> value) {
        if (value.Length > _buffer.Length - _length) Grow(value.Length);
        value.CopyTo(_buffer[_length..]);
        _length += value.Length;
    }

    public void Append(char value) {
        if (_length == _buffer.Length) Grow(1);
        _buffer[_length++] = value;
    }

    void Grow(int additional) {
        // Double, or take exactly what is needed when that is larger - a single Append of a huge
        // body should not need several rounds of copying.
        var wanted = Math.Max(_length + additional, _buffer.Length * 2);
        var next = ArrayPool<char>.Shared.Rent(wanted);
        _buffer[.._length].CopyTo(next);
        var previous = _rented;
        _buffer = _rented = next;
        if (previous != null) ArrayPool<char>.Shared.Return(previous);
    }

    public override readonly string ToString() => new(_buffer[.._length]);

    public void Dispose() {
        var rented = _rented;
        this = default;
        if (rented != null) ArrayPool<char>.Shared.Return(rented);
    }
}
