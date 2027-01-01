using Anonymizer.Notifications.Domain.Emails;
using Anonymizer.Notifications.Infrastructure.DependencyInjection;
using Anonymizer.Notifications.Infrastructure.Persistence;
using Anonymizer.Notifications.Infrastructure.Workers;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Anonymizer.Integration.Tests.Notifications;

/// <summary>
/// Проверяет запуск и остановку очистки на изолированной почтовой очереди.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EmailCleanupWorkerTests : IClassFixture<PostgresDatabaseFixture>
{
    /// <summary>
    /// База данных для проверки повторного запуска после ошибки.
    /// </summary>
    private readonly PostgresDatabaseFixture _fixture;

    /// <summary>
    /// Принимает контейнер PostgreSQL для тестов службы.
    /// </summary>
    /// <param name="fixture">Изолированное хранилище.</param>
    public EmailCleanupWorkerTests(PostgresDatabaseFixture fixture)
    {
        // Используем только базу тестового контейнера.
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    /// <summary>
    /// Без явного включения очистки хост не запускает удаление.
    /// </summary>
    [Fact]
    public void AddEmailCleanupWorker_DefaultOptions_DoesNotStartCleanup()
    {
        // Одна регистрация почтового модуля не разрешает удалять письма.
        var services = new ServiceCollection();
        services.AddNotificationsModule(_fixture.ConnectionString);
        services.AddEmailCleanupWorker(new EmailCleanupOptions());

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Empty(provider.GetServices<IHostedService>().OfType<EmailCleanupWorker>());
    }

    /// <summary>
    /// Ошибки сроков и размера пачки обнаруживаются до первого удаления.
    /// </summary>
    /// <param name="sent">Срок хранения отправленных писем.</param>
    /// <param name="failed">Срок хранения отказов.</param>
    /// <param name="interval">Часы между запусками.</param>
    /// <param name="size">Число строк в пачке.</param>
    [Theory]
    [InlineData(0, 30, 1, 500)]
    [InlineData(36501, 30, 1, 500)]
    [InlineData(7, -1, 1, 500)]
    [InlineData(7, 36501, 1, 500)]
    [InlineData(7, 30, 0, 500)]
    [InlineData(7, 30, 1194, 500)]
    [InlineData(7, 30, 1, 0)]
    [InlineData(7, 30, 1, int.MaxValue)]
    public void AddEmailCleanupWorker_InvalidOptions_RejectsConfiguration(
        int sent,
        int failed,
        int interval,
        int size)
    {
        // Проверка параметров не требует подключения к базе.
        var services = new ServiceCollection();
        var options = new EmailCleanupOptions
        {
            Enabled = true,
            SentRetentionDays = sent,
            FailedRetentionDays = failed,
            IntervalHours = interval,
            BatchSize = size
        };

        Assert.Throws<ArgumentOutOfRangeException>(() => services.AddEmailCleanupWorker(options));
    }

    /// <summary>
    /// После ошибки первого запуска служба продолжает очистку по расписанию с отдельными лимитами.
    /// </summary>
    /// <returns>Задача проверки фонового цикла.</returns>
    [Fact]
    public async Task ExecuteAsync_AfterFailure_ResumesAndLimitsEachStatus()
    {
        // До применения миграций первый запрос должен завершиться ошибкой.
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        CancellationToken token = limit.Token;
        var timeProvider = new TestClock();
        using var logs = new RecordingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(logs));
        services.AddSingleton<TimeProvider>(timeProvider);
        services.AddNotificationsModule(_fixture.ConnectionString);
        services.AddEmailCleanupWorker(new EmailCleanupOptions { Enabled = true, BatchSize = 1 });

        await using ServiceProvider provider = services.BuildServiceProvider();
        EmailCleanupWorker worker = Assert.Single(provider.GetServices<IHostedService>().OfType<EmailCleanupWorker>());
        await worker.StartAsync(token);

        try
        {
            await WaitForLogAsync(
                logs,
                "EmailCleanupFailed",
                token);
            RecordingLoggerProvider.RecordedLogEntry failure = Assert.Single(
                logs.Entries,
                entry => entry.EventId.Name == "EmailCleanupFailed");

            Assert.Null(failure.ExceptionText);
            Assert.Equal(LogLevel.Error, failure.Level);

            // Для каждого статуса одиннадцать старых писем и одно на самой границе срока.
            await using AsyncServiceScope scope = provider.CreateAsyncScope();
            NotificationsDbContext dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
            await dbContext.Database.MigrateAsync(token);
            DateTimeOffset now = timeProvider.GetUtcNow();

            for (int day = 0; day <= 11; day++)
            {
                AddCompletedPair(
                    dbContext,
                    now.AddDays(-day));
            }

            await dbContext.SaveChangesAsync(token);
            Action tick = await timeProvider.Tick.Task.WaitAsync(token);

            Assert.Equal(TimeSpan.FromHours(1), timeProvider.Interval);

            tick();
            await WaitForLogAsync(
                logs,
                "EmailCleanupCompleted",
                token);

            // Десять пачек отправленных писем не расходуют лимит окончательных отказов.
            List<EmailMessage> remaining = await dbContext.EmailMessages.AsNoTracking().ToListAsync(token);

            Assert.Equal(4, remaining.Count);
            Assert.Contains(
                remaining,
                mail =>
                mail.Status == EmailMessageStatus.Sent && mail.CompletedAtUtc == now.AddDays(-7));
            Assert.Contains(
                remaining,
                mail =>
                mail.Status == EmailMessageStatus.Sent && mail.CompletedAtUtc == now.AddDays(-8));

            Assert.Contains(
                remaining,
                mail =>
                mail.Status == EmailMessageStatus.Failed && mail.CompletedAtUtc == now.AddDays(-30));
            Assert.Contains(
                remaining,
                mail =>
                mail.Status == EmailMessageStatus.Failed && mail.CompletedAtUtc == now.AddDays(-31));
        }
        finally
        {
            await worker.StopAsync(token);
        }

        Assert.Single(logs.Entries, entry => entry.EventId.Name == "EmailCleanupFailed");
    }

    /// <summary>
    /// Подготавливает пару писем с разными сроками хранения.
    /// </summary>
    /// <param name="dbContext">Контекст очереди.</param>
    /// <param name="day">День истечения срока хранения.</param>
    private static void AddCompletedPair(
        NotificationsDbContext dbContext,
        DateTimeOffset day)
    {
        // Оба письма созданы заведомо раньше завершения.
        var sent = EmailMessage.ScheduleAction(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch);
        var failed = EmailMessage.ScheduleAction(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            DateTimeOffset.UnixEpoch);

        Assert.Same(sent, sent.MarkAsSent(day.AddDays(-7)).Value);
        Assert.Same(
            failed,
            failed.RegisterFailure(
                day.AddDays(-30),
                null).Value);

        dbContext.EmailMessages.AddRange(
            sent,
            failed);
    }

    /// <summary>
    /// Ожидает записи о завершении прохода в пределах общего срока проверки.
    /// </summary>
    /// <param name="logs">Журнал службы.</param>
    /// <param name="name">Имя ожидаемого события.</param>
    /// <param name="token">Ограничение времени ожидания.</param>
    /// <returns>Задача ожидания записи.</returns>
    private static async Task WaitForLogAsync(
        RecordingLoggerProvider logs,
        string name,
        CancellationToken token)
    {
        // Синхронизируемся с фактическим результатом фоновой операции.
        while (!logs.Entries.Any(entry => entry.EventId.Name == name))
        {
            await Task.Delay(
                TimeSpan.FromMilliseconds(20),
                token);
        }
    }

    /// <summary>
    /// Управляет моментом очередного запуска без ожидания целого часа.
    /// </summary>
    private sealed class TestClock : TimeProvider
    {
        /// <summary>
        /// Сигнал следующего периода после создания таймера.
        /// </summary>
        internal TaskCompletionSource<Action> Tick { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Интервал, запрошенный службой.
        /// </summary>
        internal TimeSpan Interval { get; private set; }

        /// <summary>
        /// Фиксирует время для проверки обеих границ хранения.
        /// </summary>
        /// <returns>Время начала прохода.</returns>
        public override DateTimeOffset GetUtcNow()
        {
            // До выбранного момента обе категории писем уже существуют.
            return DateTimeOffset.UnixEpoch.AddDays(100);
        }

        /// <summary>
        /// Передаёт управление периодическим таймером тесту.
        /// </summary>
        /// <param name="callback">Уведомление о наступлении срока.</param>
        /// <param name="state">Данные таймера.</param>
        /// <param name="dueTime">Время первого сигнала.</param>
        /// <param name="period">Интервал запуска.</param>
        /// <returns>Таймер без автоматического срабатывания.</returns>
        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
        {
            // Сигнал подаём вручную после создания схемы и подготовки писем.
            Interval = period;
            Tick.SetResult(() => callback(state));

            return base.CreateTimer(
                callback,
                state,
                Timeout.InfiniteTimeSpan,
                Timeout.InfiniteTimeSpan);
        }
    }
}
