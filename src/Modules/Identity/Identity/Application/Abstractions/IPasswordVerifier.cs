using Anonymizer.Identity.Domain.Users;

namespace Anonymizer.Identity.Application.Abstractions;

/// <summary>
/// Проверяет пароль пользователя по сохранённому хешу.
/// </summary>
/// <remarks>
/// Порт скрывает <c>UserManager</c> и <c>PasswordHasher</c> от Application.<br/>
/// Для неизвестного пользователя реализация обязана выполнить проверку по фиктивному хешу,<br/>
/// чтобы время ответа не раскрывало существование email, и вернуть <see langword="false"/>.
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
    /// <see langword="true"/>, если пользователь существует и пароль верен;<br/>
    /// иначе <see langword="false"/>.
    /// </returns>
    /// <exception cref="OperationCanceledException">
    /// Операция отменена через <paramref name="cancellationToken"/>.
    /// </exception>
    Task<bool> VerifyAsync(User? user, string password, CancellationToken cancellationToken);
}
