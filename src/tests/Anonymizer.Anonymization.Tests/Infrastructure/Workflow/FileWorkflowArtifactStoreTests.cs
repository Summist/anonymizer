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
