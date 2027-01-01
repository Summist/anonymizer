namespace Anonymizer.Anonymization.Domain.Categories;

/// <summary>
/// Перечисляет категории кандидатов на обезличивание текста.
/// </summary>
/// <remarks>
/// Числовые значения стабильны и не определяют формат маркеров.
/// </remarks>
public enum EntityCategory
{
    /// <summary>
    /// Телефонный номер.
    /// </summary>
    Phone = 1,

    /// <summary>
    /// Адрес электронной почты.
    /// </summary>
    Email = 2,

    /// <summary>
    /// ИНН.
    /// </summary>
    Inn = 3,

    /// <summary>
    /// СНИЛС.
    /// </summary>
    Snils = 4,

    /// <summary>
    /// ОГРН юридического лица.
    /// </summary>
    Ogrn = 5,

    /// <summary>
    /// ОГРНИП индивидуального предпринимателя.
    /// </summary>
    Ogrnip = 6,

    /// <summary>
    /// Паспортные данные.
    /// </summary>
    Passport = 7,

    /// <summary>
    /// Номер банковского счёта.
    /// </summary>
    BankAccount = 8,

    /// <summary>
    /// Банковский идентификационный код.
    /// </summary>
    Bik = 9,

    /// <summary>
    /// Номер банковской карты.
    /// </summary>
    BankCard = 10,

    /// <summary>
    /// Дата рождения.
    /// </summary>
    DateOfBirth = 11,

    /// <summary>
    /// IP-адрес.
    /// </summary>
    IpAddress = 12,

    /// <summary>
    /// Номер документа.
    /// </summary>
    DocumentNumber = 13,

    /// <summary>
    /// Идентификатор транспортного средства.
    /// </summary>
    Vehicle = 14,

    /// <summary>
    /// Реквизиты организации.
    /// </summary>
    OrgCode = 15,

    /// <summary>
    /// Дата.
    /// </summary>
    Date = 16,

    /// <summary>
    /// Ключ, пароль или токен.
    /// </summary>
    Secret = 17,

    /// <summary>
    /// Ссылка на облачный файл.
    /// </summary>
    CloudLink = 18,

    /// <summary>
    /// Кадастровый номер.
    /// </summary>
    Cadastral = 19,

    /// <summary>
    /// Логин или идентификатор учётной записи.
    /// </summary>
    Login = 20,

    /// <summary>
    /// Имя человека.
    /// </summary>
    Person = 21,

    /// <summary>
    /// Название организации.
    /// </summary>
    Organization = 22,

    /// <summary>
    /// Адрес.
    /// </summary>
    Address = 23
}
