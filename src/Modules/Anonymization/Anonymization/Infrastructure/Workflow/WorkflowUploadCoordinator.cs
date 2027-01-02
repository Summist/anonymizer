namespace Anonymizer.Anonymization.Infrastructure.Workflow;

/// <summary>
/// Последовательно выполняет конфликтующие операции владельца или артефакта в процессе хоста.
/// </summary>
public sealed class WorkflowUploadCoordinator : IDisposable
{
    private bool _disposed;
    private readonly Lock _sync = new();
    private readonly Dictionary<(Guid Owner, Guid? Artifact), Entry> _entries = [];

    /// <summary>
    /// Занимает ключ до освобождения возвращённого разрешения.
    /// </summary>
    /// <param name="ownerId">Владелец операции.</param>
    /// <param name="artifactId">Идентификатор файла. Для общей операции владельца передаётся <see langword="null"/>.</param>
    /// <param name="token">Токен отмены ожидания.</param>
    /// <returns>Разрешение, которое следует освободить после завершения операции.</returns>
    public async ValueTask<IDisposable> AcquireAsync(
        Guid ownerId,
        Guid? artifactId,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        // Считаем и ожидающих, чтобы ключ не исчез между поиском и захватом семафора.
        (Guid Owner, Guid? Artifact) key = (ownerId, artifactId);
        Entry entry;

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_entries.TryGetValue(key, out Entry? existing))
            {
                existing = new Entry();
                _entries.Add(key, existing);
            }

            entry = existing;
            entry.Users++;
        }

        try
        {
            await entry.Gate.WaitAsync(token).ConfigureAwait(false);
        }
        catch
        {
            Release(key, entry, acquired: false);
            throw;
        }

        return new Lease(() => Release(key, entry, acquired: true));
    }

    /// <summary>
    /// Удаляет семафор после ухода последнего участника.
    /// </summary>
    private void Release((Guid Owner, Guid? Artifact) key, Entry entry, bool acquired)
    {
        // Отменённый ожидающий освобождает только ссылку на запись.
        if (acquired)
        {
            entry.Gate.Release();
        }

        lock (_sync)
        {
            if (--entry.Users == 0)
            {
                _entries.Remove(key);
                entry.Gate.Dispose();
            }
        }
    }

    /// <summary>
    /// Прекращает приём запросов, сохраняя разрешения уже начатых операций.
    /// </summary>
    public void Dispose()
    {
        // Владельцы разрешений сами освободят семафоры при завершении.
        lock (_sync)
        {
            _disposed = true;
        }
    }

    /// <summary>
    /// Учитывает активного исполнителя и ожидающих один и тот же ключ.
    /// </summary>
    private sealed class Entry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public int Users { get; set; }
    }

    /// <summary>
    /// Гарантирует однократное освобождение ключа.
    /// </summary>
    private sealed class Lease(Action release) : IDisposable
    {
        private Action? _release = release;

        /// <summary>
        /// Возвращает разрешение, если оно ещё принадлежит вызывающему.
        /// </summary>
        public void Dispose()
        {
            // Повторное освобождение не должно пропустить двух писателей.
            Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}
