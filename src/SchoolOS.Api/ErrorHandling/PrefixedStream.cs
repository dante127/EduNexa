namespace SchoolOS.Api.ErrorHandling;

/// <summary>
/// Read-only stream that replays a small prefix (bytes already consumed for content
/// sniffing) before continuing with the underlying stream. Used for uploads whose
/// source stream cannot seek, so the full file still reaches storage unchanged.
/// The caller keeps ownership of the inner stream.
/// </summary>
internal sealed class PrefixedStream(ReadOnlyMemory<byte> prefix, Stream inner) : Stream
{
    private int _prefixOffset;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var copied = CopyPrefix(buffer.AsSpan(offset, count));
        return copied > 0 ? copied : inner.Read(buffer, offset, count);
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        var copied = CopyPrefix(buffer.Span);
        return copied > 0 ? copied : await inner.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    private int CopyPrefix(Span<byte> destination)
    {
        if (_prefixOffset >= prefix.Length)
        {
            return 0;
        }

        var remaining = prefix.Length - _prefixOffset;
        var count = Math.Min(remaining, destination.Length);
        prefix.Span.Slice(_prefixOffset, count).CopyTo(destination);
        _prefixOffset += count;
        return count;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
