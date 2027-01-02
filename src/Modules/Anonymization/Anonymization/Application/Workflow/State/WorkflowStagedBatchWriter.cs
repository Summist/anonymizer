using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Формирует непрерывные ограниченные JSON-пакеты текущего рабочего поколения.
/// </summary>
/// <typeparam name="T">Тип сериализуемого элемента.</typeparam>
/// <remarks>
/// Порции не публикуются автоматически; публикацию поколения выполняет вызывающая сторона.
/// </remarks>
public sealed class WorkflowStagedBatchWriter<T> : IDisposable
{
    /// <summary>
    /// Целевой объём пакета; группа одного сегмента может занимать больше до общего предела.
    /// </summary>
    private const int TargetBytes = 512 * 1024;

    /// <summary>
    /// Целевое количество элементов пакета вне крупных групп одного сегмента.
    /// </summary>
    private const int TargetItems = 2048;

    /// <summary>
    /// Хранилище ограниченных пакетов задания.
    /// </summary>
    private readonly IWorkflowBatchStore _store;

    /// <summary>
    /// Идентификатор владельца задания.
    /// </summary>
    private readonly Guid _ownerId;

    /// <summary>
    /// Идентификатор задания.
    /// </summary>
    private readonly Guid _jobId;

    /// <summary>
    /// Идентификатор текущей рабочей аренды.
    /// </summary>
    private readonly Guid _leaseId;

    /// <summary>
    /// Назначение последовательности пакетов.
    /// </summary>
    private readonly WorkflowBatchKind _kind;

    /// <summary>
    /// Буфер сериализованных элементов ещё не записанной порции.
    /// </summary>
    private readonly MemoryStream _pending = new();

    /// <summary>
    /// Количество элементов текущей порции.
    /// </summary>
    private int _pendingCount;

    /// <summary>
    /// Количество элементов уже записанных порций.
    /// </summary>
    private long _persistedCount;

    /// <summary>
    /// Создаёт приёмник независимой последовательности элементов текущей аренды.
    /// </summary>
    /// <param name="store">Хранилище пакетов задания.</param>
    /// <param name="ownerId">Идентификатор авторизованного владельца.</param>
    /// <param name="jobId">Идентификатор задания.</param>
    /// <param name="leaseId">Идентификатор рабочей аренды.</param>
    /// <param name="kind">Назначение последовательности пакетов.</param>
    /// <remarks>
    /// Порции не публикуются автоматически; публикацию поколения выполняет вызывающая сторона.
    /// </remarks>
    public WorkflowStagedBatchWriter(
        IWorkflowBatchStore store,
        Guid ownerId,
        Guid jobId,
        Guid leaseId,
        WorkflowBatchKind kind)
    {
        ArgumentNullException.ThrowIfNull(store);

        _store = store;
        _ownerId = ownerId;
        _jobId = jobId;
        _leaseId = leaseId;
        _kind = kind;
    }

    /// <summary>
    /// Количество элементов, включая ещё не записанную ограниченную порцию.
    /// </summary>
    public long Count => _persistedCount + _pendingCount;

    /// <summary>
    /// Добавляет одиночный элемент непосредственно в текущий пакет.
    /// </summary>
    /// <param name="item">Добавляемый элемент.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Ошибка сохранения или превышения лимита либо null при успехе.</returns>
    public async Task<OperationError?> AppendItemAsync(
        T item,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        byte[] serialized = BatchWorkflowRecords.Serialize(item);

        try
        {
            if (serialized.Length > BatchWorkflowRecords.MaximumBatchBytes - 2)
            {
                return WorkflowErrors.Input("anonymization.segment_too_large");
            }

            if (_pendingCount != 0 &&
                (_pendingCount >= TargetItems ||
                 SerializedLength(
                     _pending,
                     _pendingCount,
                     serialized.Length) > TargetBytes))
            {
                OperationError? error = await FlushAsync(cancellationToken).ConfigureAwait(false);

                if (error is not null)
                {
                    return error;
                }
            }

            AppendBytes(
                _pending,
                _pendingCount,
                serialized);

            _pendingCount++;

            if (_pendingCount >= TargetItems || _pending.Length + 2 >= TargetBytes)
            {
                return await FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(serialized);
        }
    }

    /// <summary>
    /// Добавляет группу одного сегмента; делит её только при превышении жёстких лимитов.
    /// </summary>
    /// <param name="items">Последовательность элементов группы.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Ошибка сохранения или превышения лимита либо null при успехе.</returns>
    public async Task<OperationError?> AppendGroupAsync(
        IEnumerable<T> items,
        CancellationToken cancellationToken)
    {
        using var prepared = new MemoryStream();
        int preparedCount = 0;

        try
        {
            foreach (T item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();

                byte[] serialized = BatchWorkflowRecords.Serialize(item);

                try
                {
                    if (serialized.Length > BatchWorkflowRecords.MaximumBatchBytes - 2)
                    {
                        return WorkflowErrors.Input("anonymization.segment_too_large");
                    }

                    if (preparedCount >= BatchWorkflowRecords.MaximumBatchItems ||
                        SerializedLength(
                            prepared,
                            preparedCount,
                            serialized.Length) > BatchWorkflowRecords.MaximumBatchBytes)
                    {
                        OperationError? error = await AppendPreparedAsync(
                            prepared,
                            preparedCount,
                            cancellationToken).ConfigureAwait(false);

                        if (error is not null)
                        {
                            return error;
                        }

                        ClearStream(prepared);
                        preparedCount = 0;
                    }

                    AppendBytes(
                        prepared,
                        preparedCount,
                        serialized);

                    preparedCount++;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(serialized);
                }
            }

            return await AppendPreparedAsync(
                prepared,
                preparedCount,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ClearStream(prepared);
        }
    }

    /// <summary>
    /// Записывает открытую порцию под текущей арендой без публикации поколения.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Ошибка записи либо null при успехе.</returns>
    public async Task<OperationError?> FlushAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_pendingCount == 0)
        {
            return null;
        }

        int bodyLength = checked((int)_pending.Length);
        byte[] payload = new byte[bodyLength + 2];

        payload[0] = (byte)'[';
        payload[^1] = (byte)']';

        _pending.GetBuffer().AsSpan(
            0,
            bodyLength).CopyTo(payload.AsSpan(1));

        Result<Unit, OperationError> result = await _store.AppendAsync(
            _ownerId,
            _jobId,
            _leaseId,
            _kind,
            _persistedCount,
            _pendingCount,
            payload,
            cancellationToken).ConfigureAwait(false);

        if (result.Value is OperationError error)
        {
            return error;
        }

        _persistedCount += _pendingCount;
        _pendingCount = 0;
        ClearStream(_pending);

        return null;
    }

