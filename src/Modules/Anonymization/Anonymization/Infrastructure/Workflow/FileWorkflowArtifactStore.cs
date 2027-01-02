using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Application.Workflow;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.DataProtection;

namespace Anonymizer.Anonymization.Infrastructure.Workflow;

/// <summary>
/// Хранит каждый блок и манифест зашифрованными в приватном томе сервера.
/// </summary>
internal sealed class FileWorkflowArtifactStore : IWorkflowArtifactStore, IDisposable
{
    /// <summary>
    /// Верхняя граница суммарного объёма артефактов одного владельца.
    /// </summary>
    private const long MaximumOwnerBytes = WorkflowUploadLimits.StorageBytes;

    /// <summary>
    /// Максимальное число незавершённых загрузок владельца.
    /// </summary>
    private const int MaximumIncomplete = 4;

    private const int MaximumArtifactCount = 192;
    private const long MinimumFreeDiskBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// Каталог приватного файлового хранилища.
    /// </summary>
    private readonly string _root;

    /// <summary>
    /// Изолированная область шифрования артефактов.
    /// </summary>
    private readonly IDataProtector _protector;

    /// <summary>
    /// Сериализует публикацию манифестов и повторные запросы записи.
    /// </summary>
    private readonly WorkflowUploadCoordinator _writes = new();

    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Суммарная длина блоков, уже принятых к записи на этот том.
    /// </summary>
    private long _pendingBytes;

