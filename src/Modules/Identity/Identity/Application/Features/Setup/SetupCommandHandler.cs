using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Common;
using Anonymizer.Identity.Domain.Exceptions;
using Anonymizer.Identity.Domain.Roles;
using Anonymizer.Identity.Domain.Users;

using FluentValidation;
using FluentValidation.Results;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Обрабатывает команду первичной настройки: создаёт первого администратора, пока пользователей нет.
/// </summary>
/// <remarks>
/// Обработчик валидирует входные данные и вызывает <see cref="IInitialSetupService"/>.<br/>
/// Транзакцией, блокировкой таблицы пользователей и сохранением управляет сервис внутри<br/>
/// инфраструктуры Identity; Application не открывает транзакцию и не зависит от EF Core.<br/>
/// Сессия не создаётся: после setup клиент отдельно вызывает login.
/// </remarks>
public sealed class SetupCommandHandler : ICommandHandler<SetupCommand, SetupResult>
{
    private readonly IValidator<SetupCommand> _validator;
    private readonly IInitialSetupService _setup;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт обработчик команды первичной настройки.
    /// </summary>
    /// <param name="validator">Валидатор входных данных команды.</param>
    /// <param name="setup">Порт атомарного создания первого администратора.</param>
    /// <param name="timeProvider">Источник текущего момента времени для создания учётной записи.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public SetupCommandHandler(
        IValidator<SetupCommand> validator,
        IInitialSetupService setup,
        TimeProvider timeProvider)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // Сохраняем порты и источник времени: конкретные реализации подставляет DI-контейнер.
        _validator = validator;
        _setup = setup;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Асинхронно выполняет первичную настройку и создаёт первого администратора.
    /// </summary>
    /// <param name="command">Команда с email и паролем будущего администратора.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see cref="UserDto"/> созданного администратора, <see cref="SetupAlreadyInitialized"/> при уже существующих пользователях<br/>
    /// или <see cref="ValidationFailed"/> при некорректном вводе.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> равен <see langword="null"/>.</exception>
    /// <exception cref="IdentityDomainException">
    /// Созданная учётная запись не содержит email.<br/>
    /// Код ошибки — <see cref="IdentityDomainErrorCode.InvalidEmail"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    public async Task<SetupResult> HandleAsync(SetupCommand command, CancellationToken cancellationToken)
    {
        // Проверяем контракт вызова до валидации и любых обращений к БД.
        ArgumentNullException.ThrowIfNull(command);

        // Заранее отменённый вызов не должен доходить до валидации и создания администратора.
        cancellationToken.ThrowIfCancellationRequested();

        // Валидируем формат и длину полей; при ошибках не вызываем сервис и не создаём пользователя.
        ValidationResult validation = await _validator.ValidateAsync(command, cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return ValidationFailed.From(validation.Errors);
        }

        // Фиксируем момент создания до вызова сервиса; транзакцию и блокировку открывает сам сервис.
        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();

        // Сервис атомарно пытается создать администратора; null означает, что пользователи уже существуют.
        User? administrator = await _setup
            .TryCreateAdministratorAsync(command.Email, command.Password, createdAtUtc, cancellationToken)
            .ConfigureAwait(false);
        if (administrator is null)
        {
            // Ожидаемый исход: транзакция и необходимый откат уже выполнены внутри сервиса.
            return new SetupAlreadyInitialized();
        }

        // Проверяем email созданной учётной записи до возврата результата клиенту.
        string? email = administrator.Email;
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidEmail,
                "Учётная запись администратора не содержит email.");
        }

        // Возвращаем снимок созданного администратора; неявное преобразование в union выполнит компилятор.
        return new UserDto(administrator.Id, email, UserRole.Admin);
    }
}
