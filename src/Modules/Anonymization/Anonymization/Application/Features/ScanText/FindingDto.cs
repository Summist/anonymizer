using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Содержит безопасное представление кандидата-находки в результате сканирования текста.
/// </summary>
/// <param name="Start">Глобальное начало диапазона находки в UTF-16-координатах документа.</param>
/// <param name="Length">Длина диапазона находки в UTF-16-единицах; всегда положительна.</param>
/// <param name="Category">Категория возможных персональных данных.</param>
/// <remarks>
/// DTO не содержит исходный текст, его фрагмент или значение находки.<br/>
/// Категория передаётся доменным перечислением; коды маркеров и представления будут определяться отдельно.
/// </remarks>
public sealed record FindingDto(
    long Start,
    long Length,
    EntityCategory Category);
