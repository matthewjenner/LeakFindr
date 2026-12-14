using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace LeakFindr.Core.Secrets;

/// <summary>
/// The one way a secret is held in memory: for as short as possible, in a buffer that Dispose zeroes.
/// Always <c>using</c>; never a field, a static or a cache.
/// </summary>
/// <remarks>
/// The buffer is pinned, so the garbage collector cannot leave copies behind when it compacts the heap.
/// Nothing here returns a string. Where an API forces one (an HTTP header), the caller builds it from
/// <see cref="Span"/> in the smallest possible scope and says so in a comment: strings cannot be zeroed.
/// </remarks>
[DebuggerDisplay("{ToString(),nq}")]
public sealed class SecretBytes : IDisposable
{
    public const string Mask = "<secret>";

    private readonly byte[] _buffer;
    private bool _disposed;

    private SecretBytes(int length) => _buffer = GC.AllocateArray<byte>(length, pinned: true);

    public int Length => _buffer.Length;

    /// <summary>The secret itself. Do not copy it anywhere that outlives this object.</summary>
    public ReadOnlySpan<byte> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _buffer;
        }
    }

    /// <summary>Copies a secret in. The caller still owns the source, and zeroes it.</summary>
    public static SecretBytes CopyFrom(ReadOnlySpan<byte> source)
    {
        var secret = new SecretBytes(source.Length);
        source.CopyTo(secret._buffer);
        return secret;
    }

    /// <summary>Takes typed characters as UTF-8 and zeroes them, also when this throws.</summary>
    public static SecretBytes TakeFrom(Span<char> source)
    {
        try
        {
            var secret = new SecretBytes(Encoding.UTF8.GetByteCount(source));
            Encoding.UTF8.GetBytes(source, secret._buffer);
            return secret;
        }
        finally
        {
            source.Clear();
        }
    }

    /// <summary>A new random key, made directly in the protected buffer.</summary>
    public static SecretBytes Random(int length)
    {
        var secret = new SecretBytes(length);
        RandomNumberGenerator.Fill(secret._buffer);
        return secret;
    }

    public override string ToString() => Mask;

    public void Dispose()
    {
        CryptographicOperations.ZeroMemory(_buffer);
        _disposed = true;
    }
}
