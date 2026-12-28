using Anonymizer.Identity.Domain.Users;

using Microsoft.AspNetCore.Identity;

namespace Anonymizer.Identity.Infrastructure.Passwords;

/// <summary>
/// Лениво создаёт одну пару из фиктивного пользователя и его хеша для всех запросов приложения.
/// </summary>
internal sealed class DummyPasswordHashCache
{
    /// <summary>
    /// Блокировка однократной инициализации фиктивной пары.
    /// </summary>
    private readonly Lock _gate = new();

    /// <summary>
    /// Кешируемая пара фиктивного пользователя и хеша пароля.
    /// </summary>
    private DummyPasswordHash? _pair;

    /// <summary>
    /// Получает общую пару, используя хешер текущего запроса только для первой успешной инициализации.
    /// </summary>
    /// <param name="hasher">Хешер текущего запроса. Кеш не сохраняет ссылку на него.</param>
    /// <returns>Фиктивный пользователь и соответствующий ему хеш.</returns>
    /// <exception cref="InvalidOperationException">Доменная фабрика отклонила данные заглушки.</exception>
    public DummyPasswordHash GetOrCreate(IPasswordHasher<User> hasher)
    {
        // Синхронизируем создание пары. Проверка введённого пароля выполняется за пределами блокировки.
        lock (_gate)
        {
            return _pair ??= new DummyPasswordHash(hasher);
        }
    }
}
