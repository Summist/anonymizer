using Anonymizer.Anonymization.Application.Abstractions;

using Microsoft.Extensions.DependencyInjection;

namespace Anonymizer.Anonymization.Infrastructure.Ner;

/// <summary>
/// Регистрация дополнительного локального NER без автоматической загрузки весов.
/// </summary>
public static class LocalNerServiceCollectionExtensions
{
    /// <summary>
    /// Подключает закреплённый ONNX-комплект из абсолютного пути.
    /// Некорректная явная конфигурация отклоняется вместо отключения детектора.
    /// </summary>
    public static IServiceCollection AddLocalNer(
        this IServiceCollection services,
        string modelDirectory)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelDirectory);

        if (!Path.IsPathFullyQualified(modelDirectory))
        {
            throw new ArgumentException(
                "Укажите абсолютный путь к локальной модели NER.",
                nameof(modelDirectory));
        }

        NerModelFiles.Verify(modelDirectory);

        services.AddSingleton<IEntityDetector>(_ =>
        {
            var tokenizer = NerTokenizer.Create(
                NerModelFiles.ReadTokenizer(modelDirectory));

            var model = new OnnxNerInferenceModel(
                NerModelFiles.ReadModel(modelDirectory));

            return new NerEntityDetector(
                tokenizer,
                model);
        });

        return services;
    }
}
