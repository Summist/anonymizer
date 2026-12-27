using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.BuildingBlocks.DependencyInjection;

using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Anonymization.Infrastructure.DependencyInjection;

/// <summary>
/// Регистрирует сценарии модуля Anonymization в общем CQRS-конвейере.
/// </summary>
/// <remarks>
/// Модуль публикует только scoped <c>IPipeline&lt;TRequest, Result&lt;TResult, PipelineError&gt;&gt;</c>.<br/>
/// Обработчики, валидаторы и декораторы регистрируются общими расширениями BuildingBlocks.<br/>
/// Реальные детекторы и <c>IPermissionChecker</c> предоставляет вызывающее приложение или инфраструктура модуля.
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
    /// Потребитель обязан зарегистрировать хотя бы один <c>IEntityDetector</c>; пустой набор выявляется при разрешении конвейера.<br/>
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

        // Возвращаем коллекцию для цепочки дальнейших регистраций в хосте или тесте.
        return services;
    }
}
