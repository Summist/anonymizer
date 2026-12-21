using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Persistence;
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
/// Обработчик валидирует входные данные, открывает транзакцию через <see cref="IUnitOfWork"/><br/>
/// и вызывает <see cref="IInitialSetupService"/>, который выполняет блокировку и создание администратора<br/>
/// внутри этой транзакции. Сохранение и фиксацию выполняет <see cref="ITransactionScope.CommitAsync"/>.<br/>
/// Сессия не создаётся: после setup клиент отдельно вызывает login.
/// </remarks>
public sealed class SetupCommandHandler : ICommandHandler<SetupCommand, SetupResult>
{
    private readonly IValidator<SetupCommand> _validator;
    private readonly IInitialSetupService _setup;
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Создаёт обработчик команды первичной настройки.
    /// </summary>
    /// <param name="validator">Валидатор входных данных команды.</param>
    /// <param name="setup">Порт атомарного создания первого администратора.</param>
    /// <param name="unitOfWork">Единица работы для открытия и фиксации транзакции.</param>
    /// <param name="timeProvider">Источник текущего момента времени для создания учётной записи.</param>
    /// <exception cref="ArgumentNullException">Хотя бы одна зависимость равна <see langword="null"/>.</exception>
    public SetupCommandHandler(
        IValidator<SetupCommand> validator,
        IInitialSetupService setup,
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider)
    {
        // Проверяем зависимости до сохранения, чтобы ошибка конфигурации была явной.
        ArgumentNullException.ThrowIfNull(validator);
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(timeProvider);

        // Сохраняем порты и источник времени: конкретные реализации подставляет DI-контейнер.
        _validator = validator;
        _setup = setup;
        _unitOfWork = unitOfWork;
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

        // Заранее отменённый вызов не должен доходить до валидации и открытия транзакции.
        cancellationToken.ThrowIfCancellationRequested();

        // Валидируем формат и длину полей; при ошибках не открываем транзакцию и не создаём пользователя.
        ValidationResult validation = await _validator.ValidateAsync(command, cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return ValidationFailed.From(validation.Errors);
        }

        // Фиксируем момент создания до открытия транзакции, чтобы время не зависело от блокировки.
        DateTimeOffset createdAtUtc = _timeProvider.GetUtcNow();

        // Открываем транзакцию: InitialSetupService добавит пользователя и роль в её рамках.
        await using ITransactionScope scope = await _unitOfWork.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Атомарно пытаемся создать администратора; null означает, что пользователи уже существуют.
        User? administrator = await _setup
            .TryCreateAdministratorAsync(command.Email, command.Password, createdAtUtc, cancellationToken)
            .ConfigureAwait(false);
        if (administrator is null)
        {
            // Выходим без CommitAsync: await using откатит пустую транзакцию и освободит ресурсы.
            return new SetupAlreadyInitialized();
        }

        // Проверяем email созданной учётной записи до коммита, чтобы не зафиксировать несогласованные данные.
        string? email = administrator.Email;
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidEmail,
                "Учётная запись администратора не содержит email.");
        }

        // Формируем результат до фиксации: при ошибке транзакция будет откачена при освобождении области.
        var result = new UserDto(administrator.Id, email, UserRole.Admin);

        // Сохраняем изменения EF и фиксируем транзакцию только после успешного создания администратора.
        await scope.CommitAsync(cancellationToken).ConfigureAwait(false);

        // Возвращаем снимок администратора; неявное преобразование в union выполнит компилятор.
        return result;
    }
}
