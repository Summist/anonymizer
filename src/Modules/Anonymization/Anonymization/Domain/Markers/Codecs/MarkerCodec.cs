using System.Buffers.Binary;
using System.Collections.Frozen;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Domain.Markers;

/// <summary>
/// Разбирает и формирует маркеры, подписанные ключом проекта.
/// </summary>
/// <remarks>
/// Синтаксис, версия и вычисление HMAC являются деталями формата маркера. MarkerEngine и
/// WorkflowMarkerAuthentication обеспечивают проверку контекста и аргументов; прямое использование требует
/// соблюдать те же предпосылки. Тип не является межмодульным контрактом.
/// </remarks>
public sealed class MarkerCodec
{
    /// <summary>
    /// Верхняя граница длины тега задания.
    /// </summary>
    private const int MaximumTagLength = 64;

    /// <summary>
    /// Верхняя граница длины канонического маркера.
    /// </summary>
    private const int MaximumMarkerLength = 160;

    /// <summary>
    /// Число байтов усечённого HMAC.
    /// </summary>
    private const int ChecksumLength = 16;

    /// <summary>
    /// Зарезервированный префикс Unicode-маркера.
    /// </summary>
    private const string UnicodePrefix = "⟦ANON";

    /// <summary>
    /// Зарезервированный префикс ASCII-маркера.
    /// </summary>
    private const string AsciiPrefix = "[[ANON";

    /// <summary>
    /// Согласованное отображение кодов маркеров в категории.
    /// </summary>
    private readonly FrozenDictionary<string, EntityCategory> _categories = Enum
        .GetValues<EntityCategory>()
        .ToFrozenDictionary(
            GetCategoryCode,
            category => category,
            StringComparer.Ordinal);

    /// <summary>
    /// Формирует канонический маркер с контрольной суммой оригинала.
    /// </summary>
    /// <param name="projectTag">Проверенный тег проекта или задания.</param>
    /// <param name="category">Категория значения.</param>
    /// <param name="id">Положительный стабильный номер сущности.</param>
    /// <param name="original">Точное исходное значение, включённое в HMAC.</param>
    /// <param name="key">Секретный ключ аутентификации.</param>
    /// <returns>Канонический Unicode-маркер с аутентификационным тегом.</returns>
    /// <remarks>
    /// Получает предварительно проверенные категорию, тег, номер и ключ. При прямом вызове соблюдайте
    /// инварианты каталога и фасада.
    /// </remarks>
    public static string Create(
        string projectTag,
        EntityCategory category,
        long id,
        string original,
        byte[] key)
    {
        string header = FormattableString.Invariant($"ANON-{projectTag}-{GetCategoryCode(category)}-{id}-1");

        Span<byte> checksum = stackalloc byte[ChecksumLength];

        WriteChecksum(
            header,
            original,
            key,
            checksum);

        return ToUnicodeMarker(header, Convert.ToHexString(checksum));
    }

