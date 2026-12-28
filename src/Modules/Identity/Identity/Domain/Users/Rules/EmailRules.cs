using System.ComponentModel.DataAnnotations;

namespace Anonymizer.Identity.Domain.Users.Rules;

/// <summary>
/// Содержит единые правила нормализации и формата email для домена, команд и FluentValidation.
/// </summary>
/// <remarks>
/// Формат проверяется через <see cref="EmailAddressAttribute"/> и дополнительный запрет пробельных<br/>
/// и управляющих символов: стандартная проверка допускает их наличие внутри адреса.<br/>
/// Длина проверяется отдельно, чтобы вызывающий код мог вернуть точное сообщение о превышении предела.
/// </remarks>
public static class EmailRules
{
    /// <summary>
    /// Максимально допустимая длина email учётной записи.
    /// </summary>
    public const int MaxLength = 320;

    /// <summary>
    /// Общий валидатор формата адреса электронной почты.
    /// </summary>
    private static readonly EmailAddressAttribute _emailAddress = new();

    /// <summary>
    /// Удаляет пробелы по краям email, сохраняя регистр и внутренние символы.
    /// </summary>
    /// <param name="email">Исходный email или <see langword="null"/>.</param>
    /// <returns>Нормализованная строка; для отсутствующего значения — пустая строка.</returns>
    public static string Normalize(string? email)
    {
        // Отсутствующее значение приводим к пустой строке для обязательной проверки.
        return email?.Trim() ?? string.Empty;
    }

    /// <summary>
    /// Проверяет непустой адрес на формат и отсутствие пробельных и управляющих символов.
    /// </summary>
    /// <param name="email">Нормализованный email или <see langword="null"/>.</param>
    /// <returns><see langword="true"/>, если адрес имеет допустимый формат; иначе <see langword="false"/>.</returns>
    public static bool IsValidFormat(string? email)
    {
        // Пустое значение не является адресом; детализирующее сообщение об обязательности формирует вызывающий код.
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        // Упрощённая проверка формата допускает пробелы и управляющие символы, поэтому запрещаем их отдельно.
        if (email.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)))
        {
            return false;
        }

        // Базовый формат адреса проверяем тем же атрибутом, что и ранее применялся в валидаторах FluentValidation.
        return _emailAddress.IsValid(email);
    }
}
