using System.Text.Json.Serialization;

namespace Anonymizer.Anonymization.Benchmarks.Serialization;

/// <summary>
/// Исходно сгенерированный контекст System.Text.Json для массива DTO находок в экспериментах с сериализацией.
/// </summary>
/// <remarks>
/// В продуктовом коде контекст будет свой, у модуля контрактов; здесь он нужен только для сравнения подходов.<br/>
/// Имена JSON-свойств задаются в camelCase, чтобы совпадать с типичным контрактом HTTP API.
/// </remarks>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(FindingJsonDto[]))]
internal sealed partial class BenchmarkJsonContext : JsonSerializerContext
{
}
