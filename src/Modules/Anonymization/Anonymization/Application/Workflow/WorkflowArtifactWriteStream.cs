using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Записывает выходной файл небольшими зашифрованными блоками в приватный артефакт.
/// </summary>
internal sealed class WorkflowArtifactWriteStream : Stream
{
    private readonly IWorkflowArtifactStore _store;
    private readonly Guid _ownerId;
    private readonly Guid _artifactId;
    private readonly byte[] _buffer = new byte[WorkflowArtifact.ChunkSize];
    private int _buffered;
    private int _index;
    private long _position;
    private bool _disposed;
    private bool _completed;

    internal WorkflowArtifactWriteStream(
        IWorkflowArtifactStore store,
        Guid ownerId,
        Guid artifactId)
    {
        ArgumentNullException.ThrowIfNull(store);

        _store = store;
        _ownerId = ownerId;
        _artifactId = artifactId;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => !_disposed && !_completed;
    public override long Length => _position;

    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_completed || buffer.Length > WorkflowArtifact.MaximumLength - _position)
        {
            throw new IOException("Недопустимый размер выходного артефакта.");
        }

        while (!buffer.IsEmpty)
        {
            int count = Math.Min(buffer.Length, _buffer.Length - _buffered);

            buffer[..count].CopyTo(_buffer.AsSpan(_buffered));
            _buffered += count;
            _position += count;
            buffer = buffer[count..];

            if (_buffered == _buffer.Length)
            {
                AppendAsync(CancellationToken.None).GetAwaiter().GetResult();
            }
        }
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_completed || buffer.Length > WorkflowArtifact.MaximumLength - _position)
        {
            throw new IOException("Недопустимый размер выходного артефакта.");
        }

        while (!buffer.IsEmpty)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int count = Math.Min(
                buffer.Length,
                _buffer.Length - _buffered);

            buffer.Span[..count].CopyTo(_buffer.AsSpan(_buffered));
            _buffered += count;
            _position += count;
            buffer = buffer[count..];

            if (_buffered == _buffer.Length)
            {
                await AppendAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Сохраняет последний неполный блок и фиксирует неизменяемый артефакт.
    /// </summary>
    internal async Task<Result<WorkflowArtifact, OperationError>> CompleteAsync(
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_buffered > 0)
        {
            await AppendAsync(cancellationToken).ConfigureAwait(false);
        }

        Result<WorkflowArtifact, OperationError> result = await _store.CompleteAsync(
            _ownerId,
            _artifactId,
            cancellationToken).ConfigureAwait(false);

        _completed = result.Value is WorkflowArtifact;

        return result;
    }

    private async Task AppendAsync(CancellationToken cancellationToken)
    {
        byte[] chunk = _buffer.AsSpan(0, _buffered).ToArray();

        try
        {
            Result<WorkflowArtifact, OperationError> result = await _store.AppendAsync(
                _ownerId,
                _artifactId,
                _index,
                chunk,
                cancellationToken).ConfigureAwait(false);

            if (result.Value is OperationError)
            {
                throw new IOException("Не удалось сохранить порцию выходного артефакта.");
            }

            _index++;
            _buffered = 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(chunk);
            CryptographicOperations.ZeroMemory(_buffer);
        }
    }

    public override void Flush() { }

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.CompletedTask;
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CryptographicOperations.ZeroMemory(_buffer);
            _disposed = true;
        }

        base.Dispose(disposing);
    }
}
