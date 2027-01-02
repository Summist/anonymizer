using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Infrastructure.Workflow;

/// <summary>
/// Записывает выходной файл небольшими зашифрованными блоками в приватный артефакт.
/// </summary>
public sealed class WorkflowArtifactWriteStream : Stream, IWorkflowArtifactWriteSession
{
    /// <summary>
    /// Хранилище приватных артефактов.
    /// </summary>
    private readonly IWorkflowArtifactStore _store;

    /// <summary>
    /// Идентификатор владельца задания.
    /// </summary>
    private readonly Guid _ownerId;

    /// <summary>
    /// Идентификатор приватного артефакта.
    /// </summary>
    private readonly Guid _artifactId;

    /// <summary>
    /// Буфер одного блока выходного артефакта.
    /// </summary>
    private readonly byte[] _buffer = new byte[WorkflowArtifact.ChunkSize];

    /// <summary>
    /// Число заполненных байтов буфера.
    /// </summary>
    private int _buffered;

    /// <summary>
    /// Индекс следующего блока.
    /// </summary>
    private int _index;

    /// <summary>
    /// Число принятых потоком байтов.
    /// </summary>
    private long _position;

    /// <summary>
    /// Признак освобождения потока.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Признак успешного завершения артефакта.
    /// </summary>
    private bool _completed;

    /// <summary>
    /// Создаёт последовательный поток для записи выходного артефакта.
    /// </summary>
    /// <param name="store">Хранилище приватных артефактов.</param>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="artifactId">Идентификатор приватного артефакта.</param>
    public WorkflowArtifactWriteStream(
        IWorkflowArtifactStore store,
        Guid ownerId,
        Guid artifactId)
    {
        ArgumentNullException.ThrowIfNull(store);

        _store = store;
        _ownerId = ownerId;
        _artifactId = artifactId;
    }

    /// <summary>
    /// Возвращает текущий поток последовательной записи артефакта.
    /// </summary>
    public Stream Stream => this;

    /// <summary>
    /// Показывает, что чтение из выходного потока недоступно.
    /// </summary>
    public override bool CanRead => false;

    /// <summary>
    /// Показывает, что произвольное позиционирование не поддерживается.
    /// </summary>
    public override bool CanSeek => false;

    /// <summary>
    /// Показывает возможность продолжать запись.
    /// </summary>
    public override bool CanWrite => !_disposed && !_completed;

    /// <summary>
    /// Возвращает число принятых потоком байтов.
    /// </summary>
    public override long Length => _position;

    /// <summary>
    /// Возвращает текущую позицию последовательной записи; изменение позиции не поддерживается.
    /// </summary>
    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    /// <summary>
    /// Синхронно принимает байты и сохраняет заполненные блоки.
    /// </summary>
    /// <param name="buffer">Байты для записи.</param>
    /// <param name="offset">Начальное смещение в байтах.</param>
    /// <param name="count">Число записываемых байтов.</param>
    /// <remarks>
    /// Последний неполный блок остаётся в памяти до завершения артефакта.
    /// </remarks>
    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    /// <summary>
    /// Синхронно принимает байты и сохраняет заполненные блоки.
    /// </summary>
    /// <param name="buffer">Байты для записи.</param>
    /// <remarks>
    /// Последний неполный блок остаётся в памяти до завершения артефакта.
    /// </remarks>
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

    /// <summary>
    /// Асинхронно принимает байты и сохраняет заполненные блоки.
    /// </summary>
    /// <param name="buffer">Байты для записи.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача завершения записи принятых байтов.</returns>
    /// <remarks>
    /// Последний неполный блок остаётся в памяти до завершения артефакта.
    /// </remarks>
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
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Завершённый артефакт либо ожидаемая ошибка хранилища.</returns>
    public async Task<Result<WorkflowArtifact, OperationError>> CompleteAsync(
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

    /// <summary>
    /// Сохраняет текущую заполненную часть буфера как очередной блок.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача сохранения блока.</returns>
    /// <remarks>
    /// Использованные массивы очищаются, включая случай отказа.
    /// </remarks>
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

    /// <summary>
    /// Выполняет сбрасывание без публикации неполного блока.
    /// </summary>
    /// <remarks>
    /// Неполный блок записывается только при явном завершении.
    /// </remarks>
    public override void Flush() { }

    /// <summary>
    /// Проверяет отмену асинхронного сбрасывания без публикации неполного блока.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Завершённая задача.</returns>
    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return Task.CompletedTask;
    }

    /// <summary>
    /// Отклоняет попытку чтения из выходного потока.
    /// </summary>
    /// <param name="buffer">Буфер чтения.</param>
    /// <param name="offset">Начальное смещение в байтах.</param>
    /// <param name="count">Запрошенное число байтов.</param>
    /// <returns>Метод не возвращает значение, поскольку чтение недоступно.</returns>
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <summary>
    /// Отклоняет попытку произвольного позиционирования.
    /// </summary>
    /// <param name="offset">Запрошенное смещение.</param>
    /// <param name="origin">Начальная точка смещения.</param>
    /// <returns>Метод не возвращает значение, поскольку позиционирование недоступно.</returns>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <summary>
    /// Отклоняет принудительное изменение длины последовательного потока.
    /// </summary>
    /// <param name="value">Запрошенная длина.</param>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <summary>
    /// Освобождает выходной поток и очищает буфер в памяти.
    /// </summary>
    /// <param name="disposing">Признак освобождения управляемых ресурсов.</param>
    /// <remarks>
    /// Освобождение не завершает и не публикует артефакт.
    /// </remarks>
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
