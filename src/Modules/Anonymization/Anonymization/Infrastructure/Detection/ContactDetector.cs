using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

namespace Anonymizer.Anonymization.Infrastructure.Detection;

/// <summary>
/// Находит контакты, сетевые адреса, облачные ссылки, логины и секреты.
/// </summary>
/// <remarks>
/// Логины и произвольные секреты требуют явной подписи, а ссылки ограничены известными
/// файловыми сервисами. Детектор возвращает кандидатов, а не гарантированно полную выдачу.
/// </remarks>
internal sealed class ContactDetector : RegexEntityDetector, TextScanner.ICategorized
{
    /// <summary>
    /// Правило поиска адресов электронной почты.
    /// </summary>
    private static readonly Regex _email = CreateRegex(
        @"(?<![\p{L}\p{N}._%@+!#$&'*=/^~-])(?<value>[\p{L}\p{N}._%+!#$&'*=/^~-]{1,64}@" +
        @"(?:[\p{L}\p{N}](?:[\p{L}\p{N}-]{0,61}[\p{L}\p{N}])?\.){1,20}" +
        @"(?:[\p{L}]{2,63}|xn--[a-z0-9-]{2,59}))(?![\p{L}\p{N}_@-]|\.[.\p{L}\p{N}_-])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Правило номера телефона с префиксом.
    /// </summary>
    private static readonly Regex _phone = CreateRegex(
        @"(?<![\p{L}\p{N}+])(?<value>(?:\+7|8)[ \t-]?(?:\([0-9]{3}\)|[0-9]{3})" +
        @"[ \t-]?[0-9]{3}[ \t-]?[0-9]{2}[ \t-]?[0-9]{2}|\+[1-689](?:[ \t-]?[0-9]){7,14})" +
        @"(?![\p{L}\p{N}]|[ \t-]?[0-9])");

    /// <summary>
    /// Правило локального номера с явной подписью.
    /// </summary>
    private static readonly Regex _localPhone = CreateRegex(
        @"(?<![\p{L}\p{N}_])(?:телефон|тел\.?|phone|мобильный)[ \t]{0,32}[:=][ \t]{0,32}" +
        @"(?<value>(?:\([0-9]{3}\)|[0-9]{3})[ \t-]?[0-9]{3}[ \t-]?[0-9]{2}[ \t-]?[0-9]{2})" +
        @"(?![\p{L}\p{N}]|[ \t-]?[0-9])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Кандидаты IPv4 и IPv6 перед проверкой формата.
    /// </summary>
    private static readonly Regex _ipAddress = CreateRegex(
        @"(?<![\p{L}\p{N}_.])(?<value>(?:[0-9a-f]{0,4}:){2,7}[0-9a-f:.]{0,20}|" +
        @"(?:[0-9]{1,3}\.){3}[0-9]{1,3})(?![\p{L}\p{N}_]|\.[0-9])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Ссылки на известные облачные файловые сервисы.
    /// </summary>
    private static readonly Regex _cloudLink = CreateRegex(
        @"(?<![\p{L}\p{N}_])https?://(?:drive\.google\.com|docs\.google\.com|disk\.yandex\.(?:ru|com)|" +
        @"yadi\.sk|cloud\.mail\.ru|onedrive\.live\.com|1drv\.ms|(?:www\.)?dropbox\.com|app\.box\.com)/" +
        @"[^\s<>""'()\[\]{}]{1,2048}(?![^\s<>""'()\[\]{}])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Контекстные логины и идентификаторы учётных записей.
    /// </summary>
    private static readonly Regex _login = CreateRegex(
        @"(?<![\p{L}\p{N}_])[""']?(?:логин|имя[ \t]{1,32}пользователя|ник(?:нейм)?|login|username|user[_-]?id)" +
        @"[""']?[ \t]{0,32}[:=][ \t]{0,32}(?<quote>[""'])?(?<value>[\p{L}\p{N}_](?:[\p{L}\p{N}_.@-]{0,62}[\p{L}\p{N}_-])?)" +
        @"(?(quote)\k<quote>|(?![\p{L}\p{N}_@-]|\.[\p{L}\p{N}_@.-]))",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Подписанные секреты, ключи и пароли.
    /// </summary>
    private static readonly Regex _secret = CreateRegex(
        @"(?<![\p{L}\p{N}_])[""']?(?:пароль|password|passwd|pwd|api[ _-]?key|ключ[ \t]{1,32}api|" +
        @"секрет(?:ный[ \t]{1,32}ключ)?|secret|(?:access[ _-]?|refresh[ _-]?)token|токен)[""']?[ \t]{0,32}[:=][ \t]{0,32}" +
        @"(?:""(?<quoted>[^""\r\n]{1,256})""|'(?<quoted>[^'\r\n]{1,256})'|" +
        @"(?<value>[^\s,;<>""'()\[\]{}]{1,256})(?![^\s,;<>""'()\[\]{}]))",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Контекстный токен авторизации Bearer.
    /// </summary>
    private static readonly Regex _bearer = CreateRegex(
        @"(?<![\p{L}\p{N}_])bearer[ \t]{1,32}(?<value>[a-z0-9_.~+/=-]{8,2048})(?![a-z0-9_.~+/=-])",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Создаёт детектор с неизменяемым набором ограниченных правил.
    /// </summary>
    public ContactDetector()
    {
    }

    /// <summary>
    /// Собирает точные диапазоны исходных значений в координатах документа.
    /// </summary>
    protected override void Detect(
        SourceText text,
        List<Finding> findings,
        CancellationToken cancellationToken)
    {
        foreach (Match match in _email.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["value"];

            if (IsEmail(value.ValueSpan))
            {
                AddFinding(
                    text,
                    findings,
                    value.Index,
                    value.Length,
                    EntityCategory.Email);
            }
        }

        AddMatches(
            text,
            findings,
            _phone,
            EntityCategory.Phone,
            cancellationToken);

        AddMatches(
            text,
            findings,
            _localPhone,
            EntityCategory.Phone,
            cancellationToken);

        foreach (Match match in _ipAddress.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["value"];

            ReadOnlySpan<char> address = value.ValueSpan.TrimEnd('.');

            if (IsIpAddress(address))
            {
                AddFinding(
                    text,
                    findings,
                    value.Index,
                    address.Length,
                    EntityCategory.IpAddress);
            }
        }

        foreach (Match match in _cloudLink.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Пунктуация предложения не является частью адреса ссылки.
            ReadOnlySpan<char> address = match.ValueSpan.TrimEnd(".,;!?".AsSpan());

            int hostStart = address.IndexOf("://".AsSpan()) + 3;
            int pathStart = hostStart + address[hostStart..].IndexOf('/');

            if (address.Length > pathStart + 1)
            {
                AddFinding(
                    text,
                    findings,
                    match.Index,
                    address.Length,
                    EntityCategory.CloudLink);
            }
        }

        AddMatches(
            text,
            findings,
            _login,
            EntityCategory.Login,
            cancellationToken);

        foreach (Match match in _secret.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["quoted"];

            if (!value.Success)
            {
                value = match.Groups["value"];

                if (IsPlaceholder(value.ValueSpan))
                {
                    continue;
                }
            }

            // Кавычки и подписи не являются частью секретного значения.
            AddFinding(
                text,
                findings,
                value.Index,
                value.Length,
                EntityCategory.Secret);
        }

        foreach (Match match in _bearer.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["value"];
            ReadOnlySpan<char> token = value.ValueSpan.TrimEnd('.');

            if (token.Length >= 8)
            {
                AddFinding(
                    text,
                    findings,
                    value.Index,
                    token.Length,
                    EntityCategory.Secret);
            }
        }
    }

    /// <summary>
    /// Добавляет значения именованной группы без служебной подписи и разделителя.
    /// </summary>
    private static void AddMatches(
        SourceText text,
        List<Finding> findings,
        Regex regex,
        EntityCategory category,
        CancellationToken cancellationToken)
    {
        foreach (Match match in regex.Matches(text.Value))
        {
            cancellationToken.ThrowIfCancellationRequested();

            Group value = match.Groups["value"];

            AddFinding(
                text,
                findings,
                value.Index,
                value.Length,
                category);
        }
    }

    /// <summary>
    /// Проверяет длину адреса и исключает пустые части локального имени.
    /// </summary>
    private static bool IsEmail(ReadOnlySpan<char> value)
    {
        int separator = value.IndexOf('@');

        if (value.Length > 254 || separator <= 0)
        {
            return false;
        }

        ReadOnlySpan<char> local = value[..separator];

        return local[0] != '.' && local[^1] != '.' &&
            !local.Contains(
                "..".AsSpan(),
                StringComparison.Ordinal);
    }

    /// <summary>
    /// Проверяет IPv4 в канонической десятичной записи или синтаксис IPv6.
    /// </summary>
    private static bool IsIpAddress(ReadOnlySpan<char> value)
    {
        if (value.Contains(':'))
        {
            return IPAddress.TryParse(
                value,
                out IPAddress? address) && address.AddressFamily == AddressFamily.InterNetworkV6;
        }

        // TryParse допускает сокращённую и восьмеричную запись IPv4; такой формат не принимаем.
        int count = 0;

        foreach (Range range in value.Split('.'))
        {
            ReadOnlySpan<char> segment = value[range];

            if (segment.IsEmpty || segment.Length > 3 || (segment.Length > 1 && segment[0] == '0'))
            {
                return false;
            }

            int octet = 0;

            foreach (char digit in segment)
            {
                if (digit is < '0' or > '9')
                {
                    return false;
                }

                octet = octet * 10 + digit - '0';
            }

            if (octet > 255)
            {
                return false;
            }

            count++;
        }

        return count == 4;
    }

    /// <summary>
    /// Отбрасывает распространённые обозначения отсутствующего значения без кавычек.
    /// </summary>
    private static bool IsPlaceholder(ReadOnlySpan<char> value)
    {
        return value.Equals(
                "null".AsSpan(),
                StringComparison.OrdinalIgnoreCase) ||
            value.Equals(
                "none".AsSpan(),
                StringComparison.OrdinalIgnoreCase) ||
            value.Equals(
                "нет".AsSpan(),
                StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Определяет, может ли детектор вернуть находку выбранной категории.
    /// </summary>
    bool TextScanner.ICategorized.Supports(EntityCategory category)
    {
        // Пропускаем весь поиск, если пользователь исключил все категории детектора.
        return category is EntityCategory.Email or
            EntityCategory.Phone or
            EntityCategory.IpAddress or
            EntityCategory.CloudLink or
            EntityCategory.Login or
            EntityCategory.Secret;
    }
}
