using Anonymizer.Identity.Domain.Users.Rules;

namespace Anonymizer.Identity.Application.Users.Creation;

/// <summary>
/// Содержит общие нормализованные данные учётной записи для команд создания пользователя.
/// </summary>
/// <remarks>
/// Базовый тип устраняет повторение нормализации между <c>SetupCommand</c>, <c>RegisterCommand</c><br/>
/// и <c>CreateUserCommand</c>. Email и username обрезаются по краям, ФИО схлопывает повторные<br/>
/// пробелы, необязательное отчество становится <see langword="null"/>, а пароль сохраняется без изменений.<br/>
/// Строковое представление всех команд ограничено именем типа и не раскрывает данные пользователя.
/// </remarks>
public abstract record UserAccountInput
{
    /// <summary>
    /// Создаёт нормализованный набор данных учётной записи.
    /// </summary>
    /// <param name="email">Email или <see langword="null"/>; пробелы по краям удаляются.</param>
    /// <param name="username">Username или <see langword="null"/>; пробелы по краям удаляются.</param>
    /// <param name="password">Пароль в открытом виде или <see langword="null"/>; значение не обрезается.</param>
    /// <param name="firstName">Имя или <see langword="null"/>; пробелы нормализуются.</param>
    /// <param name="lastName">Фамилия или <see langword="null"/>; пробелы нормализуются.</param>
    /// <param name="patronymic">
    /// Необязательное отчество или <see langword="null"/>; пустая или пробельная строка становится <see langword="null"/>.
    /// </param>
    protected UserAccountInput(
        string? email,
        string? username,
        string? password,
        string? firstName,
        string? lastName,
        string? patronymic = null)
    {
        // Email нормализуем сразу: валидатор, домен и UserManager должны получить одинаковое значение.
        Email = EmailRules.Normalize(email);

        // Username обрезаем; допустимость длины и символов проверят валидатор и домен.
        Username = UsernameRules.Normalize(username);

        // Пароль не обрезаем и не заменяем: пробелы по краям являются его значимыми символами.
        Password = password ?? string.Empty;

        // Имя, фамилию и необязательное отчество приводим к каноническому виду до проверки и сохранения.
        FirstName = PersonNameRules.Normalize(firstName);
        LastName = PersonNameRules.Normalize(lastName);
        Patronymic = PersonNameRules.NormalizeOptional(patronymic);
    }

    /// <summary>
    /// Возвращает нормализованный email учётной записи.
    /// </summary>
    public string Email { get; }

    /// <summary>
    /// Возвращает нормализованный username учётной записи.
    /// </summary>
    public string Username { get; }

    /// <summary>
    /// Возвращает пароль в открытом виде без нормализации.
    /// </summary>
    public string Password { get; }

    /// <summary>
    /// Возвращает нормализованное имя.
    /// </summary>
    public string FirstName { get; }

    /// <summary>
    /// Возвращает нормализованную фамилию.
    /// </summary>
    public string LastName { get; }

    /// <summary>
    /// Возвращает нормализованное отчество или <see langword="null"/>, если оно не задано.
    /// </summary>
    public string? Patronymic { get; }

    /// <summary>
    /// Возвращает имя команды без пароля и данных профиля.
    /// </summary>
    /// <returns>Имя конкретного типа команды.</returns>
    public sealed override string ToString()
    {
        // Запрещаем автоматический вывод свойств записи и у будущих команд создания пользователя.
        return GetType().Name;
    }
}
