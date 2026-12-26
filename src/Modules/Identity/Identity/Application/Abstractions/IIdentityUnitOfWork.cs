namespace Anonymizer.Identity.Application.Abstractions;

/// <summary>
/// Сохраняет изменения, подготовленные репозиториями Identity в текущем контексте.
/// </summary>
/// <remarks>
/// Модульный порт сохранения отделяет Application от EF Core и <c>DbContext</c>.<br/>
/// Он не открывает общую транзакцию между модулями: конкретную реализацию на контексте<br/>
/// Identity предоставляет инфраструктура модуля, а сценарий вызывает сохранение после<br/>
/// успешного выполнения всех шагов. Технические сбои сохранения пробрасываются исключением.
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
