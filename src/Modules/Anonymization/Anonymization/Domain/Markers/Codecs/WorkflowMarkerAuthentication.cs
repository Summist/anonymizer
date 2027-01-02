using System.Buffers.Binary;
using System.Security.Cryptography;

using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Создаёт подлинную запись маркера и закрытый индекс точного исходного значения.
/// </summary>
public static class WorkflowMarkerAuthentication
{
    /// <summary>
    /// Формирует канонический маркер после выделения номера защищённым хранилищем.
    /// </summary>
    public static MarkerEntry CreateEntry(
        Guid jobId,
        EntityCategory category,
        long id,
        string original,
        byte[] key)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(jobId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(id);

        ValidateArguments(category, original, key);

        string marker = MarkerCodec.Create(
            jobId.ToString("N"),
            category,
            id,
            original,
            key);

        return new MarkerEntry(marker, original, category);
    }

    /// <summary>
    /// Вычисляет закрытый индекс из категории и точных единиц UTF-16 исходного значения.
    /// </summary>
    public static byte[] CreateBlindIndex(EntityCategory category, string original, byte[] key)
    {
        ValidateArguments(category, original, key);

        // Независимый производный ключ не смешивает индекс поиска с подписями маркеров.
        byte[] lookupKey = HMACSHA256.HashData(key, "Anonymizer.Workflow.MarkerLookup.v1"u8);

        Span<byte> buffer = stackalloc byte[4096];

        try
        {
            using var hash = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, lookupKey);

            BinaryPrimitives.WriteInt32LittleEndian(buffer, (int)category);

            hash.AppendData(buffer[..sizeof(int)]);

            int position = 0;

            while (position < original.Length)
            {
                int count = Math.Min(buffer.Length / sizeof(char), original.Length - position);

                for (int index = 0; index < count; index++)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(
                        buffer[(index * sizeof(char))..],
                        original[position + index]);
                }

                hash.AppendData(buffer[..(count * sizeof(char))]);

                position += count;
            }

            return hash.GetHashAndReset();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(lookupKey);
            CryptographicOperations.ZeroMemory(buffer);
        }
    }

    /// <summary>
    /// Проверяет каноническую форму и подпись полученной из хранилища записи.
    /// </summary>
    /// <param name="codec">Кодек для разбора записи.</param>
    /// <param name="entry">Запись каталога, которую нужно проверить.</param>
    /// <param name="projectTag">Ожидаемый тег задания.</param>
    /// <param name="key">Секретный ключ аутентификации.</param>
    /// <param name="marker">Результат разбора; доверять ему можно только при true.</param>
    /// <returns>true при канонической форме, соответствии контексту и действительной подписи; иначе false.</returns>
    /// <remarks>
    /// Пакетный движок и хранилище используют ParsedMarker для дальнейших проверок только при успешном
    /// результате. Сам факт разбора не гарантирует подлинность.
    /// </remarks>
    public static bool TryValidateEntry(
        MarkerCodec codec,
        MarkerEntry entry,
        string projectTag,
        byte[] key,
        out ParsedMarker marker)
    {
        marker = default;

        if (entry is null)
        {
            return false;
        }

        if (string.IsNullOrEmpty(entry.Marker) || string.IsNullOrEmpty(entry.Original))
        {
            return false;
        }

        if (!codec.TryRead(entry.Marker, out int length, out marker))
        {
            return false;
        }

        if (length != entry.Marker.Length)
        {
            return false;
        }

        if (marker.Category != entry.Category)
        {
            return false;
        }

        if (!string.Equals(marker.ProjectTag, projectTag, StringComparison.Ordinal))
        {
            return false;
        }

        return string.Equals(
                entry.Marker,
                MarkerCodec.ToUnicodeMarker(marker.Header, marker.Signature),
                StringComparison.Ordinal) &&
            MarkerCodec.CheckSignature(marker, entry.Original, key);
    }

    /// <summary>
    /// Проверяет обязательные программные аргументы криптографических операций.
    /// </summary>
    private static void ValidateArguments(EntityCategory category, string original, byte[] key)
    {
        ArgumentException.ThrowIfNullOrEmpty(original);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentOutOfRangeException.ThrowIfLessThan(key.Length, 32);

        if (!Enum.IsDefined(category))
        {
            throw new ArgumentOutOfRangeException(nameof(category));
        }
    }
}
