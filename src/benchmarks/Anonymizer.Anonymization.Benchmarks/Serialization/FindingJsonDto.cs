using Anonymizer.Anonymization.Domain.Categories;

namespace Anonymizer.Anonymization.Benchmarks.Serialization;

/// <summary>
/// Плоский DTO находки для экспериментов с сериализацией; повторяет только поля, нужные для JSON-ответа.
/// </summary>
/// <param name="Start">Начало диапазона в UTF-16-координатах.</param>
/// <param name="Length">Длина диапазона в UTF-16 code units.</param>
/// <param name="Category">Категория возможных персональных данных.</param>
internal readonly record struct FindingJsonDto(
    long Start,
    long Length,
    EntityCategory Category);
