namespace Tread.Health;

/// <summary>A forward-only stream over another one. Only reading is meaningful for the wrappers below.</summary>
internal abstract class ReadOnlyWrapper : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
}

/// <summary>Counts the bytes read through it, for the import's progress bar.</summary>
internal sealed class CountingStream(Stream inner, bool ownsInner) : ReadOnlyWrapper
{
    private long bytesRead;

    public long BytesRead => Interlocked.Read(ref bytesRead);

    public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
        Count(await inner.ReadAsync(buffer, ct));

    private int Count(int n)
    {
        Interlocked.Add(ref bytesRead, n);
        return n;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && ownsInner) inner.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Bytes already taken from a stream, put back in front of the rest of it.</summary>
internal sealed class PrefixedStream(byte[] prefix, Stream rest) : ReadOnlyWrapper
{
    private int position;

    public override int Read(Span<byte> buffer)
    {
        if (position < prefix.Length) return TakePrefix(buffer);
        return rest.Read(buffer);
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (position < prefix.Length) return ValueTask.FromResult(TakePrefix(buffer.Span));
        return rest.ReadAsync(buffer, ct);
    }

    private int TakePrefix(Span<byte> buffer)
    {
        var n = Math.Min(buffer.Length, prefix.Length - position);
        prefix.AsSpan(position, n).CopyTo(buffer);
        position += n;
        return n;
    }
}
