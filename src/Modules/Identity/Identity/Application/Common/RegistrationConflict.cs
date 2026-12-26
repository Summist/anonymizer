namespace Anonymizer.Identity.Application.Common;

/// <summary>
/// Указывает, что создание пользователя нарушило уникальность нормализованного email или username.
/// </summary>
/// <remarks>
/// Общий бизнес-исход самостоятельной регистрации и административного создания пользователя.<br/>
/// Не содержит персональных данных, идентификаторов существующей записи и подробностей БД.
/// </remarks>
public sealed record RegistrationConflict;
