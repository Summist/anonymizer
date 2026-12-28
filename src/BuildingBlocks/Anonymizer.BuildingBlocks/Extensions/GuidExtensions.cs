namespace Anonymizer.BuildingBlocks.Extensions;

/// <summary>
/// Предоставляет расширения для работы с идентификаторами Guid.
/// </summary>
public static class GuidExtensions
{
    extension(Guid? value)
    {
        /// <summary>
        /// Получает идентификатор, если он задан и не равен Guid.Empty.
        /// </summary>
        /// <param name="result">Непустой идентификатор при успехе; иначе Guid.Empty.</param>
        /// <returns>Признак наличия непустого идентификатора.</returns>
        public bool TryGetNonEmpty(out Guid result)
        {
            result = value.GetValueOrDefault();

            return result != Guid.Empty;
        }
    }
}