    internal FileWorkflowArtifactStore(
        string root,
        IDataProtectionProvider protectionProvider,
        TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentNullException.ThrowIfNull(protectionProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _root = Path.GetFullPath(root);
        _protector = protectionProvider.CreateProtector("Anonymizer.WorkflowArtifact.v1");
        _timeProvider = timeProvider;

        Directory.CreateDirectory(_root);
    }

    /// <summary>
    /// Создаёт незавершённый артефакт с закрытыми метаданными.
    /// </summary>
    public async Task<Result<WorkflowArtifact, OperationError>> CreateAsync(
        Guid ownerId,
        long? expectedLength,
        byte[] metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(metadata);

        if (expectedLength is <= 0 or > WorkflowArtifact.MaximumLength || metadata.Length > 16_384)
        {
            return WorkflowErrors.Input("anonymization.invalid_file_size");
        }

        // Порядок захвата един для операций, которым нужны оба ключа.
        using IDisposable quota = await _writes.AcquireAsync(
            ownerId, null, cancellationToken).ConfigureAwait(false);

        WorkflowArtifact[] existing = await ListCoreAsync(
            ownerId,
            cancellationToken).ConfigureAwait(false);

        if (existing.Length >= MaximumArtifactCount ||
            existing.Count(artifact => !artifact.IsComplete) >= MaximumIncomplete ||
            existing.Sum(artifact => artifact.ExpectedLength ?? artifact.Length) + (expectedLength ?? 0) > MaximumOwnerBytes)
        {
            return WorkflowErrors.Conflict("anonymization.artifact_quota");
        }

        var artifact = new WorkflowArtifact(
            Guid.NewGuid(),
            expectedLength,
            0,
            false,
            _timeProvider.GetUtcNow(),
            metadata,
            []);

        string path = ArtifactPath(
            ownerId,
            artifact.Id);

        Directory.CreateDirectory(path);

        try
        {
            await SaveManifestAsync(
                ownerId,
                artifact,
                cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Directory.Delete(
                path,
                recursive: true);

            throw;
        }

        return artifact;
    }

    /// <summary>
    /// Записывает следующий блок и допускает только идентичный повтор запроса.
    /// </summary>
    public async Task<Result<WorkflowArtifact, OperationError>> AppendAsync(
        Guid ownerId,
        Guid artifactId,
        int chunkIndex,
        byte[] content,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        if (content.Length is <= 0 or > WorkflowArtifact.ChunkSize || chunkIndex < 0)
        {
            return WorkflowErrors.Input("anonymization.invalid_chunk");
        }

        // Порядок захвата един для операций, которым нужны оба ключа.
        using IDisposable writer = await _writes.AcquireAsync(
            ownerId, artifactId, cancellationToken).ConfigureAwait(false);

        WorkflowArtifact? artifact = await GetAsync(
            ownerId,
            artifactId,
            cancellationToken).ConfigureAwait(false);

        if (artifact is null)
        {
            return WorkflowErrors.NotFound();
        }

        string hash = Convert.ToHexString(SHA256.HashData(content));

        if (chunkIndex < artifact.ChunkHashes.Count)
        {
            if (artifact.ChunkHashes[chunkIndex] != hash)
            {
                return WorkflowErrors.Conflict("anonymization.chunk_conflict");
            }

            return artifact;
        }

        if (artifact.IsComplete || chunkIndex != artifact.ChunkHashes.Count ||
            artifact.Length % WorkflowArtifact.ChunkSize != 0 ||
            artifact.Length + content.Length > (artifact.ExpectedLength ?? WorkflowArtifact.MaximumLength))
        {
            return WorkflowErrors.Conflict("anonymization.chunk_conflict");
        }

        if (artifact.ExpectedLength is long expectedLength &&
            content.Length != Math.Min(
                WorkflowArtifact.ChunkSize,
                expectedLength - artifact.Length))
        {
            return WorkflowErrors.Input("anonymization.invalid_chunk");
        }

        // Объём известного файла уже зарезервирован при создании. Для растущего
        // результата удерживаем ключ владельца до публикации нового размера.
        using IDisposable? quota = artifact.ExpectedLength is null
            ? await _writes.AcquireAsync(ownerId, null, cancellationToken).ConfigureAwait(false)
            : null;

        if (quota is not null)
        {
            WorkflowArtifact[] existing = await ListCoreAsync(
                ownerId,
                cancellationToken).ConfigureAwait(false);

            if (existing.Sum(item => item.ExpectedLength ?? item.Length) + content.Length > MaximumOwnerBytes)
            {
                return WorkflowErrors.Conflict("anonymization.artifact_quota");
            }
        }

        // Конкурирующие записи должны учитывать общий запас свободного места на томе.
        Interlocked.Add(ref _pendingBytes, content.Length);

        try
        {
            long available = new DriveInfo(Path.GetPathRoot(_root)!).AvailableFreeSpace;

            if (available < MinimumFreeDiskBytes + Interlocked.Read(ref _pendingBytes))
            {
                return WorkflowErrors.Conflict("anonymization.artifact_quota");
            }

            return await WriteChunkAsync(
                ownerId,
                artifact,
                chunkIndex,
                content,
                hash,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Add(ref _pendingBytes, -content.Length);
        }
    }

    /// <summary>
    /// Записывает зашифрованный блок и только затем подтверждает его в манифесте.
    /// </summary>
    private async Task<WorkflowArtifact> WriteChunkAsync(
        Guid ownerId,
        WorkflowArtifact artifact,
        int chunkIndex,
        byte[] content,
        string hash,
        CancellationToken cancellationToken)
    {
        // До публикации нового манифеста клиент может безопасно повторить передачу блока.
        Guid artifactId = artifact.Id;
        byte[] encrypted = ChunkProtector(
            ownerId,
            artifactId,
            chunkIndex).Protect(content);

        await AtomicWriteAsync(
            ChunkPath(ArtifactPath(ownerId, artifactId), chunkIndex),
            encrypted,
            cancellationToken).ConfigureAwait(false);

        WorkflowArtifact updated = artifact with
        {
            Length = artifact.Length + content.Length,
            ChunkHashes = [.. artifact.ChunkHashes, hash]
        };

        await SaveManifestAsync(
            ownerId,
            updated,
            cancellationToken).ConfigureAwait(false);

        return updated;
    }

    /// <summary>
    /// Открывает последовательный поток записи через защищённое хранилище блоков.
    /// </summary>
    /// <param name="ownerId">Владелец незавершённого артефакта.</param>
    /// <param name="artifactId">Идентификатор артефакта.</param>
    /// <returns>Сеанс записи, который вызывающий сценарий завершает явно.</returns>
    public IWorkflowArtifactWriteSession OpenWrite(Guid ownerId, Guid artifactId)
    {
        return new WorkflowArtifactWriteStream(this, ownerId, artifactId);
    }

    /// <summary>
    /// Публикует только полный артефакт с подтверждённым числом байтов.
    /// </summary>
    public async Task<Result<WorkflowArtifact, OperationError>> CompleteAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken)
    {
        // Порядок захвата един для операций, которым нужны оба ключа.
        using IDisposable writer = await _writes.AcquireAsync(
            ownerId, artifactId, cancellationToken).ConfigureAwait(false);
        using IDisposable quota = await _writes.AcquireAsync(
            ownerId, null, cancellationToken).ConfigureAwait(false);

        WorkflowArtifact? artifact = await GetAsync(
            ownerId,
            artifactId,
            cancellationToken).ConfigureAwait(false);

        if (artifact is null)
        {
            return WorkflowErrors.NotFound();
        }

        if (artifact.Length == 0 || artifact.ExpectedLength is long expected && expected != artifact.Length)
        {
            return WorkflowErrors.Conflict("anonymization.upload_incomplete");
        }

        if (artifact.IsComplete)
        {
            return artifact;
        }

        WorkflowArtifact completed = artifact with { IsComplete = true };

        await SaveManifestAsync(
            ownerId,
            completed,
            cancellationToken).ConfigureAwait(false);

        return completed;
    }

    /// <summary>
    /// Читает только собственный зашифрованный манифест.
    /// </summary>
    public async Task<WorkflowArtifact?> GetAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken)
    {
        string path = Path.Combine(
            ArtifactPath(ownerId, artifactId),
            "manifest");

        // Одно открытие закрепляет версию манифеста на время чтения.
        // Параллельная атомарная замена файла допускается и на Windows.
        byte[] encrypted;

        try
        {
            await using var manifest = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                bufferSize: 1,
                useAsync: true);

            if (manifest.Length is <= 0 or > 131_072)
            {
                throw new InvalidDataException("Недопустимый размер манифеста артефакта.");
            }

            encrypted = new byte[checked((int)manifest.Length)];
            await manifest.ReadExactlyAsync(encrypted, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }

        byte[] decoded = ArtifactProtector(ownerId, artifactId)
            .CreateProtector("manifest")
            .Unprotect(encrypted);

        try
        {
            WorkflowArtifact artifact = JsonSerializer.Deserialize<WorkflowArtifact>(decoded)
                ?? throw new InvalidDataException("Некорректный манифест артефакта.");

            if (artifact.Id != artifactId || artifact.Length is < 0 or > WorkflowArtifact.MaximumLength ||
                artifact.ChunkHashes.Count != (artifact.Length + WorkflowArtifact.ChunkSize - 1) / WorkflowArtifact.ChunkSize)
            {
                throw new InvalidDataException("Некорректная структура манифеста артефакта.");
            }

            return artifact;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(decoded);
        }
    }

    /// <summary>
    /// Возвращает незавершённые артефакты владельца для восстановления загрузки.
    /// </summary>
    public async Task<IReadOnlyList<WorkflowArtifact>> ListIncompleteAsync(
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        WorkflowArtifact[] existing = await ListCoreAsync(
            ownerId,
            cancellationToken).ConfigureAwait(false);

        return existing.Where(artifact => artifact.Metadata.Length > 0).ToArray();
    }

    /// <summary>
    /// Открывает seekable-поток, расшифровывающий только текущую порцию.
    /// </summary>
    public async Task<Result<Stream, OperationError>> OpenReadAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken)
    {
        WorkflowArtifact? artifact = await GetAsync(
            ownerId,
            artifactId,
            cancellationToken).ConfigureAwait(false);

        if (artifact is null || !artifact.IsComplete)
        {
            return WorkflowErrors.NotFound();
        }

        string path = ArtifactPath(
            ownerId,
            artifactId);

        return new ArtifactReadStream(
            artifact,
            path,
            ArtifactProtector(ownerId, artifactId));
    }

