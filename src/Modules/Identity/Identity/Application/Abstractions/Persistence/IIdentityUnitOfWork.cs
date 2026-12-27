namespace Anonymizer.Identity.Application.Abstractions.Persistence;

/// <summary>
/// Сохраняет изменения, подготовленные репозиториями Identity в текущем контексте.
/// </summary>
/// <remarks>
/// Модульный порт сохранения отделяет Application от EF Core и <c>DbContext</c>.<br/>
/// Он не открывает общую транзакцию между модулями и не содержит методов конкретных сценариев:<br/>
/// вход, регистрация и будущая смена пароля управляют своими транзакциями в Infrastructure,<br/>
/// а единица работы только фиксирует подготовленные изменения контекста. Технические сбои<br/>
/// сохранения пробрасываются исключением и не маскируются бизнес-отказом.
/// </remarks>
public interface IIdentityUnitOfWork
{
    /// <summary>
    /// Асинхронно сохраняет изменения, подготовленные в контексте Identity.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача, завершающаяся после успешного сохранения изменений.</returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
