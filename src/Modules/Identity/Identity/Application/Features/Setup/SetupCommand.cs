using Anonymizer.BuildingBlocks.CQRS;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Запрашивает создание первого администратора при первичной настройке Identity.
/// </summary>
/// <remarks>
/// Команда нормализует email (удаляет пробелы по краям) и заменяет отсутствующие значения пустыми строками,<br/>
/// чтобы валидатор и обработчик всегда работали с непустыми строками.<br/>
/// Пароль не обрезается и не логируется: строковое представление команды не раскрывает её данных.
/// </remarks>
public sealed record SetupCommand : ICommand<SetupResult>
{
    /// <summary>
    /// Создаёт команду первичной настройки с нормализованными входными строками.
    /// </summary>
    /// <param name="email">Email будущего администратора; пробелы по краям удаляются.</param>
    /// <param name="password">Пароль будущего администратора; значение не обрезается.</param>
    public SetupCommand(string? email, string? password)
    {
        // Email нормализуем сразу: валидатор и UserManager должны получить одинаковое значение.
        Email = email?.Trim() ?? string.Empty;

        // Пароль не обрезаем: значимыми являются все введённые символы.
        Password = password ?? string.Empty;
    }

    /// <summary>
    /// Возвращает нормализованный email будущего администратора.
    /// </summary>
    public string Email { get; }

    /// <summary>
    /// Возвращает пароль будущего администратора в открытом виде.
    /// </summary>
    public string Password { get; }

    /// <summary>
    /// Возвращает имя типа команды без email и пароля.
    /// </summary>
    /// <returns>Строка <c>SetupCommand</c>.</returns>
    /// <remarks>
    /// Секреты и персональные данные не должны попадать в логи или сообщения об ошибках.
    /// </remarks>
    public override string ToString()
    {
        // Не печатаем свойства команды: пароль является секретом, email — персональными данными.
        return nameof(SetupCommand);
    }
}
