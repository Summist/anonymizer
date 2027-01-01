using Anonymizer.Anonymization.Application.Abstractions;
using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Infrastructure.Detection;
using Anonymizer.BuildingBlocks.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Anonymizer.Anonymization.Infrastructure.DependencyInjection;

/// <summary>
/// Регистрирует сценарии модуля Anonymization в общем CQRS-конвейере.
/// </summary>
/// <remarks>
/// Модуль публикует только scoped <c>IPipeline&lt;TRequest, Result&lt;TResult, PipelineError&gt;&gt;</c>.<br/>
/// Обработчики, валидаторы и декораторы регистрируются общими расширениями BuildingBlocks.<br/>
/// Модуль регистрирует локальные детекторы; <c>IPermissionChecker</c> предоставляет вызывающее приложение.
/// </remarks>
public static class AnonymizationServiceCollectionExtensions
{
    /// <summary>
    /// Добавляет сценарий сканирования текста с общей авторизацией, валидацией и адаптером результата.
    /// </summary>
    /// <param name="services">Коллекция сервисов приложения.</param>
    /// <returns>Та же коллекция сервисов для продолжения регистрации.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> равен <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// Сценарий уже зарегистрирован в коллекции или его политика доступа отсутствует либо некорректна.
    /// </exception>
    /// <remarks>
    /// Контейнер получает штатные детекторы; пустой набор выявляется при разрешении конвейера.<br/>
    /// Для защищённой политики хост также должен предоставить <c>IPermissionChecker</c>.<br/>
    /// Повторный вызов для того же сценария отклоняется общим механизмом регистрации конвейера.
    /// </remarks>
    public static IServiceCollection AddAnonymizationModule(this IServiceCollection services)
    {
        // Проверяем аргумент до обращения к коллекции, чтобы ошибка вызова была явной.
        ArgumentNullException.ThrowIfNull(services);

        // Сценарий имеет валидатор, поэтому регистрируем его через общий валидируемый конвейер запроса.
        services.AddValidatedQueryPipeline<
            ScanTextQuery, ScannedTextDto, ScanTextQueryHandler, ScanTextQueryValidator>();

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityDetector, ContactDetector>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityDetector, IdentifierDetector>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityDetector, BankDetector>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityDetector, DocumentDetector>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IEntityDetector, ContextualDetector>());

        // Возвращаем коллекцию для цепочки дальнейших регистраций в хосте или тесте.
        return services;
    }
}
