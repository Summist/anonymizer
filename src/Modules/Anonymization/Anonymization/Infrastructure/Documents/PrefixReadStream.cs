namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Возвращает прочитанный при определении кодировки префикс перед остальным потоком.
/// </summary>
internal sealed class PrefixReadStream : Stream
{
    private readonly Stream _inner;
    private readonly ReadOnlyMemory<byte> _prefix;
    private int _position;

    internal PrefixReadStream(
        Stream inner,
        ReadOnlyMemory<byte> prefix)
    {
        _inner = inner;
        _prefix = prefix;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(
        byte[] buffer,
        int offset,
        int count)
    {
        return Read(buffer.AsSpan(offset, count));
    }

    public override int Read(Span<byte> buffer)
    {
        if (_position == _prefix.Length)
        {
            return _inner.Read(buffer);
        }

        return CopyPrefix(buffer);
    }

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_position == _prefix.Length)
        {
            return _inner.ReadAsync(
                buffer,
                cancellationToken);
        }

        return ValueTask.FromResult(CopyPrefix(buffer.Span));
    }

    public override Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        return ReadAsync(
            buffer.AsMemory(
                offset,
                count),
            cancellationToken).AsTask();
    }

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private int CopyPrefix(Span<byte> buffer)
    {
        int count = Math.Min(
            buffer.Length,
            _prefix.Length - _position);

        _prefix.Span.Slice(
            _position,
            count).CopyTo(buffer);

        _position += count;

        return count;
    }
}
