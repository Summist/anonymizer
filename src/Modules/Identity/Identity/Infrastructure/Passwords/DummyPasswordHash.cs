using System.Security.Cryptography;

using Anonymizer.BuildingBlocks.Results;
using Anonymizer.Identity.Domain.Users;

using Microsoft.AspNetCore.Identity;

namespace Anonymizer.Identity.Infrastructure.Passwords;

/// <summary>
/// Хранит фиктивного пользователя и хеш, рассчитанный для него при первой проверке без сохранённого пароля.
/// </summary>
/// <remarks>
/// Заглушка используется только для чтения. Она не добавляется в контекст и не содержит исходного пароля.
/// </remarks>
internal sealed class DummyPasswordHash
{
    /// <summary>
    /// Синтетический адрес электронной почты фиктивной учётной записи.
    /// </summary>
    private const string PlaceholderEmail = "password-placeholder@identity.invalid";

    /// <summary>
    /// Синтетическое имя пользователя фиктивной учётной записи.
    /// </summary>
    private const string PlaceholderUsername = "password-placeholder";

    /// <summary>
    /// Создаёт заглушку и вычисляет хеш случайного пароля для этой же заглушки.
    /// </summary>
    /// <param name="hasher">Хешер текущего запроса, используемый только при создании пары.</param>
    /// <exception cref="InvalidOperationException">Доменная фабрика отклонила данные заглушки.</exception>
    public DummyPasswordHash(IPasswordHasher<User> hasher)
    {
        // Хешер может учитывать данные пользователя, поэтому сохраняем оба значения вместе.
        Subject = CreatePlaceholderSubject();
        string dummySecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Value = hasher.HashPassword(
            Subject,
            dummySecret);
    }

    /// <summary>
    /// Возвращает заглушку, для которой вычислен хеш.
    /// </summary>
    public User Subject { get; }

    /// <summary>
    /// Возвращает хеш случайного пароля.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Создаёт безопасный субъект-заглушку без персональных данных.
    /// </summary>
    /// <returns>Новая учётная запись, используемая только как параметр типа хешера.</returns>
    /// <exception cref="InvalidOperationException">Доменная фабрика отклонила синтетические данные заглушки.</exception>
    private static User CreatePlaceholderSubject()
    {
        // Используем доменную фабрику, чтобы получить валидный экземпляр User, не обходя её инварианты.
        Result<User, OperationError> result = User.Create(
            PlaceholderEmail,
            PlaceholderUsername,
            "Password",
            "Placeholder",
            patronymic: null,
            DateTimeOffset.UnixEpoch);

        // Заглушка фиксирована и валидна; отказ означал бы нарушение собственных доменных правил.
        return result switch
        {
            User user => user,
            OperationError error => throw new InvalidOperationException(
                $"Не удалось создать субъект-заглушку для проверки пароля: {error.Code}.")
        };
    }
}
