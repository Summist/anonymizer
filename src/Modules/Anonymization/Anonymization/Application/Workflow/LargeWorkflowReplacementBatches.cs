using System.Runtime.CompilerServices;

using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Workflow;

/// <summary>
/// Сохраняет небольшие порции замен текущей аренды и последовательно читает их при записи документа.
/// </summary>
internal sealed class LargeWorkflowReplacementBatches : IDisposable
{
    private readonly IWorkflowBatchStore _store;
    private readonly WorkflowMarkerScope _scope;
    private readonly WorkflowStagedBatchWriter<DocumentReplacement> _writer;

    private bool _completed;

    internal LargeWorkflowReplacementBatches(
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
    internal long Count => _writer.Count;

    /// <summary>
    /// Дописывает замену в ограниченную порцию общей записи рабочего поколения.
    /// </summary>
    internal Task<OperationError?> AppendAsync(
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
    internal async Task<OperationError?> FlushAsync(CancellationToken token)
    {
        OperationError? error = await _writer.FlushAsync(token).ConfigureAwait(false);

        _completed = error is null;

        return error;
    }

    /// <summary>
    /// Возвращает последовательность сохранённых замен только актуальной рабочей аренды.
    /// </summary>
    internal async IAsyncEnumerable<DocumentReplacement> ReadAsync(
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
