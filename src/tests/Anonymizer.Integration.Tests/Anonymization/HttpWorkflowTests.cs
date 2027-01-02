using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;

using Anonymizer.Anonymization.Application.Abstractions.Workflow;
using Anonymizer.Anonymization.Presentation.DependencyInjection;
using Anonymizer.Anonymization.Presentation.Filters;
using Anonymizer.Anonymization.Presentation.Hubs;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions.Authentication;
using Anonymizer.Identity.Contracts.Authentication;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Infrastructure.DependencyInjection;
using Anonymizer.Identity.Presentation.DependencyInjection;

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

using Xunit;

namespace Anonymizer.Integration.Tests.Anonymization;

/// <summary>
/// Проверяет границы HTTP и SignalR рабочего процесса на настоящем сервере тестирования.
/// </summary>
[Trait("Category", "Integration")]
public sealed partial class HttpWorkflowTests
{
    private const string SessionCookie = "__Host-anonymizer.session";
    private const string JobsPath = "/api/anonymization/jobs";
    private static readonly Guid _owner = Guid.Parse("f95f170d-3ad7-4527-8110-013bb3d4207b");
    private static readonly Guid _other = Guid.Parse("d2198192-bdc6-4074-a299-a57840713c85");
    private static readonly Guid _jobId = Guid.Parse("2f1447d1-1567-4998-80b9-dde64b6acf98");
    private static readonly Guid _sessionId = Guid.Parse("ac8298a7-b33b-4e31-b88f-85e27fd1d530");

    /// <summary>
    /// Защищает чтение HTTPS-сессией, а также не допускает кеширования отказов.
    /// </summary>
    [Fact]
    public async Task GetJobs_RequiresHttpsAndSession()
    {
        await using WebApplication host = await CreateHostAsync(new WorkflowFake());
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");

        using HttpResponseMessage anonymous = await client.GetAsync(JobsPath);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.True(anonymous.Headers.CacheControl?.NoStore);

        using HttpClient insecureClient = host.GetTestClient();
        insecureClient.BaseAddress = new Uri("http://example.test");
        insecureClient.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=owner");

        using HttpResponseMessage insecure = await insecureClient.GetAsync(JobsPath);

        Assert.Equal(HttpStatusCode.Forbidden, insecure.StatusCode);
        Assert.True(insecure.Headers.CacheControl?.NoStore);
    }

    /// <summary>
    /// Сторонний владелец получает тот же ответ, что и при неизвестном идентификаторе.
    /// </summary>
    [Fact]
    public async Task GetDetail_OtherOwnerCannotReadDocument()
    {
        var workflow = new WorkflowFake();
        await using WebApplication host = await CreateHostAsync(workflow);
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=other");

        using HttpResponseMessage response = await client.GetAsync($"{JobsPath}/{_jobId:D}");
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(_other, workflow.LastOwner);
        Assert.Equal("anonymization.not_found", body.GetProperty("code").GetString());
        Assert.False(body.TryGetProperty(
            "segments",
            out _));
    }

    /// <summary>
    /// Пропускает multipart только после действительной проверки CSRF и Origin.
    /// </summary>
    [Fact]
    public async Task CreateJob_RequiresCsrfAndSameOrigin()
    {
        var workflow = new WorkflowFake();
        await using WebApplication host = await CreateHostAsync(workflow);
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=owner");

        using MultipartFormDataContent invalidForm = CreateForm("document.txt", [65]);
        using HttpResponseMessage rejected = await client.PostAsync(
            JobsPath,
            invalidForm);

        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Equal(0, workflow.CreateCalls);

        string token = await AddCsrfAsync(client);
        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            token);
        client.DefaultRequestHeaders.Add(
            "Origin",
            "https://evil.example.test");

        using MultipartFormDataContent crossOriginForm = CreateForm("document.txt", [65]);
        using HttpResponseMessage crossOrigin = await client.PostAsync(
            JobsPath,
            crossOriginForm);

        Assert.Equal(HttpStatusCode.Forbidden, crossOrigin.StatusCode);
        Assert.Equal(0, workflow.CreateCalls);

        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add(
            "Origin",
            "https://example.test");

