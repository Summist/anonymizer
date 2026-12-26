using Anonymizer.Identity.Application.Abstractions.Persistence;
using Anonymizer.Identity.Application.Users.Profiles;

namespace Anonymizer.Identity.Tests.Application.Fakes;

/// <summary>
/// Управляемая реализация <see cref="IUserProfileReader"/> для unit-тестов Application.
/// </summary>
public sealed class FakeUserProfileReader : IUserProfileReader
{
    /// <summary>
    /// Возвращает или задаёт профиль, который будет возвращён при чтении.
    /// </summary>
    public UserProfile? Profile { get; set; }

    /// <summary>
    /// Возвращает количество вызовов чтения профиля.
    /// </summary>
    public int CallCount { get; private set; }

    /// <summary>
    /// Возвращает идентификатор пользователя из последнего вызова или <see langword="null"/>.
    /// </summary>
    public Guid? RequestedUserId { get; private set; }

    /// <summary>
    /// Фиксирует параметры вызова и возвращает заранее заданный профиль.
    /// </summary>
    /// <param name="userId">Идентификатор запрошенного пользователя.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Задача с заранее заданным профилем или <see langword="null"/>.</returns>
    public Task<UserProfile?> GetByIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Считаем обращения, чтобы тесты могли убедиться в отсутствии лишних запросов.
        CallCount++;

        // Запоминаем идентификатор, который передал вызывающий код.
        RequestedUserId = userId;

        // Возвращаем управляемый результат без обращения к базе данных.
        return Task.FromResult(Profile);
    }
}
