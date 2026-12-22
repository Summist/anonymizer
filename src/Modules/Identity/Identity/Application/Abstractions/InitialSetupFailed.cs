namespace Anonymizer.Identity.Application.Abstractions;

/// <summary>
/// Указывает, что первичная настройка не создала администратора из-за ожидаемого отказа.
/// </summary>
/// <param name="Reason">Причина отказа без персональных данных и деталей инфраструктуры.</param>
/// <remarks>
/// Вариант результата <see cref="InitialSetupResult"/> для ошибок <c>UserManager</c>,<br/>
/// которые не являются неожиданным сбоем БД. Транзакция сервиса при этом откатывается,<br/>
/// а созданный внутри неё пользователь не сохраняется.
/// </remarks>
public sealed record InitialSetupFailed(InitialSetupFailureReason Reason);
