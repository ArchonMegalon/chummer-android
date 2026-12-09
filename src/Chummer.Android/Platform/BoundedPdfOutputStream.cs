namespace Chummer.Android.Platform;

// Does not own the destination. A failed write remains failed even if a native
// stream bridge were to catch an exception; callers must call EnsureComplete.
public sealed class BoundedPdfOutputStream(Stream destination, CancellationToken token) : Stream
{
    private long _written;
    private bool _failed;
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => destination.CanWrite;
    public override long Length => _written;
    public override long Position { get => _written; set => throw new NotSupportedException(); }
    public override void Flush()
    {
        try { EnsureComplete(); destination.Flush(); }
        catch { _failed = true; throw; }
    }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void WriteByte(byte value)
    {
        Span<byte> one = stackalloc byte[1];
        one[0] = value;
        Write(one);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        try
        {
            EnsureComplete();
            if (buffer.Length > CanonicalPdfLimits.OutputBytes - _written)
                throw new InvalidDataException("The PDF exceeds the 16 MiB output limit.");
            while (!buffer.IsEmpty)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(4096, buffer.Length);
                destination.Write(buffer[..count]);
                _written += count;
                buffer = buffer[count..];
            }
        }
        catch { _failed = true; throw; }
    }

    public void EnsureComplete()
    {
        token.ThrowIfCancellationRequested();
        if (_failed) throw new InvalidDataException("The PDF output did not complete.");
    }
}
