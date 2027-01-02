using System.Runtime.CompilerServices;

using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Сохраняет небольшие порции замен текущей аренды и последовательно читает их при записи документа.
/// </summary>
/// <remarks>
/// Порции принадлежат рабочему поколению и до его публикации используются только текущей арендой. Чтение
/// разрешено после успешного FlushAsync.
/// </remarks>
public sealed class LargeWorkflowReplacementBatches : IDisposable
{
    /// <summary>
    /// Хранилище зашифрованных порций замен, доступных по действующей аренде.
    /// </summary>
    private readonly IWorkflowBatchStore _store;
    /// <summary>
    /// Контекст владельца, задания и рабочего поколения для каждой операции.
    /// </summary>
    private readonly WorkflowMarkerScope _scope;
    /// <summary>
    /// Буферизующий писатель ограниченных порций локальных замен.
    /// </summary>
    private readonly WorkflowStagedBatchWriter<DocumentReplacement> _writer;

    /// <summary>
    /// Признак успешного завершения записи всех порций замен.
    /// </summary>
    private bool _completed;

    /// <summary>
    /// Создаёт писатель порций замен для конкретной рабочей аренды.
    /// </summary>
    /// <param name="store">Хранилище порций рабочего задания.</param>
    /// <param name="scope">Контекст владельца, задания и действующей аренды.</param>
    /// <exception cref="ArgumentNullException">Не передано хранилище или контекст рабочей аренды.</exception>
    /// <remarks>
    /// Порции замен сохраняются как данные вида Selections; они не являются опубликованными результатами сами
    /// по себе.
    /// </remarks>
    public LargeWorkflowReplacementBatches(
        IWorkflowBatchStore store,
        WorkflowMarkerScope scope)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(scope);

        _store = store;
        _scope = scope;
        _writer = new WorkflowStagedBatchWriter<DocumentReplacement>(
            store,
            scope.OwnerId,
            scope.JobId,
            scope.LeaseId,
            WorkflowBatchKind.Selections);
    }

    /// <summary>
    /// Количество уже сохранённых и ещё буферизуемых замен.
    /// </summary>
    public long Count => _writer.Count;

    /// <summary>
    /// Дописывает замену в ограниченную порцию общей записи рабочего поколения.
    /// </summary>
    /// <param name="replacement">Локальная замена одного текстового диапазона.</param>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Ошибка записи порции либо null при успешном добавлении.</returns>
    /// <exception cref="ArgumentNullException">Не передана замена.</exception>
    /// <exception cref="InvalidOperationException">Запись замен уже завершена.</exception>
    public Task<OperationError?> AppendAsync(
        DocumentReplacement replacement,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(replacement);

        if (_completed)
        {
            throw new InvalidOperationException("Запись замен завершена.");
        }

        return _writer.AppendItemAsync(
            replacement,
            token);
    }

    /// <summary>
    /// Завершает запись порций без публикации поколения.
    /// </summary>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Ошибка сохранения последней порции либо null после успешно завершённой записи.</returns>
    /// <remarks>
    /// Только успешный результат разрешает последующее чтение всех сохранённых замен.
    /// </remarks>
    public async Task<OperationError?> FlushAsync(CancellationToken token)
    {
        OperationError? error = await _writer.FlushAsync(token).ConfigureAwait(false);

        _completed = error is null;

        return error;
    }

    /// <summary>
    /// Возвращает последовательность сохранённых замен только актуальной рабочей аренды.
    /// </summary>
    /// <param name="token">Токен отмены текущей операции.</param>
    /// <returns>Асинхронная последовательность замен в первоначальном порядке.</returns>
    /// <exception cref="InvalidOperationException">Запись замен ещё не завершена.</exception>
    /// <exception cref="InvalidDataException">Порция, её содержимое, курсор или итоговый счётчик повреждены.</exception>
    /// <remarks>
    /// Проверяет непрерывность порций, их допустимый размер, последовательность курсора и итоговый счётчик.
    /// Запрашивает по одной порции.
    /// </remarks>
    public async IAsyncEnumerable<DocumentReplacement> ReadAsync(
        [EnumeratorCancellation] CancellationToken token)
    {
        if (!_completed)
        {
            throw new InvalidOperationException("Перед чтением необходимо завершить запись замен.");
        }

        long cursor = -1;
        long nextIndex = 0;

        while (true)
        {
            Result<WorkflowBatchPage, OperationError> result = await _store.ReadStagedPageAsync(
                _scope.OwnerId,
                _scope.JobId,
                _scope.LeaseId,
                WorkflowBatchKind.Selections,
                cursor,
                1,
                token).ConfigureAwait(false);

            if (result.Value is OperationError)
            {
                throw new InvalidDataException("Не удалось прочитать порцию замен текущей аренды.");
            }

            var page = (WorkflowBatchPage)result.Value;

            foreach (WorkflowBatch batch in page.Batches)
            {
                DocumentReplacement[] replacements = BatchWorkflowRecords.Deserialize<DocumentReplacement[]>(batch.Payload);

                if (batch.StartIndex != nextIndex ||
                    batch.ItemCount != replacements.Length ||
                    replacements.Length is <= 0 or > BatchWorkflowRecords.MaximumBatchItems)
                {
                    throw new InvalidDataException("Последовательность замен повреждена.");
                }

                foreach (DocumentReplacement replacement in replacements)
                {
                    token.ThrowIfCancellationRequested();

                    nextIndex++;

                    yield return replacement;
                }
            }

            if (page.NextCursor is not long next)
            {
                break;
            }

            if (next <= cursor)
            {
                throw new InvalidDataException("Курсор замен повреждён.");
            }

            cursor = next;
        }

        if (nextIndex != Count)
        {
            throw new InvalidDataException("Число сохранённых замен не совпадает с исходным счётчиком.");
        }
    }

    /// <summary>
    /// Очищает приватный буфер незаписанных замен.
    /// </summary>
    public void Dispose()
    {
        _writer.Dispose();
    }
}
