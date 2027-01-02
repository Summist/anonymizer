using System.Security.Cryptography;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Infrastructure.Workflow;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.DataProtection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Workflow;

/// <summary>
/// Проверяет ограниченную запись, изоляцию и чтение зашифрованных артефактов.
/// </summary>
public sealed class FileWorkflowArtifactStoreTests
{
    /// <summary>
    /// Пустой идентификатор не должен приводить к повторному захвату ключа владельца.
    /// </summary>
    [Fact]
    public async Task Artifact_EmptyId_CannotBlockOwnerQuota()
    {
        // Прямой вызов из фонового задания не проходит через проверку маршрута.
        string directory = Directory.CreateTempSubdirectory().FullName;
        using var store = new FileWorkflowArtifactStore(
            directory,
            new EphemeralDataProtectionProvider(),
            TimeProvider.System);

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var ownerId = Guid.NewGuid();
            // Пустой ключ нарушает контракт пути и должен быть отклонён до истечения времени.
            await Assert.ThrowsAsync<ArgumentException>("artifactId", () =>
                store.CompleteAsync(ownerId, Guid.Empty, timeout.Token));
            await Assert.ThrowsAsync<ArgumentException>("artifactId", () =>
                store.DeleteAsync(ownerId, Guid.Empty, timeout.Token));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Проверяет резервирование последнего места и конфликт двух записей одного блока.
    /// </summary>
    [Fact]
    public async Task Artifact_ConcurrentRequests_ReserveSlotsAndRejectConflictingWrites()
    {
        // Один владелец не может занять больше четырёх мест даже при одновременном старте.
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var ownerId = Guid.NewGuid();

        try
        {
            using var store = new FileWorkflowArtifactStore(
                directory,
                new EphemeralDataProtectionProvider(),
                TimeProvider.System);

            Result<WorkflowArtifact, OperationError>[] attempts = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
                store.CreateAsync(ownerId, 1, [], CancellationToken.None)));

            WorkflowArtifact[] artifacts = attempts.Select(result => result.Value).OfType<WorkflowArtifact>().ToArray();
            Assert.Equal(4, artifacts.Length);
            Assert.Equal("anonymization.artifact_quota",
                Assert.Single(attempts.Select(result => result.Value).OfType<OperationError>()).Code);

            // Чужой резерв не влияет на доступный лимит другого владельца.
            Assert.IsType<WorkflowArtifact>((await store.CreateAsync(
                Guid.NewGuid(), null, [], CancellationToken.None)).Value);

            Result<WorkflowArtifact, OperationError>[] writes = await Task.WhenAll(
                store.AppendAsync(ownerId, artifacts[0].Id, 0, [1], CancellationToken.None),
                store.AppendAsync(ownerId, artifacts[0].Id, 0, [2], CancellationToken.None));

            Assert.Single(writes.Select(result => result.Value).OfType<WorkflowArtifact>());
            Assert.Equal("anonymization.chunk_conflict",
                Assert.Single(writes.Select(result => result.Value).OfType<OperationError>()).Code);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    /// <summary>
    /// Проверяет отмену одного ожидания без снятия блокировки действующего писателя.
    /// </summary>
    [Fact]
    public async Task Coordinator_CancelledWaiter_DoesNotReleaseAnotherWriter()
    {
        // Блокировка одного файла не задерживает другой.
        using var coordinator = new WorkflowUploadCoordinator();
        using var cancellation = new CancellationTokenSource();
        var owner = Guid.NewGuid();
        var file = Guid.NewGuid();
        using IDisposable first = await coordinator.AcquireAsync(owner, file, CancellationToken.None);
        using IDisposable other = await coordinator.AcquireAsync(owner, Guid.NewGuid(), CancellationToken.None);
        Task<IDisposable> waiting = coordinator.AcquireAsync(owner, file, cancellation.Token).AsTask();

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);

        Task<IDisposable> next = coordinator.AcquireAsync(owner, file, CancellationToken.None).AsTask();
        Assert.False(next.IsCompleted);

        first.Dispose();
        using IDisposable acquired = await next.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Проверяет повторную загрузку, произвольный доступ и изоляцию владельцев.
    /// </summary>
    [Fact]
    public async Task Artifact_ChunkedRoundTrip_IsPrivateAndSeekable()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            Guid.NewGuid().ToString("N"));

        var ownerId = Guid.NewGuid();
        var provider = new EphemeralDataProtectionProvider();

