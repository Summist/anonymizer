using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Application.Fakes;

/// <summary>
/// Управляемый оконный детектор, который ищет синтетический литерал с границами по символу <c>!</c>.
/// </summary>
/// <remarks>
/// Реализация используется и прямыми тестами <c>WindowScanner</c>, и сквозными тестами общего конвейера.<br/>
/// Оконный путь намеренно возвращает каждую находку дважды, чтобы проверить дедупликацию вызывающего кода.<br/>
/// Полный путь возвращает независимо найденные уникальные находки в глобальных координатах исходной строки.
/// </remarks>
internal sealed class FakeWindowDetector : IWindowDetector
{
    private readonly int _maximum;
    private readonly string _literal;

    /// <summary>
    /// Создаёт тестовый детектор с заданным пределом длины и искомым литералом.
    /// </summary>
    /// <param name="maximum">Значение <see cref="MaxLength"/>; ноль и значения меньше длины литерала допустимы для проверки контракта сканера.</param>
    /// <param name="literal">Непустой синтетический литерал, вхождения которого выдаются находками категории <see cref="EntityCategory.Phone"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="literal"/> равен <see langword="null"/>, пустой строке или пробелам.</exception>
    public FakeWindowDetector(
        int maximum = 4,
        string literal = "a😀b")
    {
        // Литерал является единственным содержимым тестового поиска и не должен быть пустым.
        ArgumentException.ThrowIfNullOrWhiteSpace(literal);
        _maximum = maximum;
        _literal = literal;
    }

    /// <summary>
    /// Возвращает число обычных вызовов <see cref="DetectAsync"/>.
    /// </summary>
    public int Whole { get; private set; }

    /// <summary>
    /// Возвращает число вызовов <see cref="DetectWindow"/>.
    /// </summary>
    public int Windows { get; private set; }

    /// <summary>
    /// Возвращает токен последнего вызова обычного или оконного пути.
    /// </summary>
    public CancellationToken ReceivedCancellationToken { get; private set; }

    /// <summary>
    /// Возвращает окно, переданное последнему обычному вызову, или <see langword="null"/>.
    /// </summary>
    public SourceText? ReceivedWholeText { get; private set; }

    /// <summary>
    /// Возвращает или задаёт действие, выполняемое в начале каждого оконного вызова после учёта вызова.
    /// </summary>
    /// <remarks>
    /// Действие позволяет детерминированно запросить отмену внутри первого окна без ожидания и таймеров.
    /// </remarks>
    public Action? OnWindow { get; set; }

    /// <inheritdoc />
    public int MaxLength => _maximum;

    /// <inheritdoc />
    public int LeftContext => 1;

    /// <inheritdoc />
    public int RightContext => 1;

    /// <summary>
    /// Возвращает независимый упорядоченный эталон синтетических находок по полной строке.
    /// </summary>
    /// <param name="text">Полный синтетический текст.</param>
    /// <param name="literal">Искомый литерал; по умолчанию <c>a😀b</c>.</param>
    /// <returns>Уникальные DTO в порядке возрастания начала.</returns>
    public static FindingDto[] ExpectedFindings(
        string text,
        string literal = "a😀b")
    {
        // Независимое правило опирается на полное окружение каждой позиции и не вызывает оконный сканер.
        var result = new List<FindingDto>();

        for (int i = 0; i + literal.Length <= text.Length; i++)
        {
            if (text.AsSpan(
                i,
                literal.Length).SequenceEqual(literal)
                && (i == 0 || text[i - 1] != '!')
                && (i + literal.Length == text.Length || text[i + literal.Length] != '!'))
            {
                result.Add(new FindingDto(
                    i,
                    literal.Length,
                    EntityCategory.Phone));
            }
        }

        return result.ToArray();
    }

    /// <summary>
    /// Выдаёт литералы в пределах переданного окна с локальными координатами и намеренными дублями.
    /// </summary>
    /// <param name="text">Окно текста после выравнивания внешних краёв.</param>
    /// <param name="offset">Глобальное смещение окна для проверки контракта сканера.</param>
    /// <param name="final">Признак достижения конца документа.</param>
    /// <param name="output">Приёмник локальных находок.</param>
    /// <param name="token">Токен отмены операции.</param>
    public void DetectWindow(
        ReadOnlySpan<char> text,
        long offset,
        bool final,
        ref WindowFindings output,
        CancellationToken token)
    {
        // Фиксируем обращение и токен до необязательного детерминированного запроса отмены.
        Windows++;
        ReceivedCancellationToken = token;
        OnWindow?.Invoke();

        if (token.IsCancellationRequested)
        {
            return;
        }

        // Внешние края окна не должны начинаться или заканчиваться половиной суррогатной пары.
        Assert.False(char.IsLowSurrogate(text[0]));
        Assert.False(char.IsHighSurrogate(text[^1]));

        for (int i = text.Length - _literal.Length; i >= 0; i--)
        {
            if (text.Slice(
                i,
                _literal.Length).SequenceEqual(_literal)
                && (i == 0 || text[i - 1] != '!')
                && (i + _literal.Length == text.Length || text[i + _literal.Length] != '!'))
            {
                // Один и тот же результат добавляется дважды, чтобы проверить дедупликацию всех участников.
                Finding finding = CreateLocalFinding(i);
                output.Add(finding);
                output.Add(finding);
            }
        }
    }

    /// <summary>
    /// Обрабатывает полный текст обычным портом и возвращает независимую уникальную выдачу.
    /// </summary>
    /// <param name="text">Полный текст запроса с нулевым смещением.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Уникальные находки в глобальных координатах переданного текста.</returns>
    public Task<IReadOnlyList<Finding>> DetectAsync(
        SourceText text,
        CancellationToken cancellationToken)
    {
        // Обычный путь доступен только при откате от окон и при смешанном наборе детекторов.
        Whole++;
        ReceivedCancellationToken = cancellationToken;
        ReceivedWholeText = text;

        cancellationToken.ThrowIfCancellationRequested();

        Finding[] findings = ExpectedFindings(
            text.Value,
            _literal)
            .Select(item =>
            {
                // Переводим независимый эталон в доменные находки по тем же глобальным координатам.
                Assert.True(TextRange.TryCreate(
                    item.Start,
                    item.Length,
                    out TextRange range,
                    out _));
                Assert.True(Finding.TryCreate(
                    range,
                    item.Category,
                    out Finding finding,
                    out _));

                return finding;
            })
            .ToArray();

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    /// <summary>
    /// Создаёт доменную находку по локальной позиции литерала в окне.
    /// </summary>
    /// <param name="start">Локальное начало найденного литерала.</param>
    /// <returns>Валидная находка категории телефона.</returns>
    private Finding CreateLocalFinding(int start)
    {
        // Длина диапазона равна фактической длине литерала в единицах UTF-16.
        Assert.True(TextRange.TryCreate(
            start,
            _literal.Length,
            out TextRange range,
            out _));
        Assert.True(Finding.TryCreate(
            range,
            EntityCategory.Phone,
            out Finding finding,
            out _));

        return finding;
    }
}
