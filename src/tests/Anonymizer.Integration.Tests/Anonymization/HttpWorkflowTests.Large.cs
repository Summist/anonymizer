using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;

using Xunit;

namespace Anonymizer.Integration.Tests.Anonymization;

/// <summary>
/// Проверяет HTTP-границу загрузки частями и постраничного ревью больших документов.
/// </summary>
public sealed partial class HttpWorkflowTests
{
    private const string UploadsPath = "/api/anonymization/uploads";

    /// <summary>
    /// Возвращает ограничения передачи только в рамках текущей сессии.
    /// </summary>
    [Fact]
    public async Task UploadLimits_AuthenticatedOwner_ReceivesEffectiveValues()
    {
        // Клиенту нужны ограничения до выбора файлов.
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: new LargeWorkflowFake());
        using HttpClient client = CreateOwnerClient(host);

        using HttpResponseMessage response = await client.GetAsync(UploadsPath + "/limits");
        response.EnsureSuccessStatusCode();

        JsonElement limits = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, limits.GetProperty("maxParallelUploads").GetInt32());
        Assert.Equal(1L << 30, limits.GetProperty("maxUploadBytes").GetInt64());
        Assert.Equal(16L << 30, limits.GetProperty("maxStorageBytes").GetInt64());
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    /// <summary>
    /// Исключает пустую область анализа, дубликаты и неопределённые категории.
    /// </summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("[1,1]")]
    [InlineData("[0]")]
    [InlineData("[24]")]
    public async Task BeginLargeUpload_InvalidAnalysis_ReturnsBadRequest(string categories)
    {
        // Отправляем исходный массив без клиентской нормализации.
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(new WorkflowFake(), large: large);
        using HttpClient client = CreateOwnerClient(host);
        await AuthorizeChangesAsync(client);
        using var body = new StringContent(
            $$"""{"fileName":"table.csv","totalBytes":10,"kind":"analysis","analyzeCategories":{{categories}}}""",
            System.Text.Encoding.UTF8,
            "application/json");

        using HttpResponseMessage response = await client.PostAsync(UploadsPath, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, large.BeginCalls);
    }

    /// <summary>
    /// Принимает явную выборку категорий до загрузки первого блока.
    /// </summary>
    [Fact]
    public async Task BeginLargeUpload_ValidAnalysisOptions_CreatesSession()
    {
        // Одна категория попадёт в ревью без предварительного выбора.
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);
        await AuthorizeChangesAsync(client);

        using HttpResponseMessage response = await client.PostAsJsonAsync(
            UploadsPath,
            new
            {
                fileName = "table.csv",
                totalBytes = 10,
                kind = "analysis",
                analyzeCategories = new List<int> { 1, 2 },
                hideCategories = new List<int> { 2 }
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, large.BeginCalls);
    }

    /// <summary>
    /// Запрещает скрывать категорию, исключённую из анализа, до резервирования места.
    /// </summary>
    [Fact]
    public async Task BeginLargeUpload_HiddenCategoryOutsideAnalysis_RejectsRequest()
    {
        // Запрос проходит проверку сессии и защиты от подделки.
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);
        await AuthorizeChangesAsync(client);

        // Несогласованный выбор не должен создавать сеанс загрузки.
        using HttpResponseMessage response = await client.PostAsJsonAsync(
            UploadsPath,
            new
            {
                fileName = "table.csv",
                totalBytes = 10,
                kind = "analysis",
                analyzeCategories = new List<int> { 1 },
                hideCategories = new List<int> { 2 }
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, large.BeginCalls);
    }

    /// <summary>
    /// Защищает создание большой загрузки, проверяет общий размер и назначение без чтения файла.
    /// </summary>
    [Fact]
    public async Task BeginLargeUpload_RequiresCsrfAndBoundsAggregateSize()
    {
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);

        using HttpResponseMessage missingCsrf = await client.PostAsJsonAsync(
            UploadsPath,
            new { fileName = "table.csv", totalBytes = 1_073_741_824L, kind = "analysis" });

        Assert.Equal(
            HttpStatusCode.Forbidden,
            missingCsrf.StatusCode);

        await AuthorizeChangesAsync(client);

        using HttpResponseMessage oversized = await client.PostAsJsonAsync(
            UploadsPath,
            new { fileName = "table.csv", totalBytes = 1_073_741_825L, kind = "analysis" });
        using HttpResponseMessage badRestore = await client.PostAsJsonAsync(
            UploadsPath,
            new { fileName = "table.csv", totalBytes = 1L, kind = "restore" });

        Assert.Equal(
            HttpStatusCode.RequestEntityTooLarge,
            oversized.StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            badRestore.StatusCode);
        Assert.Equal(
            0,
            large.BeginCalls);

        using HttpResponseMessage accepted = await client.PostAsJsonAsync(
            UploadsPath,
            new { fileName = "table.csv", totalBytes = 1_073_741_824L, kind = "analysis" });

        Assert.Equal(
            HttpStatusCode.Created,
            accepted.StatusCode);
        Assert.True(accepted.Headers.CacheControl?.NoStore);
        Assert.Equal(
            1,
            large.BeginCalls);
        Assert.Equal(
            _owner,
            large.LastOwner);
        Assert.Equal(
            1_073_741_824L,
            large.LastUpload?.TotalBytes);
    }

    /// <summary>
    /// Передаёт только ограниченную двоичную часть с точным смещением и контрольным хешем.
    /// </summary>
    [Fact]
    public async Task UploadChunk_RequiresBoundedRawBodyAndDigest()
    {
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);
        await AuthorizeChangesAsync(client);

        string path = $"{UploadsPath}/{LargeWorkflowFake.UploadId:D}/chunks/4194304";

        using ByteArrayContent missingDigest = ChunkContent([65, 66]);
        using HttpResponseMessage bad = await client.PutAsync(
            path,
            missingDigest);

        Assert.Equal(
            HttpStatusCode.BadRequest,
            bad.StatusCode);
        Assert.Equal(
            0,
            large.ChunkCalls);

        using ByteArrayContent oversized = ChunkContent(new byte[4 * 1024 * 1024 + 1]);

        client.DefaultRequestHeaders.Add(
            "X-Chunk-SHA256",
            new string('a', 64));

        using HttpResponseMessage tooLarge = await client.PutAsync(
            path,
            oversized);

        Assert.Equal(
            HttpStatusCode.RequestEntityTooLarge,
            tooLarge.StatusCode);
        Assert.Equal(
            0,
            large.ChunkCalls);

        byte[] bytes = [65, 66];
        string digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        client.DefaultRequestHeaders.Remove("X-Chunk-SHA256");
        client.DefaultRequestHeaders.Add(
            "X-Chunk-SHA256",
            digest);

        using ByteArrayContent valid = ChunkContent(bytes);
        using HttpResponseMessage accepted = await client.PutAsync(
            path,
            valid);

        Assert.Equal(
            HttpStatusCode.OK,
            accepted.StatusCode);
        Assert.Equal(
            _owner,
            large.LastOwner);
        Assert.Equal(
            4_194_304L,
            large.LastOffset);
        Assert.Equal(
            bytes,
            large.LastChunk);
        Assert.Equal(
            digest,
            large.LastDigest);
    }

    /// <summary>
    /// Читает метаданные ревью и ограниченные страницы вместо полного снимка.
    /// </summary>
    [Fact]
    public async Task ReviewPages_ValidateCursorAndPageLimits()
    {
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);

        using HttpResponseMessage metadata = await client.GetAsync($"{JobsPath}/{_jobId:D}/metadata");
        JsonElement body = await metadata.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(
            HttpStatusCode.OK,
            metadata.StatusCode);
        Assert.Equal(
            250_000,
            body.GetProperty("review").GetProperty("candidateCount").GetInt64());
        Assert.False(body.TryGetProperty(
            "findings",
            out _));
        Assert.False(body.TryGetProperty(
            "segments",
            out _));

        using HttpResponseMessage oversized = await client.GetAsync($"{JobsPath}/{_jobId:D}/review/findings?limit=201");
        using HttpResponseMessage invalid = await client.GetAsync($"{JobsPath}/{_jobId:D}/review/findings?cursor=2&cursor=3");
        using HttpResponseMessage hugeText = await client.GetAsync($"{JobsPath}/{_jobId:D}/review/segments/0?length=16385");

        Assert.Equal(
            HttpStatusCode.BadRequest,
            oversized.StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            invalid.StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            hugeText.StatusCode);
        Assert.Null(large.LastFilter);

        using HttpResponseMessage page = await client.GetAsync(
            $"{JobsPath}/{_jobId:D}/review/findings?cursor=30000&limit=200&filter=selected&segmentIndex=4&category=2&revision=1");

        Assert.Equal(
            HttpStatusCode.OK,
            page.StatusCode);
        Assert.True(page.Headers.CacheControl?.NoStore);
        Assert.Equal(
            _owner,
            large.LastOwner);
        Assert.Equal(
            new WorkflowReviewFilter(
                30000,
                200,
                "selected",
                4,
                EntityCategory.Email,
                1),
            large.LastFilter);
    }

    /// <summary>
    /// Передаёт ограниченное изменение серверного выбора и версии экспорта.
    /// </summary>
    [Fact]
    public async Task BatchedReview_RejectsAmbiguousSelectionAndQueuesVersionedExport()
    {
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);
        await AuthorizeChangesAsync(client);

        var requestId = Guid.NewGuid();
        string path = $"{JobsPath}/{_jobId:D}/review/selection";

        using HttpResponseMessage ambiguous = await client.PostAsJsonAsync(
            path,
            new
            {
                requestId,
                revision = 1,
                version = 2,
                mode = "all",
                changes = new[] { new { id = 30001L, selected = true } }
            });

        Assert.Equal(
            HttpStatusCode.BadRequest,
            ambiguous.StatusCode);
        Assert.Null(large.LastSelection);

        using HttpResponseMessage missingSelected = await client.PostAsJsonAsync(
            path,
            new
            {
                requestId,
                revision = 1,
                version = 2,
                changes = new[] { new { id = 30001L } }
            });

        Assert.Equal(
            HttpStatusCode.BadRequest,
            missingSelected.StatusCode);
        Assert.Null(large.LastSelection);

        using HttpResponseMessage duplicate = await client.PostAsJsonAsync(
            path,
            new
            {
                requestId,
                revision = 1,
                version = 2,
                changes = new[]
                {
                    new { id = 30001L, selected = true },
                    new { id = 30001L, selected = false }
                }
            });

        using HttpResponseMessage multiple = await client.PostAsJsonAsync(
            path,
            new
            {
                requestId,
                revision = 1,
                version = 2,
                changes = new[]
                {
                    new { id = 30001L, selected = true },
                    new { id = 30002L, selected = false }
                }
            });

        Assert.Equal(
            HttpStatusCode.BadRequest,
            duplicate.StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            multiple.StatusCode);
        Assert.Null(large.LastSelection);

        using HttpResponseMessage applied = await client.PostAsJsonAsync(
            path,
            new
            {
                requestId,
                revision = 1,
                version = 2,
                changes = new[] { new { id = 30001L, selected = false } }
            });

        Assert.Equal(
            HttpStatusCode.OK,
            applied.StatusCode);
        Assert.Equal(
            30001L,
            Assert.Single(large.LastSelection!.Changes!).Id);

        using HttpResponseMessage category = await client.PostAsJsonAsync(
            path,
            new
            {
                requestId = Guid.NewGuid(),
                revision = 1,
                version = 3,
                category = 2,
                categorySelected = false
            });

        Assert.Equal(
            HttpStatusCode.OK,
            category.StatusCode);
        Assert.Equal(
            EntityCategory.Email,
            large.LastSelection?.Category);
        Assert.False(large.LastSelection?.CategorySelected);

        using HttpResponseMessage queued = await client.PostAsJsonAsync(
            $"{JobsPath}/{_jobId:D}/review/export",
            new { version = 10L, reviewRevision = 1L, selectionVersion = 3L });

        Assert.Equal(
            HttpStatusCode.Accepted,
            queued.StatusCode);
        Assert.Equal(
            new WorkflowLargeExportRequest(10, 1, 3),
            large.LastExport);
        Assert.Equal(
            _owner,
            large.LastOwner);
    }

    /// <summary>
    /// Возвращает авторизованный поток с поддержкой диапазонов и запрещает чужое скачивание.
    /// </summary>
    [Fact]
    public async Task StreamedArtifact_SupportsRangesWithoutCacheAndRejectsOtherOwner()
    {
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);

        string path = $"{JobsPath}/{_jobId:D}/artifacts/export";

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            path);
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(1, 2);

        using HttpResponseMessage response = await client.SendAsync(request);
        byte[] content = await response.Content.ReadAsByteArrayAsync();

        Assert.Equal(
            HttpStatusCode.PartialContent,
            response.StatusCode);
        Assert.Equal(
            new byte[] { 66, 67 },
            content);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(
            "attachment",
            response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal(
            "\"immutable-artifact\"",
            response.Headers.ETag?.Tag);

        using HttpClient other = host.GetTestClient();
        other.BaseAddress = new Uri("https://example.test");
        other.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=other");

        using HttpResponseMessage forbidden = await other.GetAsync(path);

        Assert.Equal(
            HttpStatusCode.NotFound,
            forbidden.StatusCode);
        Assert.True(forbidden.Headers.CacheControl?.NoStore);
    }

    /// <summary>
    /// Не ограничивает последовательные части устаревшим лимитом открытия загрузки.
    /// </summary>
    [Fact]
    public async Task UploadChunk_UsesIndependentRateBudget()
    {
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);
        await AuthorizeChangesAsync(client);

        byte[] bytes = [65];
        string digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        client.DefaultRequestHeaders.Add(
            "X-Chunk-SHA256",
            digest);

        string path = $"{UploadsPath}/{LargeWorkflowFake.UploadId:D}/chunks/0";

        // Повторы одной части безопасны и не расходуют лимит создания новой загрузки.
        for (int index = 0; index < 13; index++)
        {
            using ByteArrayContent chunk = ChunkContent(bytes);
            using HttpResponseMessage response = await client.PutAsync(
                path,
                chunk);

            Assert.Equal(
                HttpStatusCode.OK,
                response.StatusCode);
        }

        Assert.Equal(
            13,
            large.ChunkCalls);
    }

    /// <summary>
    /// Отказывает стороннему владельцу в чтении манифеста загрузки и отмене её частей.
    /// </summary>
    [Fact]
    public async Task UploadStatus_OtherOwnerCannotReadOrAbort()
    {
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=other");

        string path = $"{UploadsPath}/{LargeWorkflowFake.UploadId:D}";

        using HttpResponseMessage status = await client.GetAsync(path);
        await AuthorizeChangesAsync(client);
        using HttpResponseMessage abort = await client.DeleteAsync(path);

        Assert.Equal(
            HttpStatusCode.NotFound,
            status.StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            abort.StatusCode);
        Assert.True(status.Headers.CacheControl?.NoStore);
        Assert.True(abort.Headers.CacheControl?.NoStore);
    }

    /// <summary>
    /// Пустой идентификатор не попадает в хранилище и получает обычный приватный 404.
    /// </summary>
    [Fact]
    public async Task EmptyResourceIds_AreRejectedBeforeService()
    {
        var large = new LargeWorkflowFake();
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);

        string emptyJob = $"{JobsPath}/{Guid.Empty:D}";
        string emptyUpload = $"{UploadsPath}/{Guid.Empty:D}";

        using HttpResponseMessage metadata = await client.GetAsync($"{emptyJob}/metadata");
        using HttpResponseMessage findings = await client.GetAsync($"{emptyJob}/review/findings");
        using HttpResponseMessage status = await client.GetAsync(emptyUpload);
        using HttpResponseMessage noCsrf = await client.PostAsync($"{emptyUpload}/complete", null);

        Assert.Equal(
            HttpStatusCode.NotFound,
            metadata.StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            findings.StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            status.StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            noCsrf.StatusCode);

        await AuthorizeChangesAsync(client);

        using HttpResponseMessage complete = await client.PostAsync($"{emptyUpload}/complete", null);
        using HttpResponseMessage delete = await client.DeleteAsync(emptyUpload);
        using HttpResponseMessage export = await client.PostAsJsonAsync(
            $"{emptyJob}/review/export",
            new { version = 1L, reviewRevision = 1L, selectionVersion = 1L });

        Assert.Equal(
            HttpStatusCode.NotFound,
            complete.StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            delete.StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            export.StatusCode);
        Assert.Equal(
            Guid.Empty,
            large.LastOwner);
        Assert.Null(large.LastFilter);
        Assert.Null(large.LastExport);
        Assert.True(metadata.Headers.CacheControl?.NoStore);
    }

    /// <summary>
    /// Не позволяет параллельно читать неограниченное число манифестов загрузок одного владельца.
    /// </summary>
    [Fact]
    public async Task UploadListAndStatus_ShareHeavyOwnerLimit()
    {
        var large = new LargeWorkflowFake { BlockUploadReads = true };
        await using WebApplication host = await CreateHostAsync(
            new WorkflowFake(),
            large: large);
        using HttpClient client = CreateOwnerClient(host);

        Task<HttpResponseMessage> list = client.GetAsync(UploadsPath);
        Task<HttpResponseMessage> status = client.GetAsync($"{UploadsPath}/{LargeWorkflowFake.UploadId:D}");

        try
        {
            await large.UploadReadsEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            using HttpResponseMessage rejected = await client.GetAsync($"{JobsPath}/{_jobId:D}/metadata");

            Assert.Equal(
                HttpStatusCode.TooManyRequests,
                rejected.StatusCode);
            Assert.NotNull(rejected.Headers.RetryAfter);
        }
        finally
        {
            large.ReleaseUploadReads.TrySetResult();
            using HttpResponseMessage listed = await list;
            using HttpResponseMessage read = await status;

            Assert.Equal(
                HttpStatusCode.OK,
                listed.StatusCode);
            Assert.Equal(
                HttpStatusCode.OK,
                read.StatusCode);
        }
    }

    /// <summary>
    /// Получает клиент текущего владельца с тестовой HTTPS-сессией.
    /// </summary>
    private static HttpClient CreateOwnerClient(WebApplication host)
    {
        HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=owner");

        return client;
    }

    /// <summary>
    /// Добавляет действующую пару CSRF cookie и заголовка.
    /// </summary>
    private static async Task AuthorizeChangesAsync(HttpClient client)
    {
        string token = await AddCsrfAsync(client);
        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            token);
    }

    /// <summary>
    /// Создаёт необработанную двоичную часть с известной длиной.
    /// </summary>
    private static ByteArrayContent ChunkContent(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");

        return content;
    }

    private sealed class LargeWorkflowFake : IWorkflowTransferService, IWorkflowReviewService
    {
        public static Guid UploadId { get; } = Guid.Parse("36f4a52f-fec3-494e-a10c-d9596230a2ce");

        private static readonly WorkflowReviewState _review = new(
            1,
            2,
            250_000,
            249_999,
            "custom",
            5);

        private int _uploadReadCount;

        public bool BlockUploadReads { get; init; }
        public TaskCompletionSource UploadReadsEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseUploadReads { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Guid LastOwner { get; private set; }
        public int BeginCalls { get; private set; }
        public int ChunkCalls { get; private set; }
        public long LastOffset { get; private set; }
        public byte[]? LastChunk { get; private set; }
        public string? LastDigest { get; private set; }
        public WorkflowUploadStartRequest? LastUpload { get; private set; }
        public WorkflowReviewFilter? LastFilter { get; private set; }
        public WorkflowReviewSelectionCommand? LastSelection { get; private set; }
        public WorkflowLargeExportRequest? LastExport { get; private set; }

        public Task<Result<WorkflowUploadStatus, OperationError>> BeginAsync(
            Guid ownerId,
            WorkflowUploadStartRequest request,
            CancellationToken token)
        {
            LastOwner = ownerId;
            LastUpload = request;
            BeginCalls++;

            return Task.FromResult<Result<WorkflowUploadStatus, OperationError>>(Status());
        }

        public async Task<IReadOnlyList<WorkflowUploadStatus>> ListAsync(
            Guid ownerId,
            CancellationToken token)
        {
            await WaitForUploadReadAsync(token);

            return ownerId == _owner ? [Status()] : [];
        }

        public async Task<Result<WorkflowUploadStatus, OperationError>> GetAsync(
            Guid ownerId,
            Guid uploadId,
            CancellationToken token)
        {
            await WaitForUploadReadAsync(token);

            return ownerId == _owner && uploadId == UploadId
                ? Status()
                : new OperationError(
                    "anonymization.not_found",
                    "Недоступно.");
        }

        public async Task<Result<WorkflowUploadStatus, OperationError>> PutChunkAsync(
            Guid ownerId,
            Guid uploadId,
            long offset,
            long contentLength,
            string sha256,
            Stream content,
            CancellationToken token)
        {
            LastOwner = ownerId;
            LastOffset = offset;
            LastDigest = sha256;
            ChunkCalls++;

            using var buffer = new MemoryStream();
            await content.CopyToAsync(
                buffer,
                token);
            LastChunk = buffer.ToArray();

            Assert.Equal(
                contentLength,
                LastChunk.LongLength);

            return Status();
        }

        public Task<Result<WorkflowJobSummary, OperationError>> CompleteAsync(
            Guid ownerId,
            Guid uploadId,
            CancellationToken token)
        {
            return Task.FromResult<Result<WorkflowJobSummary, OperationError>>(WorkflowFake.Summary);
        }

        public Task<Result<bool, OperationError>> AbortAsync(
            Guid ownerId,
            Guid uploadId,
            CancellationToken token)
        {
            return Task.FromResult<Result<bool, OperationError>>(ownerId == _owner && uploadId == UploadId);
        }

        public Task<Result<WorkflowJobMetadata, OperationError>> GetMetadataAsync(
            Guid ownerId,
            Guid jobId,
            CancellationToken token)
        {
            LastOwner = ownerId;

            return Task.FromResult<Result<WorkflowJobMetadata, OperationError>>(new WorkflowJobMetadata(
                WorkflowFake.Summary,
                "table.csv",
                true,
                false,
                true,
                0,
                true,
                _review));
        }

        public Task<Result<WorkflowReviewPage, OperationError>> GetFindingsAsync(
            Guid ownerId,
            Guid jobId,
            WorkflowReviewFilter filter,
            CancellationToken token)
        {
            LastOwner = ownerId;
            LastFilter = filter;

            return Task.FromResult<Result<WorkflowReviewPage, OperationError>>(new WorkflowReviewPage(
                [],
                null,
                0,
                _review));
        }

        public Task<Result<WorkflowReviewSegmentPage, OperationError>> GetSegmentsAsync(
            Guid ownerId,
            Guid jobId,
            WorkflowReviewSegmentQuery query,
            CancellationToken token)
        {
            return Task.FromResult<Result<WorkflowReviewSegmentPage, OperationError>>(new WorkflowReviewSegmentPage(
                [],
                null,
                0,
                _review));
        }

        public Task<Result<WorkflowReviewText, OperationError>> GetTextAsync(
            Guid ownerId,
            Guid jobId,
            WorkflowReviewTextQuery query,
            CancellationToken token)
        {
            return Task.FromResult<Result<WorkflowReviewText, OperationError>>(new WorkflowReviewText(
                query.SegmentIndex,
                query.Start,
                "test",
                4));
        }

        public Task<Result<WorkflowReviewState, OperationError>> ApplySelectionAsync(
            Guid ownerId,
            Guid jobId,
            WorkflowReviewSelectionCommand command,
            CancellationToken token)
        {
            LastOwner = ownerId;
            LastSelection = command;

            return Task.FromResult<Result<WorkflowReviewState, OperationError>>(_review);
        }

        public Task<Result<WorkflowManualReviewResult, OperationError>> AddManualAsync(
            Guid ownerId,
            Guid jobId,
            WorkflowManualRangeCommand command,
            CancellationToken token)
        {
            var item = new WorkflowReviewItem(
                1,
                command.SegmentIndex,
                command.Start,
                command.Length,
                command.Category,
                true,
                false,
                "",
                command.Start);

            return Task.FromResult<Result<WorkflowManualReviewResult, OperationError>>(new WorkflowManualReviewResult(
                _review,
                item));
        }

        public Task<Result<WorkflowJobSummary, OperationError>> QueueExportAsync(
            Guid ownerId,
            Guid jobId,
            WorkflowLargeExportRequest request,
            CancellationToken token)
        {
            LastOwner = ownerId;
            LastExport = request;

            return Task.FromResult<Result<WorkflowJobSummary, OperationError>>(WorkflowFake.Summary);
        }

        public Task<Result<WorkflowArtifactDownload, OperationError>> OpenDownloadAsync(
            Guid ownerId,
            Guid jobId,
            string kind,
            CancellationToken token)
        {
            Result<WorkflowArtifactDownload, OperationError> result = ownerId == _owner && jobId == _jobId
                ? new WorkflowArtifactDownload(
                    "export.csv",
                    new MemoryStream([65, 66, 67, 68]),
                    4,
                    "immutable-artifact")
                : new OperationError(
                    "anonymization.not_found",
                    "Недоступно.");

            return Task.FromResult(result);
        }

        private async Task WaitForUploadReadAsync(CancellationToken token)
        {
            if (!BlockUploadReads)
            {
                return;
            }

            if (Interlocked.Increment(ref _uploadReadCount) == 2)
            {
                UploadReadsEntered.TrySetResult();
            }

            await ReleaseUploadReads.Task.WaitAsync(token);
        }

        private static WorkflowUploadStatus Status()
        {
            return new WorkflowUploadStatus(
                UploadId,
                "table.csv",
                1_073_741_824,
                0,
                4 * 1024 * 1024,
                DateTimeOffset.UtcNow.AddHours(1),
                "analysis",
                null,
                null,
                false,
                null,
                []);
        }
    }
}
