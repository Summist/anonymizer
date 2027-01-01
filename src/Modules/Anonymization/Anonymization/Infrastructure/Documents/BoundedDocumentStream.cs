namespace Anonymizer.Anonymization.Infrastructure.Documents;

/// <summary>
/// Считает фактические прочитанные или записанные байты, оставляя исходный поток владельцу.
/// </summary>
internal sealed class BoundedDocumentStream : Stream
{
    private readonly Stream _inner;
    private readonly long _limit;
    private readonly bool _writing;

    internal BoundedDocumentStream(
        Stream inner,
        long limit,
        bool writing)
    {
        _inner = inner;
        _limit = limit;
        _writing = writing;
    }

    internal long Count { get; private set; }

    public override bool CanRead => !_writing && _inner.CanRead;
    public override bool CanSeek => false;
    public override bool CanWrite => _writing && _inner.CanWrite;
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
        int read = _inner.Read(buffer);

        Increase(read);

        return read;
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        int read = await _inner.ReadAsync(
            buffer,
            cancellationToken).ConfigureAwait(false);

        Increase(read);

        return read;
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

    public override void Write(
        byte[] buffer,
        int offset,
        int count)
    {
        Write(buffer.AsSpan(offset, count));
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        Increase(buffer.Length);

        _inner.Write(buffer);
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        Increase(buffer.Length);

        await _inner.WriteAsync(
            buffer,
            cancellationToken).ConfigureAwait(false);
    }

    public override Task WriteAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        return WriteAsync(
            buffer.AsMemory(
                offset,
                count),
            cancellationToken).AsTask();
    }

    public override void Flush() => _inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        return _inner.FlushAsync(cancellationToken);
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    private void Increase(int count)
    {
        if (count < 0 || count > _limit - Count)
        {
            throw new InvalidDataException("Превышен допустимый объём потока документа.");
        }

        Count += count;
    }
}
