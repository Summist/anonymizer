using Anonymizer.Identity.Application.Abstractions;
using Anonymizer.Identity.Application.Common;

namespace Anonymizer.Identity.Application.Features.Setup;

/// <summary>
/// Возвращает результат первичной настройки: создания первого администратора.
/// </summary>
/// <remarks>
/// Успешный исход содержит снимок созданного администратора <see cref="UserDto"/>;<br/>
/// если пользователи уже существуют, возвращается <see cref="SetupAlreadyInitialized"/>;<br/>
/// некорректный ввод даёт <see cref="ValidationFailed"/>;<br/>
/// ожидаемый отказ <see cref="IInitialSetupService"/> даёт <see cref="InitialSetupFailed"/>.<br/>
/// Тип объявлен <see langword="readonly"/>: синтезируемая компилятором структура не изменяется после создания.
/// </remarks>
public readonly union SetupResult(UserDto, SetupAlreadyInitialized, ValidationFailed, InitialSetupFailed);