    /// <summary>
    /// Удаляет только артефакт, принадлежащий указанному владельцу.
    /// </summary>
    public async Task DeleteAsync(
        Guid ownerId,
        Guid artifactId,
        CancellationToken cancellationToken)
    {
        // Удаление не может обогнать запись блока и проверку квоты.
        using IDisposable writer = await _writes.AcquireAsync(
            ownerId, artifactId, cancellationToken).ConfigureAwait(false);
        using IDisposable quota = await _writes.AcquireAsync(
            ownerId, null, cancellationToken).ConfigureAwait(false);

        string path = ArtifactPath(ownerId, artifactId);

        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    /// <summary>
    /// Возвращает владельцев приватного тома для фоновой очистки сиротских артефактов.
    /// </summary>
    internal IEnumerable<Guid> EnumerateOwners()
    {
        foreach (string directory in Directory.EnumerateDirectories(_root))
        {
            if (Guid.TryParseExact(Path.GetFileName(directory), "N", out Guid ownerId))
            {
                yield return ownerId;
            }
        }
    }

    /// <summary>
    /// Читает манифесты владельца без содержимого блоков.
    /// </summary>
    internal Task<WorkflowArtifact[]> ListArtifactsAsync(
        Guid ownerId,
        CancellationToken cancellationToken) => ListCoreAsync(ownerId, cancellationToken);

    private async Task<WorkflowArtifact[]> ListCoreAsync(
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        string path = OwnerPath(ownerId);

        if (!Directory.Exists(path))
        {
            return [];
        }

        var artifacts = new List<WorkflowArtifact>();

        foreach (string directory in Directory.EnumerateDirectories(path))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!Guid.TryParseExact(
                    Path.GetFileName(directory),
                    "N",
                    out Guid id))
            {
                continue;
            }

            WorkflowArtifact? artifact = await GetAsync(
                ownerId,
                id,
                cancellationToken).ConfigureAwait(false);

            if (artifact is not null)
            {
                artifacts.Add(artifact);
            }
        }