    /// <summary>
    /// Ищет начало зарезервированной последовательности без учёта регистра.
    /// </summary>
    /// <param name="value">Текстовое окно для поиска.</param>
    /// <returns>Индекс начала первого префикса либо -1.</returns>
    /// <remarks>
    /// Правила поиска зарезервированного синтаксиса используются при экспорте и восстановлении, чтобы
    /// обнаруживать вхождения маркеров, в том числе с повреждённым окончанием.
    /// </remarks>
    public static int FindReservedPrefix(ReadOnlySpan<char> value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '⟦' && value[i..].StartsWith(UnicodePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }

            if (value[i] == '[' && value[i..].StartsWith(AsciiPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Разбирает один ограниченный маркер Unicode или ASCII.
    /// </summary>
    /// <param name="source">Текст, начинающийся с предполагаемого маркера.</param>
    /// <param name="length">Число UTF-16-единиц разобранного маркера; ноль при отказе.</param>
    /// <param name="marker">Разобранные поля либо значение по умолчанию.</param>
    /// <returns>true при корректном синтаксисе; иначе false.</returns>
    /// <remarks>
    /// Синтаксический разбор не подтверждает подлинность и принадлежность маркера. Дополнительно проверьте
    /// контекст и HMAC.
    /// </remarks>
    public bool TryRead(ReadOnlySpan<char> source, out int length, out ParsedMarker marker)
    {
        length = 0;
        marker = default;

        int openingLength;
        string closing;

        if (source.StartsWith(UnicodePrefix, StringComparison.Ordinal))
        {
            openingLength = 1;
            closing = "⟧";
        }
        else if (source.StartsWith(AsciiPrefix, StringComparison.Ordinal))
        {
            openingLength = 2;
            closing = "]]";
        }
        else
        {
            return false;
        }

        ReadOnlySpan<char> bounded = source[..Math.Min(source.Length, MaximumMarkerLength)];

        int end = bounded[openingLength..].IndexOf(closing, StringComparison.Ordinal);

        if (end < 0)
        {
            return false;
        }

        string body = bounded.Slice(openingLength, end).ToString();

        string[] parts = body.Split('-');

        if (parts.Length != 6 || parts[0] != "ANON" || !IsValidTag(parts[1]))
        {
            return false;
        }

        if (!_categories.TryGetValue(parts[2], out EntityCategory category))
        {
            return false;
        }

        if (!long.TryParse(
            parts[3],
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out long id) || id <= 0 || parts[3] != id.ToString(CultureInfo.InvariantCulture))
        {
            return false;
        }

        if (parts[4] != "1" || !IsValidChecksum(parts[5]))
        {
            return false;
        }

        length = openingLength + end + closing.Length;

        marker = new ParsedMarker(
            parts[1],
            category,
            id,
            body[..^(parts[5].Length + 1)],
            parts[5]);

        return true;
    }

    /// <summary>
    /// Проверяет допустимые ASCII-символы и длину тега проекта.
    /// </summary>
    /// <param name="tag">Тег проекта или задания, подлежащий проверке.</param>
    /// <returns>true для тега допустимой длины из ASCII-букв и цифр; иначе false.</returns>
    /// <remarks>
    /// Проверяется только допустимый синтаксис тега, а не существование проекта или задания.
    /// </remarks>
    public static bool IsValidTag(string tag)
    {
        if (tag.Length is 0 or > MaximumTagLength)
        {
            return false;
        }

        foreach (char character in tag)
        {
            if (!char.IsAsciiLetterOrDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Проверяет синтаксис контрольной суммы маркера.
    /// </summary>
    private static bool IsValidChecksum(string checksum)
    {
        if (checksum.Length != ChecksumLength * 2)
        {
            return false;
        }

        foreach (char character in checksum)
        {
            if (character is not (>= '0' and <= '9' or >= 'A' and <= 'F'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Сравнивает контрольную сумму маркера в постоянное время.
    /// </summary>
    /// <param name="marker">Синтаксически разобранный маркер.</param>
    /// <param name="original">Точное исходное значение из записи каталога.</param>
    /// <param name="key">Секретный ключ аутентификации.</param>
    /// <returns>true, если HMAC совпадает; иначе false.</returns>
    /// <remarks>
    /// Принимает ParsedMarker после проверки синтаксиса. Не заменяет сверку тега, категории и записи
    /// каталога.
    /// </remarks>
    public static bool CheckSignature(ParsedMarker marker, string original, byte[] key)
    {
        Span<byte> expected = stackalloc byte[ChecksumLength];

        WriteChecksum(
            marker.Header,
            original,
            key,
            expected);

        byte[] provided = Convert.FromHexString(marker.Signature);

        return CryptographicOperations.FixedTimeEquals(expected, provided);
    }

    /// <summary>
    /// Сравнивает подпись вхождения с уже проверенной подписью каталога.
    /// </summary>
    /// <param name="marker">Разобранное вхождение маркера.</param>
    /// <param name="entry">Предварительно аутентифицированная каноническая запись каталога.</param>
    /// <returns>true, если подписи совпадают; иначе false.</returns>
    /// <remarks>
    /// Оптимизация для предварительно аутентифицированного каталога. Не повторяет HMAC исходного значения;
    /// произвольная запись каталога не подходит.
    /// </remarks>
    public static bool CheckCatalogSignature(ParsedMarker marker, MarkerEntry entry)
    {
        // Каталог предварительно проверил HMAC оригинала, номера, категории и тега.
        // Повторная проверка не должна зависеть от размера подставляемого текста.
        ReadOnlySpan<char> expected = entry.Marker.AsSpan(
            entry.Marker.Length - 1 - ChecksumLength * 2,
            ChecksumLength * 2);

        return CryptographicOperations.FixedTimeEquals(
            MemoryMarshal.AsBytes(expected),
            MemoryMarshal.AsBytes(marker.Signature.AsSpan()));
    }

    /// <summary>
    /// Вычисляет аутентификационный тег заголовка и оригинала.
    /// </summary>
    private static void WriteChecksum(
        string header,
        string original,
        byte[] key,
        Span<byte> checksum)
    {
        // Заголовок — только ASCII, затем нулевой разделитель и точные UTF-16 LE единицы оригинала.
        // В отличие от стандартного кодировщика это не заменяет одиночные суррогаты.
        byte[] material = new byte[checked(header.Length + 1 + original.Length * sizeof(char))];

        Span<byte> hash = stackalloc byte[32];

        try
        {
            Encoding.ASCII.GetBytes(header, material);

            int start = header.Length + 1;

            for (int index = 0; index < original.Length; index++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(
                    material.AsSpan(start + index * sizeof(char)),
                    original[index]);
            }

            HMACSHA256.HashData(key, material, hash);

            hash[..ChecksumLength].CopyTo(checksum);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
            CryptographicOperations.ZeroMemory(hash);
        }
    }

    /// <summary>
    /// Возвращает канонический код категории в маркере.
    /// </summary>
    private static string GetCategoryCode(EntityCategory category)
    {
        return category switch
        {
            EntityCategory.Phone => "PHONE",
            EntityCategory.Email => "EMAIL",
            EntityCategory.Inn => "INN",
            EntityCategory.Snils => "SNILS",
            EntityCategory.Ogrn => "OGRN",
            EntityCategory.Ogrnip => "OGRNIP",
            EntityCategory.Passport => "PASSPORT",
            EntityCategory.BankAccount => "BANK_ACCOUNT",
            EntityCategory.Bik => "BIK",
            EntityCategory.BankCard => "BANK_CARD",
            EntityCategory.DateOfBirth => "DATE_OF_BIRTH",
            EntityCategory.IpAddress => "IP_ADDRESS",
            EntityCategory.DocumentNumber => "DOCUMENT_NUMBER",
            EntityCategory.Vehicle => "VEHICLE",
            EntityCategory.OrgCode => "ORG_CODE",
            EntityCategory.Date => "DATE",
            EntityCategory.Secret => "SECRET",
            EntityCategory.CloudLink => "CLOUD_LINK",
            EntityCategory.Cadastral => "CADASTRAL",
            EntityCategory.Login => "LOGIN",
            EntityCategory.Person => "PERSON",
            EntityCategory.Organization => "ORGANIZATION",
            EntityCategory.Address => "ADDRESS",
            _ => throw new ArgumentOutOfRangeException(nameof(category))
        };
    }

    /// <summary>
    /// Формирует каноническую Unicode-запись маркера.
    /// </summary>
    /// <param name="header">Заголовок маркера без подписи.</param>
    /// <param name="signature">Каноническая шестнадцатеричная подпись.</param>
    /// <returns>Строка, оформленная как канонический Unicode-маркер.</returns>
    /// <remarks>
    /// Только форматирует переданные поля; не вычисляет и не проверяет HMAC.
    /// </remarks>
    public static string ToUnicodeMarker(string header, string signature)
    {
        return $"⟦{header}-{signature}⟧";
    }
}
