using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Common;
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
    /// <see cref="ValidationFailed"/> при некорректном вводе или <see cref="InitialSetupFailed"/> при ожидаемом отказе сервиса.<br/>
    /// Отказ содержит причину: недопустимые email, username или ФИО либо ошибку <c>UserManager</c>.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="command"/> равен <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Сервис первичной настройки вернул вариант результата, неизвестный контракту <see cref="InitialSetupResult"/>.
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

        // Сервис атомарно пытается создать администратора и возвращает ожидаемый исход вариантом union-результата.
        InitialSetupResult setupResult = await _setup
            .TryCreateAdministratorAsync(
                command.Email,
                command.Username,
                command.Password,
                command.FirstName,
                command.LastName,
                command.Patronymic,
                createdAtUtc,
                cancellationToken)
            .ConfigureAwait(false);

        // Ожидаемый отказ UserManager или доменной проверки возвращаем вызывающему коду без исключения.
        if (setupResult.Value is InitialSetupFailed failed)
        {
            return failed;
        }

        // Пользователи уже существуют: возвращаем соответствующий исход для HTTP-границы.
        if (setupResult.Value is SetupAlreadyInitialized alreadyInitialized)
        {
            return alreadyInitialized;
        }

        // Защищает от нарушения контракта сервиса: любой другой исход должен быть созданной учётной записью.
        if (setupResult.Value is not User administrator)
        {
            throw new InvalidOperationException(
                "Сервис первичной настройки вернул неизвестный вариант результата.");
        }

        // Не отдаём DTO с пустыми обязательными полями: такой результат возможен только при нарушении инварианта.
        string? email = administrator.Email;
        if (string.IsNullOrWhiteSpace(email))
        {
            return new InitialSetupFailed(InitialSetupFailureReason.InvalidEmail);
        }

        string? username = administrator.UserName;
        if (string.IsNullOrWhiteSpace(username))
        {
            return new InitialSetupFailed(InitialSetupFailureReason.InvalidUsername);
        }

        string? firstName = administrator.FirstName;
        if (string.IsNullOrWhiteSpace(firstName))
        {
            return new InitialSetupFailed(InitialSetupFailureReason.InvalidFirstName);
        }

        string? lastName = administrator.LastName;
        if (string.IsNullOrWhiteSpace(lastName))
        {
            return new InitialSetupFailed(InitialSetupFailureReason.InvalidLastName);
        }

        // Отчество необязательно; пробельное значение нормализуем в null для единого снимка.
        string? patronymic = string.IsNullOrWhiteSpace(administrator.Patronymic)
            ? null
            : administrator.Patronymic;

        // Возвращаем снимок созданного администратора; неявное преобразование в union выполнит компилятор.
        return new UserDto(administrator.Id, email, username, UserRole.Admin, firstName, lastName, patronymic);
    }
}