        try
        {
            using var store = new FileWorkflowArtifactStore(
                directory,
                provider,
                TimeProvider.System);

            byte[] first = RandomNumberGenerator.GetBytes(WorkflowArtifact.ChunkSize);
            byte[] second = RandomNumberGenerator.GetBytes(100);

            WorkflowArtifact created = Assert.IsType<WorkflowArtifact>((await store.CreateAsync(
                ownerId,
                (long)first.Length + second.Length,
                [1, 2],
                CancellationToken.None)).Value);

            Assert.IsType<OperationError>((await store.OpenReadAsync(
                ownerId,
                created.Id,
                CancellationToken.None)).Value);

            WorkflowArtifact one = Assert.IsType<WorkflowArtifact>((await store.AppendAsync(
                ownerId,
                created.Id,
                0,
                first,
                CancellationToken.None)).Value);

            Assert.Equal(first.Length, one.Length);
            Assert.IsType<WorkflowArtifact>((await store.AppendAsync(
                ownerId,
                created.Id,
                0,
                first,
                CancellationToken.None)).Value);

            Assert.IsType<OperationError>((await store.AppendAsync(
                ownerId,
                created.Id,
                0,
                second,
                CancellationToken.None)).Value);

            Assert.IsType<WorkflowArtifact>((await store.AppendAsync(
                ownerId,
                created.Id,
                1,
                second,
                CancellationToken.None)).Value);

            Assert.IsType<WorkflowArtifact>((await store.CompleteAsync(
                ownerId,
                created.Id,
                CancellationToken.None)).Value);

            Assert.Null(await store.GetAsync(
                Guid.NewGuid(),
                created.Id,
                CancellationToken.None));

            using Stream stream = Assert.IsAssignableFrom<Stream>((await store.OpenReadAsync(
                ownerId,
                created.Id,
                CancellationToken.None)).Value);

            stream.Seek(
                first.Length - 10,
                SeekOrigin.Begin);

            byte[] window = new byte[110];

            await stream.ReadExactlyAsync(window);

            Assert.Equal(
                first.AsSpan(first.Length - 10).ToArray().Concat(second),
                window);

            byte[] stored = File.ReadAllBytes(Path.Combine(
                directory,
                ownerId.ToString("N"),
                created.Id.ToString("N"),
                "00000000.chunk"));

            Assert.False(stored.AsSpan().SequenceEqual(first));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    /// <summary>
    /// Проверяет, что подмена порции не выдаёт исходное содержимое.
    /// </summary>
    [Fact]
    public async Task Artifact_TamperedChunk_FailsClosed()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            Guid.NewGuid().ToString("N"));

        var ownerId = Guid.NewGuid();

