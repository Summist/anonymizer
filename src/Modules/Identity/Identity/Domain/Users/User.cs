using Anonymizer.Identity.Domain.Exceptions;

using Microsoft.AspNetCore.Identity;

namespace Anonymizer.Identity.Domain.Users;

/// <summary>
/// Представляет учётную запись пользователя локального режима.
/// </summary>
/// <remarks>
/// Наследование от <see cref="IdentityUser{TKey}"/> является осознанным исключением для модуля<br/>
/// Identity: базовый класс предоставляет состояние учётной записи ASP.NET Core Identity, а<br/>
/// доменный слой добавляет активность и правила входа.<br/>
/// Нормализацию email, хеширование пароля и назначение ролей выполняет <c>UserManager</c>.
/// </remarks>
public sealed class User : IdentityUser<Guid>
{
    /// <summary>
    /// Максимально допустимая длина email учётной записи.
    /// </summary>
    public const int MaxEmailLength = 320;

    /// <summary>
    /// Возвращает признак активности учётной записи.
    /// </summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// Возвращает момент создания учётной записи в UTC.
    /// </summary>
    public DateTimeOffset CreatedAtUtc { get; private set; }

    /// <summary>
    /// Создаёт пустую учётную запись для материализации EF Core и Identity.
    /// </summary>
    private User()
    {
        // Конструктор нужен EF Core и Identity для материализации; создание идёт через фабричный метод.
    }

    /// <summary>
    /// Создаёт активную учётную запись с нормализуемым позже email и заданным моментом создания.
    /// </summary>
    /// <param name="email">Email пользователя; обрезается по краям и используется как имя входа.</param>
    /// <param name="createdAtUtc">Момент создания учётной записи в UTC.</param>
    /// <returns>Новая активная учётная запись с идентификатором версии 7.</returns>
    /// <exception cref="IdentityDomainException">
    /// Email пуст, состоит из пробелов или длиннее <see cref="MaxEmailLength"/> символов.<br/>
    /// Код ошибки — <see cref="IdentityDomainErrorCode.InvalidEmail"/>.
    /// </exception>
    public static User Create(string email, DateTimeOffset createdAtUtc)
    {
        // Проверяем базовый доменный инвариант до создания Identity-сущности.
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidEmail,
                "Email пользователя не может быть пустым.");
        }

        string trimmedEmail = email.Trim();
        if (trimmedEmail.Length > MaxEmailLength)
        {
            throw new IdentityDomainException(
                IdentityDomainErrorCode.InvalidEmail,
                $"Email пользователя не может быть длиннее {MaxEmailLength} символов.");
        }

        // Создаём учётную запись с заранее заданными идентификатором, именем входа и активностью.
        return new User
        {
            Id = Guid.CreateVersion7(),
            Email = trimmedEmail,
            UserName = trimmedEmail,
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
}
