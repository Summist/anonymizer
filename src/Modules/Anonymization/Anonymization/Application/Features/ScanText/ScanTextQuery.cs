using Anonymizer.BuildingBlocks.Authorization;
using Anonymizer.BuildingBlocks.CQRS;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Запрашивает поиск кандидатов-находок персональных данных в переданном тексте.
/// </summary>
/// <remarks>
/// Запрос хранит исходный текст без обрезки и нормализации: координаты находок должны относиться к тому же тексту.<br/>
/// Текст может быть персональными данными, поэтому строковое представление запроса не раскрывает его содержимое.<br/>
/// Сценарий доступен только пользователю с подтверждённой личностью; отдельное системное разрешение не требуется.<br/>
/// Наружу запрос выполняется через <c>IPipeline&lt;ScanTextQuery, Result&lt;ScannedTextDto, PipelineError&gt;&gt;</c>.
/// </remarks>
[RequireAuthentication]
public sealed record ScanTextQuery : IQuery<ScannedTextDto>
{
    /// <summary>
    /// Создаёт запрос сканирования текста без изменения переданного значения.
    /// </summary>
    /// <param name="text">Исходный текст для сканирования или <see langword="null"/> для последующей ошибки валидации.</param>
    public ScanTextQuery(string? text)
    {
        // Сохраняем исходный текст как есть: обрезка или нормализация сдвинули бы координаты находок.
        Text = text;
    }

    /// <summary>
    /// Возвращает исходный текст запроса или <see langword="null"/>, если он не был передан.
    /// </summary>
    public string? Text { get; }

    /// <summary>
    /// Возвращает имя типа запроса без исходного текста.
    /// </summary>
    /// <returns>Строка <c>ScanTextQuery</c>.</returns>
    /// <remarks>
    /// Исходный текст не должен попадать в логи и сообщения об ошибках при случайном выводе запроса.
    /// </remarks>
    public override string ToString()
    {
        // Не печатаем Text: он может содержать персональные данные.
        return nameof(ScanTextQuery);
    }
}
