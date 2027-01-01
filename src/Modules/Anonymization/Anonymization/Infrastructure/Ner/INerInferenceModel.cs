namespace Anonymizer.Anonymization.Infrastructure.Ner;

/// <summary>
/// Контракт локального вывода модели: одна BIO-метка на входной токен.
/// </summary>
internal interface INerInferenceModel : IDisposable
{
    int[] Predict(
        ReadOnlySpan<int> tokenIds,
        CancellationToken cancellationToken);
}
