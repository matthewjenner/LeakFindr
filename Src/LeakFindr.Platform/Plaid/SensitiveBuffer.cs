using System.Buffers;
using System.Security.Cryptography;

namespace LeakFindr.Platform.Plaid;

/// <summary>
/// A growing byte buffer for requests and responses that hold secrets or bank data. Pinned, and zeroed when it grows
/// and when disposed, unlike the framework's own.
/// </summary>
/// <remarks>HttpClient and TLS keep short-lived buffers of their own that cannot be reached from here.</remarks>
internal sealed class SensitiveBuffer : IBufferWriter<byte>, IDisposable
{
    /// <summary>Far above any real answer (a page holds at most 500 transactions).</summary>
    private const int MaxLength = 32 * 1024 * 1024;

    private byte[] _bytes = GC.AllocateArray<byte>(16 * 1024, pinned: true);
    private int _length;

    public ReadOnlyMemory<byte> Written => _bytes.AsMemory(0, _length);

    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _bytes.Length - _length);
        _length += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        EnsureFree(sizeHint);
        return _bytes.AsMemory(_length);
    }

    public Span<byte> GetSpan(int sizeHint = 0) => GetMemory(sizeHint).Span;

    public async Task ReadFromAsync(Stream source, CancellationToken stop)
    {
        int read;
        while ((read = await source.ReadAsync(GetMemory(1), stop)) > 0)
            Advance(read);
    }

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_bytes);
        _length = 0;
    }

    private void EnsureFree(int wanted)
    {
        int needed = _length + Math.Max(1, wanted);
        if (needed <= _bytes.Length)
            return;
        if (needed > MaxLength)
            throw new InvalidDataException("The message is too large.");
        byte[] larger = GC.AllocateArray<byte>(Math.Min(MaxLength, Math.Max(needed, _bytes.Length * 2)), pinned: true);
        Written.Span.CopyTo(larger);
        CryptographicOperations.ZeroMemory(_bytes);
        _bytes = larger;
    }
}