    /// <summary>
    /// Дописывает целую подготовленную группу, освобождая прежний пакет при необходимости.
    /// </summary>
    /// <param name="prepared">Подготовленный JSON без внешних скобок массива.</param>
    /// <param name="preparedCount">Число элементов подготовленной группы.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Ошибка записи либо null при успехе.</returns>
    private async Task<OperationError?> AppendPreparedAsync(
        MemoryStream prepared,
        int preparedCount,
        CancellationToken cancellationToken)
    {
        if (preparedCount == 0)
        {
            return null;
        }

        int preparedLength = checked((int)prepared.Length);

        if (_pendingCount != 0 &&
            (_pendingCount + preparedCount > TargetItems ||
             SerializedLength(
                 _pending,
                 _pendingCount,
                 preparedLength) > TargetBytes))
        {
            OperationError? error = await FlushAsync(cancellationToken).ConfigureAwait(false);

            if (error is not null)
            {
                return error;
            }
        }

        AppendBytes(
            _pending,
            _pendingCount,
            prepared.GetBuffer().AsSpan(0, preparedLength));

        _pendingCount += preparedCount;

        if (_pendingCount >= TargetItems || _pending.Length + 2 >= TargetBytes)
        {
            return await FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        return null;
    }

    /// <summary>
    /// Вычисляет точный размер JSON-массива с разделителем и внешними скобками.
    /// </summary>
    /// <param name="body">Буфер уже подготовленного JSON.</param>
    /// <param name="itemCount">Число элементов буфера.</param>
    /// <param name="nextLength">Длина добавляемого сериализованного содержимого.</param>
    /// <returns>Точный размер нового JSON-массива в байтах.</returns>
    private static long SerializedLength(
        MemoryStream body,
        int itemCount,
        int nextLength)
    {
        return body.Length + (itemCount == 0 ? 0 : 1) + nextLength + 2;
    }

    /// <summary>
    /// Добавляет сериализованные элементы без повторной сериализации текста.
    /// </summary>
    /// <param name="body">Буфер уже подготовленного JSON.</param>
    /// <param name="itemCount">Число элементов буфера.</param>
    /// <param name="content">Сериализованное содержимое для добавления.</param>
    private static void AppendBytes(
        MemoryStream body,
        int itemCount,
        ReadOnlySpan<byte> content)
    {
        if (itemCount != 0)
        {
            body.WriteByte((byte)',');
        }

        body.Write(content);
    }

    /// <summary>
    /// Освобождает логическое содержимое потока и очищает использованные байты.
    /// </summary>
    /// <param name="stream">Очищаемый буфер.</param>
    private static void ClearStream(MemoryStream stream)
    {
        CryptographicOperations.ZeroMemory(
            stream.GetBuffer().AsSpan(
                0,
                checked((int)stream.Length)));

        stream.SetLength(0);
        stream.Position = 0;
    }

    /// <summary>
    /// Освобождает ограниченный буфер, в том числе при отказе анализа.
    /// </summary>
    public void Dispose()
    {
        ClearStream(_pending);
        _pending.Dispose();
    }
}
