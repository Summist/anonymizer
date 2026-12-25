using System.Text;

using Anonymizer.BuildingBlocks.CQRS;
using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Common;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Запрашивает создание первого администратора при первичной настройке Identity.
/// </summary>
/// <remarks>
/// Команда нормализует email и username (удаляет пробелы по краям), ФИО (удаляет пробелы<br/>
/// по краям и схлопывает повторные пробелы) и заменяет отсутствующие значения пустыми строками,<br/>
/// кроме необязательного отчества, которое становится <see langword="null"/>.<br/>
/// Пароль не обрезается и не логируется: строковое представление команды не раскрывает её данных.
/// </remarks>
public sealed record SetupCommand : ICommand<SetupResult>
{
    /// <summary>
    /// Создаёт команду первичной настройки с нормализованными входными строками.
    /// </summary>
    /// <param name="email">Email будущего администратора; пробелы по краям удаляются.</param>
    /// <param name="username">Username будущего администратора; пробелы по краям удаляются.</param>
    /// <param name="password">Пароль будущего администратора; значение не обрезается.</param>
    /// <param name="firstName">Имя будущего администратора; пробелы нормализуются.</param>
    /// <param name="lastName">Фамилия будущего администратора; пробелы нормализуются.</param>
    /// <param name="patronymic">
    /// Необязательное отчество; пустая или пробельная строка становится <see langword="null"/>.
    /// </param>
    public SetupCommand(
        string? email,
        string? username,
        string? password,
        string? firstName,
        string? lastName,
        string? patronymic = null)
    {
        // Email нормализуем сразу: валидатор и UserManager должны получить одинаковое значение.
        Email = email?.Trim() ?? string.Empty;

        // Username обрезаем; допустимость символов и длины проверит валидатор и домен.
        Username = username?.Trim() ?? string.Empty;

        // Пароль не обрезаем: значимыми являются все введённые символы.
        Password = password ?? string.Empty;

        // Имя, фамилию и необязательное отчество приводим к каноническому виду до валидации.
        FirstName = NormalizeName(firstName);
        LastName = NormalizeName(lastName);
        Patronymic = NormalizeOptionalName(patronymic);
    }

    /// <summary>
    /// Возвращает нормализованный email будущего администратора.
    /// </summary>
    public string Email { get; }

    /// <summary>
    /// Возвращает нормализованный username будущего администратора.
    /// </summary>
    public string Username { get; }

    /// <summary>
    /// Возвращает пароль будущего администратора в открытом виде.
    /// </summary>
    public string Password { get; }

    /// <summary>
    /// Возвращает нормализованное имя будущего администратора.
    /// </summary>
    public string FirstName { get; }

    /// <summary>
    /// Возвращает нормализованную фамилию будущего администратора.
    /// </summary>
    public string LastName { get; }

    /// <summary>
    /// Возвращает нормализованное отчество будущего администратора или <see langword="null"/>.
    /// </summary>
    public string? Patronymic { get; }

    /// <summary>
    /// Возвращает имя типа команды без email, username, ФИО и пароля.
    /// </summary>
    /// <returns>Строка <c>SetupCommand</c>.</returns>
    /// <remarks>
    /// Секреты и персональные данные не должны попадать в логи или сообщения об ошибках.
    /// </remarks>
    public override string ToString()
    {
        // Не печатаем свойства команды: пароль является секретом, остальные поля — персональными данными.
        return nameof(SetupCommand);
    }

    /// <summary>
    /// Нормализует обязательное строковое поле ФИО: обрезает края и схлопывает повторные пробелы.
    /// </summary>
    /// <param name="value">Исходное значение или <see langword="null"/>.</param>
    /// <returns>Нормализованная строка; для отсутствующего значения — пустая строка.</returns>
    private static string NormalizeName(string? value)
    {
        // Отсутствующее значение приводим к пустой строке, чтобы валидатор выдал обязательность поля.
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        // Сначала убираем пробелы по краям; внутренние управляющие символы не маскируем.
        string trimmed = value.Trim();
        var builder = new StringBuilder(trimmed.Length);
        bool previousWasSpace = false;

        // Схлопываем последовательности обычных пробелов до одного, не трогая остальные символы.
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
    /// Нормализует необязательное отчество, сохраняя <see langword="null"/> для пробельных значений.
    /// </summary>
    /// <param name="value">Исходное отчество или <see langword="null"/>.</param>
    /// <returns>Нормализованное отчество или <see langword="null"/>, если оно не задано.</returns>
    private static string? NormalizeOptionalName(string? value)
    {
        // Пустое или пробельное отчество считается отсутствующим.
        return string.IsNullOrWhiteSpace(value) ? null : NormalizeName(value);
    }
}

/// <summary>
/// Возвращает результат команды первичной настройки: создания первого администратора.
/// </summary>
/// <remarks>
/// Успешный исход содержит снимок созданного администратора <see cref="UserDto"/>;<br/>
/// если пользователи уже существуют, возвращается <see cref="SetupAlreadyInitialized"/>;<br/>
/// некорректный ввод даёт <see cref="ValidationFailed"/>;<br/>
/// ожидаемый отказ сервиса даёт <see cref="InitialSetupFailed"/>.<br/>
/// Тип объявлен <see langword="readonly"/>: синтезируемая компилятором структура не изменяется после создания.
/// </remarks>
public readonly union SetupResult(UserDto, SetupAlreadyInitialized, ValidationFailed, InitialSetupFailed);
