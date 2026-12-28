using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Errors;
using Anonymizer.Identity.Domain.Users.Rules;

using Microsoft.AspNetCore.Identity;

namespace Anonymizer.Identity.Domain.Users;

/// <summary>
/// Представляет учётную запись пользователя локального режима.
/// </summary>
/// <remarks>
/// Наследование от <see cref="IdentityUser{TKey}"/> является осознанным исключением для модуля<br/>
/// Identity: базовый класс предоставляет состояние учётной записи ASP.NET Core Identity, а<br/>
/// доменный слой добавляет активность, ФИО и правила входа.<br/>
/// Email остаётся логином и нормализуется <c>UserManager</c>; <see cref="IdentityUser{TKey}.UserName"/><br/>
/// хранит отдельный username с собственными правилами длины и символов.
/// </remarks>
public sealed class User : IdentityUser<Guid>
{
    /// <summary>
    /// Максимально допустимая длина email учётной записи.
    /// </summary>
    public const int MaxEmailLength = EmailRules.MaxLength;

    /// <summary>
    /// Минимально допустимая длина username.
    /// </summary>
    public const int MinUsernameLength = UsernameRules.MinLength;

    /// <summary>
    /// Максимально допустимая длина username.
    /// </summary>
    public const int MaxUsernameLength = UsernameRules.MaxLength;

    /// <summary>
    /// Максимально допустимая длина имени, фамилии и отчества.
    /// </summary>
    public const int MaxNameLength = PersonNameRules.MaxLength;

    /// <summary>
    /// Латинские буквы, цифры, точка, дефис и подчёркивание, допустимые в username.
    /// </summary>
    public const string AllowedUsernameCharacters = UsernameRules.AllowedCharacters;

    /// <summary>
    /// Возвращает признак активности учётной записи.
    /// </summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// Возвращает момент создания учётной записи в UTC.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }

    /// <summary>
    /// Возвращает имя пользователя.
    /// </summary>
    public string FirstName { get; private set; } = string.Empty;

    /// <summary>
    /// Возвращает фамилию пользователя.
    /// </summary>
    public string LastName { get; private set; } = string.Empty;

    /// <summary>
    /// Возвращает отчество пользователя или <see langword="null"/>, если оно не задано.
    /// </summary>
    public string? Patronymic { get; private set; }

    /// <summary>
    /// Создаёт пустую учётную запись для материализации EF Core и Identity.
    /// </summary>
    private User()
    {
        // Конструктор нужен EF Core и Identity для материализации; создание идёт через фабричный метод.
    }

    /// <summary>
    /// Создаёт активную учётную запись с email-логином, отдельным username и ФИО.
    /// </summary>
    /// <param name="email">Email пользователя; обрезается по краям и используется как логин.</param>
    /// <param name="username">Username для Identity; обрезается по краям и проверяется по правилам.</param>
    /// <param name="firstName">Имя пользователя; обрезается, пробелы внутри схлопываются.</param>
    /// <param name="lastName">Фамилия пользователя; обрезается, пробелы внутри схлопываются.</param>
    /// <param name="patronymic">
    /// Отчество пользователя или <see langword="null"/>; пустая или пробельная строка становится <see langword="null"/>.
    /// </param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <returns>
    /// <c>Result&lt;User, OperationError&gt;</c>: новая активная учётная запись с идентификатором версии 7<br/>
    /// или <see cref="OperationError"/> с кодом и текстом нарушенного правила профиля.
    /// </returns>
    /// <remarks>
    /// Ожидаемый невалидный профиль возвращается вариантом <see cref="OperationError"/> и не выражается<br/>
    /// исключением или <see langword="null"/>. Проверяются email, username, имя, фамилия и необязательное<br/>
    /// отчество; при нескольких нарушениях возвращается код первого проверенного правила.
    /// </remarks>
    public static Result<User, OperationError> Create(
        string email,
        string username,
        string firstName,
        string lastName,
        string? patronymic,
        DateTimeOffset createdAtUtc)
    {
        // Нормализуем email по общему правилу и проверяем обязательность до создания Identity-сущности.
        string trimmedEmail = EmailRules.Normalize(email);
        if (trimmedEmail.Length == 0)
        {
            return new OperationError(
                IdentityErrorCodes.InvalidEmail,
                "Email пользователя не может быть пустым.");
        }

        // Ограничиваем длину email согласованно со схемой БД и общим правилом.
        if (trimmedEmail.Length > EmailRules.MaxLength)
        {
            return new OperationError(
                IdentityErrorCodes.InvalidEmail,
                $"Email пользователя не может быть длиннее {EmailRules.MaxLength} символов.");
        }

        // Формат email проверяется тем же правилом, что FluentValidation и остальные сценарии.
        if (!EmailRules.IsValidFormat(trimmedEmail))
        {
            return new OperationError(
                IdentityErrorCodes.InvalidEmail,
                "Укажите корректный email.");
        }

        // Username нормализуем и проверяем длину вместе с разрешённым латинским набором символов.
        string trimmedUsername = UsernameRules.Normalize(username);
        if (!UsernameRules.IsValid(trimmedUsername))
        {
            return new OperationError(
                IdentityErrorCodes.InvalidUsername,
                $"Username должен содержать от {UsernameRules.MinLength} до {UsernameRules.MaxLength} символов "
                + "и состоять только из латинских букв, цифр, точки, дефиса и подчёркивания.");
        }

        // Имя обязательно: нормализуем пробелы и проверяем длину с допустимыми символами.
        string normalizedFirstName = PersonNameRules.Normalize(firstName);
        string? firstNameError = ValidateName(normalizedFirstName, required: true, "Имя");
        if (firstNameError is not null)
        {
            return new OperationError(IdentityErrorCodes.InvalidFirstName, firstNameError);
        }

        // Фамилия обязательна и проверяется по тем же правилам, что имя.
        string normalizedLastName = PersonNameRules.Normalize(lastName);
        string? lastNameError = ValidateName(normalizedLastName, required: true, "Фамилия");
        if (lastNameError is not null)
        {
            return new OperationError(IdentityErrorCodes.InvalidLastName, lastNameError);
        }

        // Отчество необязательно: пустое значение допустимо, заданное проверяется как имя и фамилия.
        string normalizedPatronymic = PersonNameRules.Normalize(patronymic);
        string? patronymicError = ValidateName(normalizedPatronymic, required: false, "Отчество");
        if (patronymicError is not null)
        {
            return new OperationError(IdentityErrorCodes.InvalidPatronymic, patronymicError);
        }

        // Создаём учётную запись с заданными идентификатором, полями профиля и активностью.
        return new User
        {
            Id = Guid.CreateVersion7(),
            Email = trimmedEmail,
            UserName = trimmedUsername,
            FirstName = normalizedFirstName,
            LastName = normalizedLastName,
            Patronymic = normalizedPatronymic.Length == 0 ? null : normalizedPatronymic,
            IsActive = true,
            CreatedAtUtc = createdAtUtc
        };
    }

