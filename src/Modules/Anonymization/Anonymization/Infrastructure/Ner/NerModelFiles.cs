using System.Security.Cryptography;

namespace Anonymizer.Anonymization.Infrastructure.Ner;

/// <summary>
/// Проверяет фиксированную ревизию локальной модели и словаря перед загрузкой.
/// Не выполняет сетевых запросов и не открывает произвольные графы ONNX.
/// </summary>
internal static class NerModelFiles
{
    internal const string Revision = "a9e5d96ca5685c058b2c202be9d2d64a62d5caa3";

    /// <summary>
    /// Закреплённый размер файла ONNX.
    /// </summary>
    private const int ModelSize = 116_499_376;

    /// <summary>
    /// Закреплённый размер файла токенизатора.
    /// </summary>
    private const int TokenizerSize = 2_413_536;

    /// <summary>
    /// Закреплённый размер конфигурации модели.
    /// </summary>
    private const int ConfigSize = 1_922;

    /// <summary>
    /// SHA-256 закреплённого файла ONNX.
    /// </summary>
    private const string ModelHash = "7888B5191895712997D389944F845A13CC56D7A2C024CA58D624FBBF8BB45C84";

    /// <summary>
    /// SHA-256 закреплённого токенизатора.
    /// </summary>
    private const string TokenizerHash = "F3C1FA8B6D1D9A7C00682ED3E15539D0B6BCEC839C300764E3CB1F3C12F7B16F";

    /// <summary>
    /// SHA-256 закреплённой конфигурации.
    /// </summary>
    private const string ConfigHash = "02DD021896FA611D4B95316C534E06F8F444F6DF0D2E8B976597F5A83F375C96";

    /// <summary>
    /// Проверяет комплект при явном включении NER, до запуска обработки документов.
    /// </summary>
    internal static void Verify(string directory)
    {
        VerifyFile(
            directory,
            "model.onnx",
            ModelSize,
            ModelHash);
        VerifyFile(
            directory,
            "tokenizer.json",
            TokenizerSize,
            TokenizerHash);
        VerifyFile(
            directory,
            "config.json",
            ConfigSize,
            ConfigHash);
    }

    /// <summary>
    /// Читает только закреплённый граф и повторно проверяет фактически загруженные байты.
    /// </summary>
    internal static byte[] ReadModel(string directory)
    {
        return ReadFile(
            directory,
            "model.onnx",
            ModelSize,
            ModelHash);
    }

    /// <summary>
    /// Читает только закреплённый словарь.
    /// </summary>
    internal static byte[] ReadTokenizer(string directory)
    {
        return ReadFile(
            directory,
            "tokenizer.json",
            TokenizerSize,
            TokenizerHash);
    }

    /// <summary>
    /// Проверяет размер и хеш закреплённого файла модели.
    /// </summary>
    private static void VerifyFile(
        string directory,
        string fileName,
        int size,
        string expectedHash)
    {
        using FileStream stream = OpenFile(
            directory,
            fileName,
            size);

        VerifyHash(
            SHA256.HashData(stream),
            expectedHash);
    }

    /// <summary>
    /// Читает проверенный локальный файл модели.
    /// </summary>
    private static byte[] ReadFile(
        string directory,
        string fileName,
        int size,
        string expectedHash)
    {
        using FileStream stream = OpenFile(
            directory,
            fileName,
            size);

        byte[] content = GC.AllocateUninitializedArray<byte>(size);

        try
        {
            stream.ReadExactly(content);
        }
        catch (IOException)
        {
            throw new InvalidOperationException("Не удалось прочитать закреплённую модель NER.");
        }

        VerifyHash(
            SHA256.HashData(content),
            expectedHash);

        return content;
    }

    /// <summary>
    /// Открывает известный файл комплекта модели с проверкой размера.
    /// </summary>
    private static FileStream OpenFile(
        string directory,
        string fileName,
        int size)
    {
        try
        {
            var stream = new FileStream(
                Path.Combine(
                    directory,
                    fileName),
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);

            if (stream.Length != size)
            {
                stream.Dispose();

                throw new InvalidOperationException("Размер файла модели NER не соответствует закреплённой ревизии.");
            }

            return stream;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Не удалось открыть файлы локальной модели NER.");
        }
    }

    /// <summary>
    /// Проверяет SHA-256 содержимого закреплённого файла.
    /// </summary>
    private static void VerifyHash(
        ReadOnlySpan<byte> actualHash,
        string expectedHash)
    {
        if (!CryptographicOperations.FixedTimeEquals(
                actualHash,
                Convert.FromHexString(expectedHash)))
        {
            throw new InvalidOperationException("Контрольная сумма файла модели NER не совпала.");
        }
    }
}