        try
        {
            using var store = new FileWorkflowArtifactStore(
                directory,
                new EphemeralDataProtectionProvider(),
                TimeProvider.System);

            WorkflowArtifact created = Assert.IsType<WorkflowArtifact>((await store.CreateAsync(
                ownerId,
                4,
                [],
                CancellationToken.None)).Value);

            Assert.IsType<WorkflowArtifact>((await store.AppendAsync(
                ownerId,
                created.Id,
                0,
                [1, 2, 3, 4],
                CancellationToken.None)).Value);

            Assert.IsType<WorkflowArtifact>((await store.CompleteAsync(
                ownerId,
                created.Id,
                CancellationToken.None)).Value);

            string chunkPath = Path.Combine(
                directory,
                ownerId.ToString("N"),
                created.Id.ToString("N"),
                "00000000.chunk");

            byte[] bytes = File.ReadAllBytes(chunkPath);
            bytes[^1] ^= 1;
            File.WriteAllBytes(chunkPath, bytes);

            using Stream stream = Assert.IsAssignableFrom<Stream>((await store.OpenReadAsync(
                ownerId,
                created.Id,
                CancellationToken.None)).Value);

            Assert.Throws<CryptographicException>(() => stream.ReadByte());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
    /// <summary>
    /// Записывает три файла одного владельца параллельно при наличии старых артефактов.
    /// </summary>
    [LargeArtifactFact]
    public async Task Artifact_ThreeConcurrentGiBFiles_PreserveIndependentBlocks()
    {
        // Один и тот же стенд до и после изменения позволяет оценить цену обхода каталога.
        string directory = Directory.CreateTempSubdirectory().FullName;
        var ownerId = Guid.NewGuid();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        CancellationToken token = timeout.Token;

        try
        {
            using var store = new FileWorkflowArtifactStore(
                directory,
                new EphemeralDataProtectionProvider(),
                TimeProvider.System);

            for (int index = 0; index < 32; index++)
            {
                WorkflowArtifact existing = Assert.IsType<WorkflowArtifact>((await store.CreateAsync(
                    ownerId, 1, [], token)).Value);

                Assert.IsType<WorkflowArtifact>((await store.AppendAsync(ownerId, existing.Id, 0, [1], token)).Value);
                Assert.IsType<WorkflowArtifact>((await store.CompleteAsync(ownerId, existing.Id, token)).Value);
            }

            // У каждой передачи свой буфер, размер которого не зависит от длины документа.
            await Task.WhenAll(Enumerable.Range(0, 3).Select(async number =>
            {
                WorkflowArtifact created = Assert.IsType<WorkflowArtifact>((await store.CreateAsync(
                    ownerId, WorkflowArtifact.MaximumLength, [], token)).Value);
                byte[] chunk = RandomNumberGenerator.GetBytes(WorkflowArtifact.ChunkSize);

                for (int index = 0; index < WorkflowArtifact.MaximumLength / chunk.Length; index++)
                {
                    chunk[0] = (byte)number;
                    chunk[1] = (byte)index;

                    Assert.IsType<WorkflowArtifact>((await store.AppendAsync(
                        ownerId, created.Id, index, chunk, token)).Value);
                }

                WorkflowArtifact completed = Assert.IsType<WorkflowArtifact>((await store.CompleteAsync(
                    ownerId, created.Id, token)).Value);

                Assert.Equal(WorkflowArtifact.MaximumLength, completed.Length);
                using Stream stream = Assert.IsAssignableFrom<Stream>((await store.OpenReadAsync(
                    ownerId, created.Id, token)).Value);
                byte[] buffer = new byte[chunk.Length];

                // Сверяем каждый блок, включая его порядковый номер и принадлежность файлу.
                for (int index = 0; index < completed.ChunkHashes.Count; index++)
                {
                    chunk[1] = (byte)index;
                    await stream.ReadExactlyAsync(buffer, token);
                    Assert.True(buffer.AsSpan().SequenceEqual(chunk));
                }

                Assert.Equal(-1, stream.ReadByte());
            }));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>
    /// Проверяет ровно 1 ГиБ с повторно используемыми небольшими буферами.
    /// </summary>
    [LargeArtifactFact]
    public async Task Artifact_OneGiB_StreamsThroughBoundedChunks()
    {
        string directory = Path.Combine(
            Path.GetTempPath(),
            Guid.NewGuid().ToString("N"));

        var ownerId = Guid.NewGuid();
        var provider = new EphemeralDataProtectionProvider();

        try
        {
            using var store = new FileWorkflowArtifactStore(directory, provider, TimeProvider.System);

            WorkflowArtifact created = Assert.IsType<WorkflowArtifact>((await store.CreateAsync(
                ownerId,
                WorkflowArtifact.MaximumLength,
                [],
                CancellationToken.None)).Value);

            byte[] chunk = RandomNumberGenerator.GetBytes(WorkflowArtifact.ChunkSize);
            byte[] readBuffer = new byte[WorkflowArtifact.ChunkSize];
            const int chunkCount = (int)(WorkflowArtifact.MaximumLength / WorkflowArtifact.ChunkSize);

            for (int index = 0; index < chunkCount; index++)
            {
                Assert.IsType<WorkflowArtifact>((await store.AppendAsync(
                    ownerId,
                    created.Id,
                    index,
                    chunk,
                    CancellationToken.None)).Value);
            }

            WorkflowArtifact complete = Assert.IsType<WorkflowArtifact>((await store.CompleteAsync(
                ownerId,
                created.Id,
                CancellationToken.None)).Value);

            Assert.Equal(WorkflowArtifact.MaximumLength, complete.Length);

            using Stream stream = Assert.IsAssignableFrom<Stream>((await store.OpenReadAsync(
                ownerId,
                complete.Id,
                CancellationToken.None)).Value);

            for (int index = 0; index < chunkCount; index++)
            {
                await stream.ReadExactlyAsync(readBuffer);
                Assert.True(readBuffer.AsSpan().SequenceEqual(chunk));
            }

            Assert.Equal(-1, stream.ReadByte());
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    /// <summary>
    /// Включает ресурсоёмкую проверку только по явной команде.
    /// </summary>
    private sealed class LargeArtifactFactAttribute : FactAttribute
    {
        public LargeArtifactFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("ANONYMIZER_TEST_GIB") != "1")
            {
                Skip = "Не включён нагрузочный тест артефакта на 1 ГиБ.";
            }
        }
    }

}
