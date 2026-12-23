using System.Text;

using Anonymizer.Identity.Domain.Exceptions;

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
    public const int MaxEmailLength = 320;

    /// <summary>
    /// Минимально допустимая длина username.
    /// </summary>
    public const int MinUsernameLength = 3;

    /// <summary>
    /// Максимально допустимая длина username.
    /// </summary>
    public const int MaxUsernameLength = 50;

    /// <summary>
    /// Максимально допустимая длина имени, фамилии и отчества.
    /// </summary>
    public const int MaxNameLength = 100;

    /// <summary>
    /// Латинские буквы, цифры, точка, дефис и подчёркивание, допустимые в username.
    /// </summary>
    public const string AllowedUsernameCharacters =
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-";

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
    /// <returns>Новая активная учётная запись с идентификатором версии 7.</returns>
    /// <exception cref="IdentityDomainException">
    /// Нарушен доменный инвариант одного из полей профиля.<br/>
    /// Коды ошибок — <see cref="IdentityDomainErrorCode.InvalidEmail"/>,
    /// <see cref="IdentityDomainErrorCode.InvalidUsername"/>,
    /// <see cref="IdentityDomainErrorCode.InvalidFirstName"/>,
    /// <see cref="IdentityDomainErrorCode.InvalidLastName"/> и
    /// <see cref="IdentityDomainErrorCode.InvalidPatronymic"/>.
    /// </exception>
    public static User Create(
        string email,
        string username,
        string firstName,
        string lastName,
        string? patronymic,
        DateTimeOffset createdAtUtc)
    {
        // Проверяем базовый доменный инвариант email до создания Identity-сущности.
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidEmail,
                "Email пользователя не может быть пустым.");
        }

        // Email обрезаем по краям и ограничиваем длиной, согласованной со схемой БД.
        string trimmedEmail = email.Trim();
        if (trimmedEmail.Length > MaxEmailLength)
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidEmail,
                $"Email пользователя не может быть длиннее {MaxEmailLength} символов.");
        }

        // Username обрезаем и проверяем длину вместе с разрешённым латинским набором символов.
        string trimmedUsername = username is null ? string.Empty : username.Trim();
        if (trimmedUsername.Length is < MinUsernameLength or > MaxUsernameLength
            || !trimmedUsername.All(AllowedUsernameCharacters.Contains))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidUsername,
                $"Username должен содержать от {MinUsernameLength} до {MaxUsernameLength} символов "
                + "и состоять только из латинских букв, цифр, точки, дефиса и подчёркивания.");
        }

        // Имя и фамилия обязательны; отчество необязательно и нормализуется в null при отсутствии.
        string normalizedFirstName = NormalizeAndValidateName(
            firstName,
            IdentityDomainErrorCode.InvalidFirstName,
            "Имя");
        string normalizedLastName = NormalizeAndValidateName(
            lastName,
            IdentityDomainErrorCode.InvalidLastName,
            "Фамилия");
        string? normalizedPatronymic = NormalizeOptionalName(patronymic);

        // Создаём учётную запись с заданными идентификатором, полями профиля и активностью.
        return new User
        {
            Id = Guid.CreateVersion7(),
            Email = trimmedEmail,
            UserName = trimmedUsername,
            FirstName = normalizedFirstName,
            LastName = normalizedLastName,
            Patronymic = normalizedPatronymic,
            IsActive = true,
            CreatedAtUtc = createdAtUtc
        };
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
    /// Нормализует обязательное имя или фамилию и проверяет допустимые символы.
    /// </summary>
    /// <param name="value">Исходное значение имени или фамилии.</param>
    /// <param name="errorCode">Код доменной ошибки для этого поля.</param>
    /// <param name="fieldName">Название поля для понятного сообщения об ошибке.</param>
    /// <returns>Обрезанное значение со схлопнутыми пробелами.</returns>
    /// <exception cref="IdentityDomainException">
    /// Поле пустое, длиннее предела или содержит недопустимые символы;<br/>
    /// код ошибки — <paramref name="errorCode"/>.
    /// </exception>
    private static string NormalizeAndValidateName(
        string value,
        IdentityDomainErrorCode errorCode,
        string fieldName)
    {
        // Отсутствующее, пробельное или слишком длинное значение отклоняем до нормализации.
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new IdentityDomainException(errorCode, $"{fieldName} не может быть пустым.");
        }

        // Обрезаем края и схлопываем повторные пробелы, чтобы в БД попадало каноническое значение.
        string normalized = NormalizeName(value);
        if (normalized.Length > MaxNameLength)
        {
            throw new IdentityDomainException(
                errorCode,
                $"{fieldName} не может быть длиннее {MaxNameLength} символов.");
        }

        // Допускаем буквы Unicode, обычный пробел, дефис и апостроф; остальные символы отклоняем.
        if (!normalized.All(IsAllowedNameCharacter))
        {
            throw new IdentityDomainException(
                errorCode,
                $"{fieldName} может содержать только буквы, пробелы, дефис и апостроф.");
        }

        // Возвращаем каноническое значение для сохранения в сущности.
        return normalized;
    }

    /// <summary>
    /// Нормализует необязательное отчество и проверяет допустимые символы, если оно задано.
    /// </summary>
    /// <param name="value">Исходное значение отчества или <see langword="null"/>.</param>
    /// <returns>Каноническое отчество или <see langword="null"/>, если оно не задано.</returns>
    /// <exception cref="IdentityDomainException">
    /// Заданное отчество длиннее предела или содержит недопустимые символы;<br/>
    /// код ошибки — <see cref="IdentityDomainErrorCode.InvalidPatronymic"/>.
    /// </exception>
    private static string? NormalizeOptionalName(string? value)
    {
        // Пустая или пробельная строка означает отсутствие отчества.
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        // Непустое отчество нормализуем и проверяем по тем же правилам, что имя и фамилию.
        string normalized = NormalizeName(value);
        if (normalized.Length > MaxNameLength)
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidPatronymic,
                $"Отчество не может быть длиннее {MaxNameLength} символов.");
        }

        // Запрещаем цифры, знаки препинания и управляющие символы в отчестве.
        if (!normalized.All(IsAllowedNameCharacter))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidPatronymic,
                "Отчество может содержать только буквы, пробелы, дефис и апостроф.");
        }

        return normalized;
    }

    /// <summary>
    /// Обрезает пробелы по краям и заменяет последовательности обычных пробелов одним пробелом.
    /// </summary>
    /// <param name="value">Уже проверенная непустая строка.</param>
    /// <returns>Нормализованная строка для сохранения.</returns>
    private static string NormalizeName(string value)
    {
        // Сначала убираем пробелы по краям; внутренние управляющие символы не маскируем.
        string trimmed = value.Trim();
        var builder = new StringBuilder(trimmed.Length);
        bool previousWasSpace = false;

        // Проходим по символам и оставляем только один пробел на каждую последовательность.
        foreach (char character in trimmed)
        {
            if (character == ' ')
            {
                if (!previousWasSpace)
                {
                    builder.Append(character);
                }

                previousWasSpace = true;
                continue;
            }

            builder.Append(character);
            previousWasSpace = false;
        }

        return builder.ToString();
    }

    /// <summary>
    /// Проверяет, допустим ли символ в имени, фамилии или отчестве.
    /// </summary>
    /// <param name="character">Проверяемый символ.</param>
    /// <returns><see langword="true"/>, если символ — буква Unicode, пробел, дефис или апостроф.</returns>
    private static bool IsAllowedNameCharacter(char character)
    {
        // Разрешаем буквы Unicode и три разделителя, достаточные для естественных имён.
        return char.IsLetter(character) || character is ' ' or '-' or '\'';
    }
}