        return artifacts.ToArray();
    }

    private async Task SaveManifestAsync(
        Guid ownerId,
        WorkflowArtifact artifact,
        CancellationToken cancellationToken)
    {
        byte[] serialized = JsonSerializer.SerializeToUtf8Bytes(artifact);

        try
        {
            byte[] encrypted = ArtifactProtector(ownerId, artifact.Id)
                .CreateProtector("manifest")
                .Protect(serialized);

            await AtomicWriteAsync(
                Path.Combine(ArtifactPath(ownerId, artifact.Id), "manifest"),
                encrypted,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(serialized);
        }
    }

    private string OwnerPath(Guid ownerId)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("Идентификатор владельца пуст.", nameof(ownerId));
        }

        return Path.Combine(
            _root,
            ownerId.ToString("N"));
    }

    private string ArtifactPath(Guid ownerId, Guid artifactId)
    {
        if (artifactId == Guid.Empty)
        {
            throw new ArgumentException("Идентификатор артефакта пуст.", nameof(artifactId));
        }

        return Path.Combine(
            OwnerPath(ownerId),
            artifactId.ToString("N"));
    }

    private IDataProtector ArtifactProtector(Guid ownerId, Guid artifactId) =>
        _protector.CreateProtector(ownerId.ToString("N")).CreateProtector(artifactId.ToString("N"));

    private IDataProtector ChunkProtector(Guid ownerId, Guid artifactId, int index) =>
        ArtifactProtector(ownerId, artifactId).CreateProtector(index.ToString(CultureInfo.InvariantCulture));

    private static string ChunkPath(string path, int index) =>
        Path.Combine(path, index.ToString("D8", CultureInfo.InvariantCulture) + ".chunk");

    private static async Task AtomicWriteAsync(
        string path,
        byte[] content,
        CancellationToken cancellationToken)
    {
        string temporary = path + ".tmp";

        try
        {
            await File.WriteAllBytesAsync(
                temporary,
                content,
                cancellationToken).ConfigureAwait(false);

            File.Move(
                temporary,
                path,
                overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>
    /// Останавливает координатор записи после завершения работы хоста.
    /// </summary>
    public void Dispose()
    {
        // Текущие писатели освободят свои ключи при выходе из операций.
        _writes.Dispose();
    }

    /// <summary>
    /// Поток с произвольным доступом к блокам без хранения всего файла в памяти.
    /// </summary>
    private sealed class ArtifactReadStream : Stream
    {
        private readonly WorkflowArtifact _artifact;
        private readonly string _path;
        private readonly IDataProtector _protector;
        private byte[] _buffer = [];
        private int _loadedIndex = -1;
        private long _position;
        private bool _disposed;

        internal ArtifactReadStream(
            WorkflowArtifact artifact,
            string path,
            IDataProtector protector)
        {
            _artifact = artifact;
            _path = path;
            _protector = protector;
        }

        public override bool CanRead => !_disposed;
        public override bool CanSeek => !_disposed;
        public override bool CanWrite => false;
        public override long Length => _artifact.Length;

        public override long Position
        {
            get => _position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> destination)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_position >= Length || destination.IsEmpty)
            {
                return 0;
            }

            int index = checked((int)(_position / WorkflowArtifact.ChunkSize));

            if (index != _loadedIndex)
            {
                Load(index);
            }

            int offset = (int)(_position % WorkflowArtifact.ChunkSize);
            int length = Math.Min(destination.Length, _buffer.Length - offset);

            _buffer.AsSpan(offset, length).CopyTo(destination);
            _position += length;

            return length;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            long position = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => checked(_position + offset),
                SeekOrigin.End => checked(Length + offset),
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };

            ArgumentOutOfRangeException.ThrowIfNegative(position);
            _position = position;

            return position;
        }

        private void Load(int index)
        {
            string path = ChunkPath(_path, index);
            var file = new FileInfo(path);

            if (file.Length is <= 0 or > WorkflowArtifact.ChunkSize + 1024)
            {
                throw new InvalidDataException("Недопустимый размер блока артефакта.");
            }

            byte[] decoded = _protector.CreateProtector(index.ToString(CultureInfo.InvariantCulture))
                .Unprotect(File.ReadAllBytes(path));

            if (decoded.Length != Math.Min(WorkflowArtifact.ChunkSize, Length - (long)index * WorkflowArtifact.ChunkSize) ||
                Convert.ToHexString(SHA256.HashData(decoded)) != _artifact.ChunkHashes[index])
            {
                CryptographicOperations.ZeroMemory(decoded);

                throw new InvalidDataException("Нарушена целостность блока артефакта.");
            }

            CryptographicOperations.ZeroMemory(_buffer);
            _buffer = decoded;
            _loadedIndex = index;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CryptographicOperations.ZeroMemory(_buffer);
                _buffer = [];
                _disposed = true;
            }

            base.Dispose(disposing);
        }

        public override void Flush() { }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
