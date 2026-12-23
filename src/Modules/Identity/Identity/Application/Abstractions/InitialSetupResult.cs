using Anonymizer.Identity.Application.Features.Setup;
using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Abstractions;

/// <summary>
/// Возвращает результат сервиса первичной настройки администратора.
/// </summary>
/// <remarks>
/// Успешный исход содержит созданную доменную учётную запись <see cref="User"/>;<br/>
/// если пользователи уже существуют, возвращается <see cref="SetupAlreadyInitialized"/>;<br/>
/// ожидаемый отказ <c>UserManager</c> или доменной проверки профиля даёт <see cref="InitialSetupFailed"/><br/>
/// с причиной из <see cref="InitialSetupFailureReason"/>.<br/>
/// Тип объявлен <see langword="readonly"/>: синтезируемая компилятором структура не изменяется после создания.
/// </remarks>
public readonly union InitialSetupResult(User, SetupAlreadyInitialized, InitialSetupFailed);
