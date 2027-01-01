using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Abstractions.Authentication;

/// <summary>
/// Проверяет пароль пользователя по сохранённому хешу.
/// </summary>
/// <remarks>
/// Порт скрывает <c>UserManager</c> и <c>IPasswordHasher&lt;User&gt;</c> от Application.<br/>
/// Для неизвестного пользователя или записи без хеша реализация выполняет проверку по фиктивному<br/>
/// хешу через штатный хешер Identity, чтобы время ответа не раскрывало существование email,<br/>
/// и возвращает <see langword="false"/>. Проверка не изменяет запись: результат<br/>
/// <c>SuccessRehashNeeded</c> считается успешным, но устаревший хеш не обновляется неявно при входе.
/// </remarks>
public interface IPasswordVerifier
{
    /// <summary>
    /// Проверяет пароль для указанного пользователя или выполняет фиктивную проверку,
    /// если пользователь не найден.
    /// </summary>
    /// <param name="user">
    /// Пользователь, найденный по email, или <see langword="null"/>, если email неизвестен.
    /// </param>
    /// <param name="password">Проверяемый пароль в открытом виде; не сохраняется и не логируется.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>
    /// <see langword="true"/>, если пользователь существует, имеет сохранённый хеш и пароль верен<br/>
    /// (включая <c>SuccessRehashNeeded</c>); иначе <see langword="false"/>.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<bool> VerifyAsync(
        User? user,
        string password,
        CancellationToken cancellationToken);
}
