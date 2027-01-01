using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Infrastructure.DependencyInjection;
using Anonymizer.Anonymization.Tests.Application.Fakes;
using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.Pipeline;
using Anonymizer.BuildingBlocks.Results;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.DependencyInjection;

/// <summary>
/// Проверяет реальную композицию детекторов через публичный конвейер.
/// </summary>
public sealed class RealDetectionPipelineTests
{
    /// <summary>
    /// Проверяет поиск почты и даты штатными детекторами.
    /// </summary>
    [Fact]
    public async Task ScanText_RegisteredModule_ReturnsRealFindings()
    {
        var services = new ServiceCollection();

        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });
        services.AddAnonymizationModule();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        Assert.NotEmpty(scope.ServiceProvider.GetServices<IEntityDetector>());

        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>>();

        const string text = "Почта: test@example.test; дата: 31.12.2026.";

        Result<ScannedTextDto, PipelineError> result = await pipeline.ExecuteAsync(
            new ScanTextQuery(text),
            CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        Assert.Contains(
            dto.Findings,
            finding => finding.Category == EntityCategory.Email &&
                       finding.Start == text.IndexOf("test@example.test", StringComparison.Ordinal) &&
                       finding.Length == "test@example.test".Length);

        Assert.Contains(
            dto.Findings,
            finding => finding.Category == EntityCategory.Date &&
                       finding.Start == text.IndexOf("31.12.2026", StringComparison.Ordinal) &&
                       finding.Length == "31.12.2026".Length);
    }

    /// <summary>
    /// Проверяет сохранение находок на границе прежнего окна.
    /// </summary>
    [Fact]
    public async Task ScanText_RegisteredModule_HandlesLongTextWithoutDroppingFindingAtPriorWindowBoundary()
    {
        var services = new ServiceCollection();

        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });
        services.AddAnonymizationModule();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>>();

        const string email = "test@example.test";
        string text = new string(' ', WindowScanner.Step - 4) + email + " ";

        Result<ScannedTextDto, PipelineError> result = await pipeline.ExecuteAsync(
            new ScanTextQuery(text),
            CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        FindingDto finding = Assert.Single(
            dto.Findings,
            item => item.Category == EntityCategory.Email);

        Assert.Equal(WindowScanner.Step - 4, finding.Start);
        Assert.Equal(email.Length, finding.Length);
    }

    /// <summary>
    /// Проверяет, что штатная композиция покрывает каждую объявленную категорию.
    /// </summary>
    [Fact]
    public async Task ScanText_SyntheticFields_FindsAllDeclaredCategories()
    {
        const string text = """
            Телефон: +7 (000) 123-45-67;
            Почта: sample.user@example.test;
            ИНН: 9900000017;
            СНИЛС: 999-000-001 15;
            ОГРН № 1990000000010;
            ОГРНИП: 399000000000011;
            Паспорт: 99 99 000001;
            Расчётный счёт: 99999000000000000001;
            БИК: 049900001;
            Карта: 4000 0000 0000 0002;
            Дата рождения: 29.02.2000;
            Узел: 192.0.2.10;
            Договор № ТЕСТ-001;
            Госномер: А001АА 199;
            КПП: 9900AB001;
            Дата: 31.12.2026;
            Пароль: "example test value";
            Файл: https://drive.google.com/file/d/example/view;
            Кадастровый: 99:99:9999999:1;
            Логин: example_user;
            ФИО: Тестов Пример Примерович;
            Поставщик ООО «Модуль Тест»;
            Адрес: г. Тестоград, ул. Примерная, д. 17;
            """;

        var services = new ServiceCollection();

        services.AddSingleton<IPermissionChecker>(new FakePermissionChecker { IsAuthenticated = true });
        services.AddAnonymizationModule();

        using ServiceProvider provider = services.BuildServiceProvider();
        using IServiceScope scope = provider.CreateScope();

        IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>> pipeline =
            scope.ServiceProvider.GetRequiredService<IPipeline<ScanTextQuery, Result<ScannedTextDto, PipelineError>>>();

        Result<ScannedTextDto, PipelineError> result = await pipeline.ExecuteAsync(
            new ScanTextQuery(text),
            CancellationToken.None);

        ScannedTextDto dto = Assert.IsType<ScannedTextDto>(result.Value);

        EntityCategory[] categories = dto.Findings
            .Select(finding => finding.Category)
            .Distinct()
            .Order()
            .ToArray();

        Assert.Equal(
            Enum.GetValues<EntityCategory>(),
            categories);
    }
}