    /// <summary>Устанавливает подготовленный хеш и обновляет версии учётных данных и записи.</summary>
    /// <param name="passwordHash">Непустой хеш нового пароля.</param>
    /// <exception cref="ArgumentException">Хеш отсутствует или состоит из пробелов.</exception>
    public void ChangePassword(string passwordHash)
    {
        // Новая версия учётных данных исключает выпуск сессии по старому снимку.
        ArgumentException.ThrowIfNullOrWhiteSpace(passwordHash);
        PasswordHash = passwordHash;
        SecurityStamp = Guid.NewGuid().ToString();

        // Устаревший экземпляр пользователя не должен перезаписать новый хеш.
        ConcurrencyStamp = Guid.NewGuid().ToString();
    }

    /// <summary>
    /// Проверяет, разрешён ли вход в учётную запись.
    /// </summary>
    /// <returns><see langword="true"/>, если учётная запись активна; иначе <see langword="false"/>.</returns>
    public bool CanSignIn()
    {
        // В локальном режиме вход запрещён только для деактивированной учётной записи.
        return IsActive;
    }

    /// <summary>
    /// Деактивирует учётную запись, запрещая последующий вход.
    /// </summary>
    /// <remarks>
    /// Операция идемпотентна: повторный вызов не изменяет состояние и не бросает исключение.<br/>
    /// Уже созданные сессии проверяются отдельно при каждом запросе и перестают действовать.
    /// </remarks>
    public void Deactivate()
    {
        // Снимаем признак активности; повторный вызов оставляет то же состояние.
        IsActive = false;
    }

    /// <summary>
    /// Проверяет нормализованное значение ФИО и возвращает текст причины отказа или <see langword="null"/>.
    /// </summary>
    /// <param name="normalized">Нормализованное значение, полученное из <see cref="PersonNameRules.Normalize"/>.</param>
    /// <param name="required">Обязательно ли непустое значение.</param>
    /// <param name="fieldName">Название поля для понятного текста причины.</param>
    /// <returns>Текст причины отказа или <see langword="null"/>, если значение допустимо.</returns>
    private static string? ValidateName(string normalized, bool required, string fieldName)
    {
        // Пустая строка допустима только для необязательного отчества; для обязательного поля сообщаем причину.
        if (normalized.Length == 0)
        {
            return required ? $"Поле «{fieldName}» не может быть пустым." : null;
        }

        // Проверяем верхнюю границу длины, чтобы текст причины точно объяснял ограничение.
        if (normalized.Length > PersonNameRules.MaxLength)
        {
            return $"{fieldName} не может быть длиннее {PersonNameRules.MaxLength} символов.";
        }

        // Проверяем допустимые символы общим правилом ФИО, сохраняя прежний текст причины для поля.
        bool charactersValid = required
            ? PersonNameRules.IsValidRequired(normalized)
            : PersonNameRules.IsValidOptional(normalized);
        if (!charactersValid)
        {
            return $"{fieldName} может содержать только буквы, пробелы, дефис и апостроф.";
        }

        // Значение прошло все проверки, поэтому отказа нет.
        return null;
    }

}