        using MultipartFormDataContent form = CreateForm("document.txt", [65, 66]);
        using HttpResponseMessage accepted = await client.PostAsync(
            JobsPath,
            form);

        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.Equal(1, workflow.CreateCalls);
        Assert.Equal(_owner, workflow.LastOwner);
        Assert.True(accepted.Headers.CacheControl?.NoStore);
        Assert.Equal("document.txt", workflow.LastName);
        Assert.Equal(2, workflow.LastLength);
    }

    /// <summary>
    /// Проверяет передачу категорий из формы и отказ при неоднозначном выборе.
    /// </summary>
    [Fact]
    public async Task CreateJob_ValidatesAndForwardsCategories()
    {
        // Форма обычного документа должна сохранить явный отказ от начального скрытия.
        var workflow = new WorkflowFake();
        await using WebApplication host = await CreateHostAsync(workflow);
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add("Cookie", $"{SessionCookie}=owner");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await AddCsrfAsync(client));

        using MultipartFormDataContent form = CreateForm("document.txt", [65]);
        form.Add(new StringContent("[1,2]"), "analyzeCategories");
        form.Add(new StringContent("[]"), "hideCategories");
        using HttpResponseMessage response = await client.PostAsync(JobsPath, form);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(2, workflow.LastOptions!.AnalyzeCategories!.Length);
        Assert.Empty(workflow.LastOptions.HideCategories!);

        // Повтор поля и выбор категории вне поиска отклоняются до вызова сервиса.
        using MultipartFormDataContent invalid = CreateForm("document.txt", [65]);
        invalid.Add(new StringContent("[1]"), "analyzeCategories");
        invalid.Add(new StringContent("[2]"), "hideCategories");
        using HttpResponseMessage mismatch = await client.PostAsync(JobsPath, invalid);

        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);

        form.Add(new StringContent("[1]"), "hideCategories");
        using HttpResponseMessage duplicate = await client.PostAsync(JobsPath, form);

        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Equal(1, workflow.CreateCalls);
    }

    /// <summary>
    /// Проверяет границы размера и структуру формы загрузки.
    /// </summary>
    [Fact]
    public async Task CreateJob_BoundsAndValidatesMultipart()
    {
        var workflow = new WorkflowFake();
        await using WebApplication host = await CreateHostAsync(workflow);
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=owner");
        string token = await AddCsrfAsync(client);
        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            token);

        using MultipartFormDataContent badName = CreateForm("../document.txt", [65]);
        using HttpResponseMessage badNameResponse = await client.PostAsync(
            JobsPath,
            badName);
        Assert.Equal(HttpStatusCode.BadRequest, badNameResponse.StatusCode);

        using MultipartFormDataContent duplicate = CreateForm("document.txt", [65]);
        duplicate.Add(
            new ByteArrayContent([66]),
            "file",
            "extra.txt");
        using HttpResponseMessage duplicateResponse = await client.PostAsync(
            JobsPath,
            duplicate);
        Assert.Equal(HttpStatusCode.BadRequest, duplicateResponse.StatusCode);

        using MultipartFormDataContent tooLarge = CreateForm("document.txt", new byte[4 * 1024 * 1024 + 1]);
        using HttpResponseMessage tooLargeResponse = await client.PostAsync(
            JobsPath,
            tooLarge);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLargeResponse.StatusCode);
        Assert.Equal(0, workflow.CreateCalls);
    }

    /// <summary>
    /// Проверяет версию, числовые категории и безопасную загрузку владельцем.
    /// </summary>
    [Fact]
    public async Task ExportAndDownload_UseVerifiedOwnerAndSafeResponse()
    {
        var workflow = new WorkflowFake();
        await using WebApplication host = await CreateHostAsync(workflow);
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=owner");
        string token = await AddCsrfAsync(client);
        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            token);

        using HttpResponseMessage invalid = await client.PostAsJsonAsync(
            $"{JobsPath}/{_jobId:D}/export",
            new
            {
                version = 0,
                selections = Array.Empty<object>()
            });

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(0, workflow.ExportCalls);

        using HttpResponseMessage queued = await client.PostAsJsonAsync(
            $"{JobsPath}/{_jobId:D}/export",
            new
            {
                version = 1,
                selections = new[] { new { segmentIndex = 0, start = 1, length = 2, category = 1 } },
                ownerId = _other
            });

        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        Assert.Equal(1, workflow.ExportCalls);
        Assert.Equal(_owner, workflow.LastOwner);

        using HttpResponseMessage file = await client.GetAsync($"{JobsPath}/{_jobId:D}/download/export");

        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.True(file.Headers.CacheControl?.NoStore);
        Assert.Equal("attachment", file.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("application/octet-stream", file.Content.Headers.ContentType?.MediaType);
        Assert.Equal(new byte[] { 65, 66 }, await file.Content.ReadAsByteArrayAsync());
    }

    /// <summary>
    /// Проверяет защищённую подписку SignalR, ограниченный payload и отзыв текущей сессии.
    /// </summary>
    [Fact]
    public async Task Progress_RequestOwnerAndSessionAreRevalidated()
    {
        var workflow = new WorkflowFake();
        var session = new SessionFake();
        await using WebApplication host = await CreateHostAsync(workflow, session);
        WebSocketClient transport = host.GetTestServer().CreateWebSocketClient();
        transport.ConfigureRequest = request =>
        {
            request.Headers.Cookie = $"{SessionCookie}=owner";
            request.Headers.Origin = "https://example.test";
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using WebSocket socket = await transport.ConnectAsync(
            new Uri("wss://example.test/hubs/anonymization"),
            timeout.Token);

        await SendFrameAsync(socket, "{\"protocol\":\"json\",\"version\":1}", timeout.Token);
        JsonElement handshake = await ReadFrameAsync(socket, timeout.Token);
        Assert.False(handshake.TryGetProperty("error", out _));

        await SendFrameAsync(
            socket,
            $"{{\"type\":1,\"invocationId\":\"one\",\"target\":\"Subscribe\",\"arguments\":[\"{_jobId:D}\"]}}",
            timeout.Token);

        JsonElement subscription = await ReadFrameAsync(socket, timeout.Token);
        Assert.Equal(3, subscription.GetProperty("type").GetInt32());
        Assert.Equal(_jobId, subscription.GetProperty("result").GetProperty("id").GetGuid());

        IWorkflowProgressPublisher publisher = host.Services.GetRequiredService<IWorkflowProgressPublisher>();

        await publisher.PublishAsync(
            _owner,
            WorkflowFake.Summary with { Progress = 42, Version = 2 },
            timeout.Token);

        JsonElement signal = await ReadFrameAsync(socket, timeout.Token);
        Assert.Equal("Progress", signal.GetProperty("target").GetString());
        JsonElement progress = signal.GetProperty("arguments")[0];
        Assert.Equal(42, progress.GetProperty("progress").GetInt32());
        Assert.Equal(2, progress.GetProperty("version").GetInt64());
        Assert.False(progress.TryGetProperty("createdAt", out _));
        Assert.False(progress.TryGetProperty("segments", out _));

        session.Revoked = true;
        await publisher.PublishAsync(
            _owner,
            WorkflowFake.Summary with { Progress = 50, Version = 3 },
            timeout.Token);

        Assert.True(session.ValidationCalls >= 3);
        Assert.Empty(host.Services.GetRequiredService<WorkflowConnectionRegistry>().Find(_owner, _jobId));
    }

    /// <summary>
    /// Проверяет команды восстановления, отмены и удаления вместе с версиями и владельцем.
    /// </summary>
    [Fact]
    public async Task RestoreCancelDelete_UseExpectedContract()
    {
        var workflow = new WorkflowFake();
        await using WebApplication host = await CreateHostAsync(workflow);
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=owner");
        string token = await AddCsrfAsync(client);
        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            token);

        using MultipartFormDataContent missingVersion = CreateForm(
            "reply.txt",
            [65]);
        using HttpResponseMessage invalid = await client.PostAsync(
            $"{JobsPath}/{_jobId:D}/restore",
            missingVersion);

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(0, workflow.RestoreCalls);

        using MultipartFormDataContent upload = CreateForm(
            "reply.txt",
            [65, 66]);
        upload.Add(
            new StringContent("3"),
            "version");

        using HttpResponseMessage restore = await client.PostAsync(
            $"{JobsPath}/{_jobId:D}/restore",
            upload);

        Assert.Equal(HttpStatusCode.Accepted, restore.StatusCode);
        Assert.Equal(1, workflow.RestoreCalls);
        Assert.Equal(3, workflow.LastVersion);
        Assert.Equal(_owner, workflow.LastOwner);

        using HttpResponseMessage cancel = await client.PostAsJsonAsync(
            $"{JobsPath}/{_jobId:D}/cancel",
            new { version = 4 });

        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal(4, workflow.LastVersion);
        Assert.Equal(_owner, workflow.LastOwner);

        using HttpResponseMessage deleted = await client.DeleteAsync($"{JobsPath}/{_jobId:D}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(_owner, workflow.LastOwner);
    }

    /// <summary>
    /// Проверяет, что HTTP-этап согласования WebSocket также требует действительного CSRF.
    /// </summary>
    [Fact]
    public async Task Negotiate_RejectsMissingCsrfAndCrossOrigin()
    {
        await using WebApplication host = await CreateHostAsync(new WorkflowFake());
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=owner");

        const string negotiatePath = "/hubs/anonymization/negotiate?negotiateVersion=1";

        using HttpResponseMessage missing = await client.PostAsync(
            negotiatePath,
            null);

        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);

        string token = await AddCsrfAsync(client);
        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            token);
        client.DefaultRequestHeaders.Add(
            "Origin",
            "https://evil.example.test");

        using HttpResponseMessage foreign = await client.PostAsync(
            negotiatePath,
            null);

        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);

        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add(
            "Origin",
            "https://example.test");

        using HttpResponseMessage allowed = await client.PostAsync(
            negotiatePath,
            null);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.True(allowed.Headers.CacheControl?.NoStore);
    }

    /// <summary>
    /// Запрещает прямое WebSocket-подключение без доверенного Origin.
    /// </summary>
    [Fact]
    public async Task WebSocket_RejectsCrossOriginUpgrade()
    {
        await using WebApplication host = await CreateHostAsync(new WorkflowFake());
        WebSocketClient transport = host.GetTestServer().CreateWebSocketClient();
        transport.ConfigureRequest = request =>
        {
            request.Headers.Cookie = $"{SessionCookie}=owner";
            request.Headers.Origin = "https://evil.example.test";
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        await Assert.ThrowsAsync<InvalidOperationException>(() => transport.ConnectAsync(
            new Uri("wss://example.test/hubs/anonymization"),
            timeout.Token));
    }

    /// <summary>
    /// Не позволяет подписаться на задание чужого владельца даже по известному идентификатору.
    /// </summary>
    [Fact]
    public async Task Subscribe_OtherOwnerCannotReceiveProgress()
    {
        await using WebApplication host = await CreateHostAsync(new WorkflowFake());
        WebSocketClient transport = host.GetTestServer().CreateWebSocketClient();
        transport.ConfigureRequest = request =>
        {
            request.Headers.Cookie = $"{SessionCookie}=other";
            request.Headers.Origin = "https://example.test";
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using WebSocket socket = await transport.ConnectAsync(
            new Uri("wss://example.test/hubs/anonymization"),
            timeout.Token);

        await SendFrameAsync(
            socket,
            "{\"protocol\":\"json\",\"version\":1}",
            timeout.Token);
        JsonElement handshake = await ReadFrameAsync(
            socket,
            timeout.Token);

        Assert.False(handshake.TryGetProperty(
            "error",
            out _));

        await SendFrameAsync(
            socket,
            $"{{\"type\":1,\"invocationId\":\"one\",\"target\":\"Subscribe\",\"arguments\":[\"{_jobId:D}\"]}}",
            timeout.Token);

        JsonElement rejected = await ReadFrameAsync(
            socket,
            timeout.Token);

        Assert.Equal(3, rejected.GetProperty("type").GetInt32());
        Assert.Contains(
            "anonymization.not_found",
            rejected.GetProperty("error").GetString(),
            StringComparison.Ordinal);
        Assert.False(rejected.TryGetProperty(
            "result",
            out _));
        Assert.Empty(host.Services.GetRequiredService<WorkflowConnectionRegistry>().Find(_owner, _jobId));
        Assert.Empty(host.Services.GetRequiredService<WorkflowConnectionRegistry>().Find(_other, _jobId));
    }

    /// <summary>
    /// Не передаёт исходные сообщения ошибок прикладного слоя в HTTP-ответы.
    /// </summary>
    [Fact]
    public async Task CreateJob_MapsSafeCodeWithoutErrorDetails()
    {
        var workflow = new WorkflowFake
        {
            CreateError = new OperationError(
                "anonymization.pending_jobs_limit",
                "synthetic-private-value")
        };
        await using WebApplication host = await CreateHostAsync(workflow);
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=owner");
        string token = await AddCsrfAsync(client);
        client.DefaultRequestHeaders.Add(
            "X-CSRF-TOKEN",
            token);

        using MultipartFormDataContent form = CreateForm(
            "document.txt",
            [65]);
        using HttpResponseMessage response = await client.PostAsync(
            JobsPath,
            form);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        string body = await response.Content.ReadAsStringAsync();

        Assert.Contains(
            "anonymization.pending_jobs_limit",
            body,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "synthetic-private-value",
            body,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Ограничивает число подписок и частоту вызовов одного подключения.
    /// </summary>
    [Fact]
    public void ConnectionRegistry_RestrictsInvocationsAndSubscriptions()
    {
        var registry = new WorkflowConnectionRegistry(TimeProvider.System);
        var connection = new WorkflowConnection(
            "connection",
            new SessionHandleFake(),
            static () => { });

        Assert.True(registry.TryConnect(connection));

        for (int index = 0; index < 60; index++)
        {
            Assert.True(registry.TryInvoke(connection));
        }

        Assert.False(registry.TryInvoke(connection));

        for (int index = 0; index < 16; index++)
        {
            Assert.True(registry.TrySubscribe(
                connection,
                Guid.NewGuid()));
        }

        Assert.False(registry.TrySubscribe(
            connection,
            Guid.NewGuid()));
    }

    /// <summary>
    /// Допускает три параллельные передачи и ограничивает следующую в пределах владельца.
    /// </summary>
    [Fact]
    public void Uploads_ThreeConcurrentFiles_AreIsolatedByOwner()
    {
        // Жизненный цикл разрешения ограничен запросом одной порции.
        using var limiter = new WorkflowRequestLimiter();
        using RateLimitLease first = limiter.AcquireChunkSlot(_owner);
        using RateLimitLease second = limiter.AcquireChunkSlot(_owner);
        using RateLimitLease third = limiter.AcquireChunkSlot(_owner);
        using RateLimitLease excess = limiter.AcquireChunkSlot(_owner);
        using RateLimitLease independent = limiter.AcquireChunkSlot(_other);

        Assert.True(first.IsAcquired);
        Assert.True(second.IsAcquired);
        Assert.True(third.IsAcquired);
        Assert.False(excess.IsAcquired);
        Assert.True(independent.IsAcquired);
    }

    /// <summary>
    /// Ограничивает число одновременно расшифровываемых снимков для владельца и всего хоста.
    /// </summary>
    [Fact]
    public void HeavyRequests_RespectOwnerAndGlobalConcurrency()
    {
        using var limiter = new WorkflowRequestLimiter();
        using RateLimitLease ownerFirst = limiter.AcquireHeavyOwner(_owner);
        using RateLimitLease ownerSecond = limiter.AcquireHeavyOwner(_owner);
        using RateLimitLease ownerThird = limiter.AcquireHeavyOwner(_owner);
        using RateLimitLease otherFirst = limiter.AcquireHeavyOwner(_other);

        Assert.True(ownerFirst.IsAcquired);
        Assert.True(ownerSecond.IsAcquired);
        Assert.False(ownerThird.IsAcquired);
        Assert.True(otherFirst.IsAcquired);

        using RateLimitLease globalFirst = limiter.AcquireHeavySlot();
        using RateLimitLease globalSecond = limiter.AcquireHeavySlot();
        using RateLimitLease globalThird = limiter.AcquireHeavySlot();
        using RateLimitLease globalFourth = limiter.AcquireHeavySlot();
        using RateLimitLease globalFifth = limiter.AcquireHeavySlot();

        Assert.True(globalFirst.IsAcquired);
        Assert.True(globalSecond.IsAcquired);
        Assert.True(globalThird.IsAcquired);
        Assert.True(globalFourth.IsAcquired);
        Assert.False(globalFifth.IsAcquired);
    }

    /// <summary>
    /// Проверяет, что дорогой маршрут ограничен, а список метаданных остаётся доступен.
    /// </summary>
    [Fact]
    public async Task GetDetail_ConcurrentOwnerRequestsAreBounded()
    {
        var workflow = new WorkflowFake
        {
            DetailGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
        };
        await using WebApplication host = await CreateHostAsync(workflow);
        using HttpClient client = host.GetTestClient();
        client.BaseAddress = new Uri("https://example.test");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{SessionCookie}=owner");

        Task<HttpResponseMessage> first = client.GetAsync($"{JobsPath}/{_jobId:D}");
        Task<HttpResponseMessage> second = client.GetAsync($"{JobsPath}/{_jobId:D}");

        try
        {
            await workflow.TwoDetailsEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            using HttpResponseMessage limited = await client.GetAsync($"{JobsPath}/{_jobId:D}");
            using HttpResponseMessage list = await client.GetAsync(JobsPath);

            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.True(limited.Headers.CacheControl?.NoStore);
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        }
        finally
        {
            workflow.DetailGate.TrySetResult();

            using HttpResponseMessage firstResponse = await first;
            using HttpResponseMessage secondResponse = await second;

            Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
            Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        }
    }

    private static async Task<WebApplication> CreateHostAsync(
        WorkflowFake workflow,
        SessionFake? session = null,
        LargeWorkflowFake? large = null)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing"
        });

        builder.WebHost.UseTestServer();

        builder.Services.AddIdentityModule("Host=localhost;Database=unused;Port=1");
        builder.Services.AddIdentityAuthentication();
        builder.Services.AddIdentityPresentation();
        builder.Services.AddAnonymizationPresentation();
        builder.Services.AddSingleton<ISessionValidator>(session ?? new SessionFake());
        builder.Services.AddSingleton<IAnonymizationWorkflowService>(workflow);

        if (large is not null)
        {
            builder.Services.AddSingleton<IWorkflowTransferService>(large);
            builder.Services.AddSingleton<IWorkflowReviewService>(large);
        }

        WebApplication app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAnonymizationRequestProtection();
        app.UseAuthorization();
        app.MapGet(
            "/api/auth/csrf",
            (HttpContext http, IAntiforgery antiforgery) => Results.Ok(new { token = antiforgery.GetAndStoreTokens(http).RequestToken }));
        app.MapAnonymizationEndpoints();

        await app.StartAsync();

        return app;
    }

    private static MultipartFormDataContent CreateForm(
        string fileName,
        byte[] content)
    {
        var form = new MultipartFormDataContent();
        form.Add(
            new ByteArrayContent(content),
            "file",
            fileName);

        return form;
    }

    private static async Task<string> AddCsrfAsync(HttpClient client)
    {
        using HttpResponseMessage response = await client.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();

        var csrf = SetCookieHeaderValue.Parse(Assert.Single(response.Headers.GetValues("Set-Cookie")));
        string session = Assert.Single(client.DefaultRequestHeaders.GetValues("Cookie"));
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add(
            "Cookie",
            $"{session}; {csrf.Name.Value}={csrf.Value.Value}");

        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>();

        return Assert.IsType<string>(body.GetProperty("token").GetString());
    }

    private static Task SendFrameAsync(
        WebSocket socket,
        string message,
        CancellationToken cancellationToken)
    {
        byte[] payload = Encoding.UTF8.GetBytes(message + "\u001e");

        return socket.SendAsync(
            new ArraySegment<byte>(payload),
            WebSocketMessageType.Text,
            true,
            cancellationToken);
    }

    private static async Task<JsonElement> ReadFrameAsync(
        WebSocket socket,
        CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[4096];
        using var content = new MemoryStream();
        WebSocketReceiveResult result;

        do
        {
            result = await socket.ReceiveAsync(
                new ArraySegment<byte>(buffer),
                cancellationToken);
            Assert.Equal(WebSocketMessageType.Text, result.MessageType);

            content.Write(
                buffer,
                0,
                result.Count);
        }
        while (!result.EndOfMessage);

        string frame = Encoding.UTF8.GetString(content.ToArray());
        using var document = JsonDocument.Parse(frame.TrimEnd('\u001e'));

        return document.RootElement.Clone();
    }

    private sealed class SessionHandleFake : IIdentitySessionHandle
    {
        public Guid UserId => _owner;

        public Guid SessionId => _sessionId;

        public Task<bool> IsActiveAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult(true);
        }
    }

    private sealed class SessionFake : ISessionValidator
    {
        public bool Revoked { get; set; }
        public int ValidationCalls { get; private set; }

        public Task<Result<ValidatedSession, OperationError>> ValidateAsync(
            string? token,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidationCalls++;

            Result<ValidatedSession, OperationError> result = token switch
            {
                "owner" when !Revoked => new ValidatedSession(_owner, _sessionId, UserRole.User),
                "other" => new ValidatedSession(_other, _sessionId, UserRole.User),
                _ => new OperationError("identity.invalid_session", "Сессия недействительна.")
            };

            return Task.FromResult(result);
        }
    }

    private sealed class WorkflowFake : IAnonymizationWorkflowService
    {
        private int _detailCalls;
        public static WorkflowJobSummary Summary { get; } = new(
            _jobId,
            WorkflowStage.Review,
            100,
            1,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            null);

        public Guid LastOwner { get; private set; }
        public string? LastName { get; private set; }
        public int LastLength { get; private set; }
        public TaskCompletionSource? DetailGate { get; init; }
        public TaskCompletionSource TwoDetailsEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public WorkflowAnalysisOptions? LastOptions { get; private set; }
        public int CreateCalls { get; private set; }
        public OperationError? CreateError { get; init; }
        public int ExportCalls { get; private set; }
        public int RestoreCalls { get; private set; }
        public long LastVersion { get; private set; }

        public Task<Result<WorkflowJobSummary, OperationError>> CreateAsync(
            Guid ownerId,
            string fileName,
            byte[] content,
            WorkflowAnalysisOptions? options,
            CancellationToken token)
        {
            LastOwner = ownerId;
            LastOptions = options;
            LastName = fileName;
            LastLength = content.Length;
            CreateCalls++;

            Result<WorkflowJobSummary, OperationError> result = CreateError is null
                ? Summary
                : CreateError;

            return Task.FromResult(result);
        }

        public Task<IReadOnlyList<WorkflowJobSummary>> ListAsync(
            Guid ownerId,
            CancellationToken token)
        {
            LastOwner = ownerId;

            IReadOnlyList<WorkflowJobSummary> items = ownerId == _owner ? [Summary] : [];

            return Task.FromResult(items);
        }

        public async Task<Result<WorkflowJobDetail, OperationError>> GetAsync(
            Guid ownerId,
            Guid id,
            CancellationToken token)
        {
            LastOwner = ownerId;
            if (DetailGate is not null)
            {
                if (Interlocked.Increment(ref _detailCalls) == 2)
                {
                    TwoDetailsEntered.TrySetResult();
                }

                await DetailGate.Task.WaitAsync(token);
            }

            Result<WorkflowJobDetail, OperationError> detail = ownerId == _owner && id == _jobId
                ? new WorkflowJobDetail(Summary, "document.txt", [new WorkflowSegment(0, "private text")], [], true, false)
                : new OperationError("anonymization.not_found", "Недоступно.");

            return detail;
        }

        public Task<Result<WorkflowJobSummary, OperationError>> QueueExportAsync(
            Guid ownerId,
            Guid id,
            long version,
            IReadOnlyList<WorkflowSelection> selections,
            CancellationToken token)
        {
            LastOwner = ownerId;
            ExportCalls++;

            return Task.FromResult<Result<WorkflowJobSummary, OperationError>>(Summary);
        }

        public Task<Result<WorkflowJobSummary, OperationError>> QueueRestoreAsync(
            Guid ownerId,
            Guid id,
            long version,
            string fileName,
            byte[] content,
            CancellationToken token)
        {
            LastOwner = ownerId;
            LastName = fileName;
            LastVersion = version;
            RestoreCalls++;

            return Task.FromResult<Result<WorkflowJobSummary, OperationError>>(Summary);
        }

        public Task<Result<WorkflowDownload, OperationError>> DownloadAsync(
            Guid ownerId,
            Guid id,
            string kind,
            CancellationToken token)
        {
            Result<WorkflowDownload, OperationError> file = ownerId == _owner && id == _jobId
                ? new WorkflowDownload("export.txt", [65, 66])
                : new OperationError("anonymization.not_found", "Недоступно.");

            return Task.FromResult(file);
        }

        public Task<Result<WorkflowJobSummary, OperationError>> CancelAsync(
            Guid ownerId,
            Guid id,
            long version,
            CancellationToken token)
        {
            LastOwner = ownerId;
            LastVersion = version;

            return Task.FromResult<Result<WorkflowJobSummary, OperationError>>(Summary);
        }

        public Task<Result<bool, OperationError>> DeleteAsync(
            Guid ownerId,
            Guid id,
            CancellationToken token)
        {
            LastOwner = ownerId;

            return Task.FromResult<Result<bool, OperationError>>(ownerId == _owner && id == _jobId);
        }
    }
}
