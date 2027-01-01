using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace Anonymizer.Integration.Tests;

/// <summary>
/// Запоминает сообщения логгера, чтобы тесты могли проверить отсутствие секретов и стектрейсов.
/// </summary>
internal sealed class RecordingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<RecordedLogEntry> _entries = new ConcurrentQueue<RecordedLogEntry>();

    /// <summary>
    /// Возвращает накопленные записи логов в порядке поступления.
    /// </summary>
    public IReadOnlyCollection<RecordedLogEntry> Entries => _entries.ToArray();

    /// <summary>
    /// Создаёт логгер, который записывает сообщения в этот провайдер.
    /// </summary>
    /// <param name="categoryName">Имя категории логгера.</param>
    /// <returns>Логгер, сохраняющий записи в общую очередь провайдера.</returns>
    public ILogger CreateLogger(string categoryName)
    {
        // Каждая категория получает отдельный лёгкий логгер, пишущий в общую потокобезопасную очередь.
        return new RecordingLogger(
            categoryName,
            _entries);
    }

    /// <summary>
    /// Освобождает провайдер; накопленные записи сохраняются до конца теста.
    /// </summary>
    public void Dispose()
    {
        // Очередь записей нужна тесту и после остановки хоста, поэтому освобождать нечего.
    }

    /// <summary>
    /// Одна перехваченная запись лога.
    /// </summary>
    /// <param name="Category">Категория логгера.</param>
    /// <param name="Level">Уровень записи.</param>
    /// <param name="EventId">Идентификатор события.</param>
    /// <param name="Message">Отформатированное сообщение.</param>
    /// <param name="ExceptionText">Полный текст исключения, если оно было передано в логгер.</param>
    internal sealed record RecordedLogEntry(
        string Category,
        LogLevel Level,
        EventId EventId,
        string Message,
        string? ExceptionText);

    /// <summary>
    /// Логгер, который форматирует запись и складывает её в очередь провайдера.
    /// </summary>
    private sealed class RecordingLogger : ILogger
    {
        private readonly string _categoryName;
        private readonly ConcurrentQueue<RecordedLogEntry> _entries;

        /// <summary>
        /// Создаёт логгер для указанной категории и очереди записей.
        /// </summary>
        /// <param name="categoryName">Имя категории логгера.</param>
        /// <param name="entries">Очередь, в которую сохраняются записи.</param>
        public RecordingLogger(
            string categoryName,
            ConcurrentQueue<RecordedLogEntry> entries)
        {
            // Сохраняем категорию и очередь, чтобы различать записи разных компонентов.
            _categoryName = categoryName;
            _entries = entries;
        }

        /// <summary>
        /// Сообщает, что логгер принимает записи любого уровня.
        /// </summary>
        /// <param name="logLevel">Проверяемый уровень.</param>
        /// <returns>Всегда <see langword="true"/>.</returns>
        public bool IsEnabled(LogLevel logLevel)
        {
            // Перехватываем все уровни, чтобы тест видел и предупреждения, и случайные подробные записи.
            return true;
        }

        /// <summary>
        /// Форматирует запись и сохраняет её вместе с категорией и возможным исключением.
        /// </summary>
        /// <typeparam name="TState">Тип состояния записи.</typeparam>
        /// <param name="logLevel">Уровень записи.</param>
        /// <param name="eventId">Идентификатор события.</param>
        /// <param name="state">Состояние записи.</param>
        /// <param name="exception">Исключение, переданное в логгер, или <see langword="null"/>.</param>
        /// <param name="formatter">Функция форматирования состояния в строку.</param>
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            // Проверяем аргумент и форматируем состояние так же, как это делает стандартный логгер.
            ArgumentNullException.ThrowIfNull(formatter);

            string message = formatter(
                state,
                exception);

            // Полный текст исключения сохраняем отдельно: именно его не должно быть в логах готовности.
            _entries.Enqueue(new RecordedLogEntry(
                _categoryName,
                logLevel,
                eventId,
                message,
                exception?.ToString()));
        }

        /// <summary>
        /// Начинает область логирования; перехватчик области не поддерживает.
        /// </summary>
        /// <typeparam name="TState">Тип состояния области.</typeparam>
        /// <param name="state">Состояние области.</param>
        /// <returns>Всегда <see langword="null"/>.</returns>
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            // Области логирования для проверки сообщений не нужны.
            return null;
        }
    }
}
