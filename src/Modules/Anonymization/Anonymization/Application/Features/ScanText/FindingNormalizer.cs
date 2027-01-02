using System.Runtime.InteropServices;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>
/// Проверяет и упорядочивает выдачу детекторов в пределах одного окна с локальными координатами.
/// </summary>
/// <remarks>
/// Один экземпляр предназначен для накопления находок одного окна и однократного завершения со смещением исходного текста.
/// Точные повторы исключаются, а пересекающиеся диапазоны с различными координатами или категориями сохраняются для последующего ревью.
/// До формирования DTO хранятся только числовые ключи, без исходного текста и коллекций детекторов.
/// </remarks>
public sealed class FindingNormalizer
{
    // Координаты относятся к строке с нулевым смещением и не превышают максимальный индекс.
    /// <summary>
    /// Ширина категории в упорядоченном ключе находки.
    /// </summary>
    private const int CategoryBits = 32;

    /// <summary>
    /// Сдвиг локального начала в ключе нормализации.
    /// </summary>
    private const int StartShift = 31 + CategoryBits;

    /// <summary>
    /// Маска категории при распаковке ключа.
    /// </summary>
    private const uint CategoryMask = uint.MaxValue;

    /// <summary>
    /// Последовательность уникальных ключей до нарушения порядка.
    /// </summary>
    private readonly List<UInt128> _items = [];

    /// <summary>
    /// Множество уникальных ключей смешанной выдачи.
    /// </summary>
    private HashSet<UInt128>? _keys;

    /// <summary>
    /// Признак сохранения возрастающего порядка ключей.
    /// </summary>
    private bool _ascending = true;

    /// <summary>
    /// Признак сохранения обратного порядка ключей.
    /// </summary>
    private bool _descending = true;

    /// <summary>
    /// Проверяет очередную выдачу сразу, не удерживая окно или коллекцию детектора.
    /// </summary>
    /// <param name="text">Текст текущего окна с локальным началом, соответствующим нулю.</param>
    /// <param name="findings">Находки очередного детектора в локальных координатах окна.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <remarks>
    /// Диапазоны проверяются относительно переданного текста и границ суррогатных пар. Некорректная выдача означает нарушение контракта детектора.
    /// Порядок проверяется и на стыках нескольких вызовов; при смене направления накопитель переходит на множество уникальных ключей.
    /// </remarks>
    public void Append(
        ReadOnlySpan<char> text,
        IReadOnlyList<Finding> findings,
        CancellationToken cancellationToken)
    {
        // После 32 различных значений избегаем очередного удвоения списка для плотной выдачи.
        // Ограничиваем подсказку размера объёмом наибольшей измеренной серии.
        const int sampleSize = 32;
        const int capacityLimit = 100_000;

        int examined = 0;

        foreach (Finding finding in findings)
        {
            // Один детектор может вернуть большой список, проверяем отмену и внутри обхода.
            cancellationToken.ThrowIfCancellationRequested();

            // Внутренний потребитель проверяет общее правило напрямую без упаковки подтверждённого диапазона в Result.
            OperationError? rangeError = SourceText.ValidateRangeCore(
                text,
                0,
                finding.Range);

            if (rangeError is not null)
            {
                // Некорректный диапазон детектора — техническая ошибка; в диагностике остаётся только код причины.
                throw new InvalidOperationException(
                    $"Детектор вернул некорректный диапазон находки: {rangeError.Code}.");
            }

            // Числовой порядок ключей совпадает с порядком трёх полей находки.
            UInt128 key = GetKey(finding);

            // После первого нарушения порядка достаточно сохранить только уникальные ключи.
            if (_keys is not null)
            {
                _keys.Add(key);
                continue;
            }

            // Если префикс содержит повторы, оставляем обычный рост списка.
            examined++;

            if (examined == sampleSize + 1 && _items.Count == sampleSize)
            {
                _items.EnsureCapacity(Math.Min(
                    findings.Count,
                    capacityLimit));
            }

            // Проверяем направление и на стыках детекторов. Точные повторы не задают направления.
            if (_items.Count > 0)
            {
                UInt128 previousKey = _items[^1];

                if (previousKey == key)
                {
                    continue;
                }

                _ascending &= previousKey < key;
                _descending &= previousKey > key;

                if (!_ascending && !_descending)
                {
                    // При смене направления ранее собранная часть уже уникальна.
                    // Резервируем десятую часть входа для частых повторов, множество при необходимости вырастет.
                    int estimate = Math.Min(
                        findings.Count,
                        capacityLimit) / 10;

                    _keys = new HashSet<UInt128>(Math.Max(
                        _items.Count,
                        estimate));

                    foreach (UInt128 previous in _items)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        _keys.Add(previous);
                    }

                    _keys.Add(key);
                    continue;
                }
            }

            _items.Add(key);
        }
    }

    /// <summary>
    /// Завершает нормализацию целого документа без смещения.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>DTO уникальных находок в локальных координатах исходной строки, отсортированных по началу, длине и категории.</returns>
    /// <remarks>
    /// Перегрузка соответствует исходному документу с нулевым смещением; завершение выполняется один раз.
    /// </remarks>
    public ScannedTextDto Finish(CancellationToken cancellationToken)
    {
        // Полная строка начинается с нуля.
        return Finish(
            0,
            cancellationToken);
    }

    /// <summary>
    /// Завершает обработку и материализует независимую выдачу один раз в конце запроса.
    /// </summary>
    /// <param name="offset">Глобальное начало окна в единицах UTF-16, прибавляемое к локальным координатам.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>DTO уникальных находок в глобальных координатах, упорядоченных по началу, длине и категории.</returns>
    /// <remarks>
    /// Завершает накопление; для убывающего порядка разворачивает рабочий список, а смешанный набор сортирует.
    /// После вызова накопитель не следует повторно использовать.
    /// </remarks>
    public ScannedTextDto Finish(
        long offset,
        CancellationToken cancellationToken)
    {
        // Для обратного порядка достаточно разворота. Сортируем только смешанную выдачу.
        cancellationToken.ThrowIfCancellationRequested();

        if (_keys is not null)
        {
            return CreateMixedResult(
                _keys,
                offset,
                cancellationToken);
        }

        if (!_ascending)
        {
            _items.Reverse();
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Список больше не меняется. Читаем его без промежуточного копирования ключей.
        return CreateResult(
            CollectionsMarshal.AsSpan(_items),
            offset,
            cancellationToken);
    }

    /// <summary>
    /// Формирует упорядоченный ключ уже проверенной находки в пределах одной строки.
    /// </summary>
    /// <param name="finding">Находка с предварительно проверенными локальными координатами.</param>
    /// <returns>Числовой ключ, порядок которого совпадает с порядком начала, длины и категории.</returns>
    /// <remarks>
    /// Для начала и длины используются по 31 биту, категория занимает 32 бита. Неизвестная категория приводит к техническому исключению.
    /// </remarks>
    private static UInt128 GetKey(Finding finding)
    {
        // Координаты занимают по 31 биту, категория — 32 бита. Ключ UInt128 сохраняет все значения.
        uint category = (uint)finding.Category;

        if (!Enum.IsDefined(finding.Category))
        {
            throw new InvalidOperationException("Категория выходит за пределы ключа находки.");
        }

        return ((UInt128)finding.Range.Start << StartShift) | ((UInt128)finding.Range.Length << CategoryBits) | category;
    }

    /// <summary>
    /// Сортирует точные ключи смешанной выдачи и восстанавливает все три поля результата.
    /// </summary>
    /// <param name="uniqueKeys">Множество уникальных ключей смешанной выдачи.</param>
    /// <param name="offset">Глобальное начало окна в единицах UTF-16.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>DTO глобальных координат находок после сортировки ключей.</returns>
    private static ScannedTextDto CreateMixedResult(
        HashSet<UInt128> uniqueKeys,
        long offset,
        CancellationToken cancellationToken)
    {
        // Порядок чисел совпадает с порядком начала, длины и категории.
        UInt128[] keys = uniqueKeys.ToArray();

        cancellationToken.ThrowIfCancellationRequested();

        Array.Sort(keys);

        cancellationToken.ThrowIfCancellationRequested();

        // Исходный текст и коллекции детекторов в результат не попадают.
        return CreateResult(
            keys,
            offset,
            cancellationToken);
    }

    /// <summary>
    /// Восстанавливает итоговые глобальные координаты из упорядоченных локальных ключей.
    /// </summary>
    /// <param name="keys">Упорядоченная последовательность уникальных локальных ключей.</param>
    /// <param name="offset">Глобальное начало окна в единицах UTF-16.</param>
    /// <param name="cancellationToken">Токен отмены операции.</param>
    /// <returns>Самостоятельный DTO находок, не содержащий ссылки на исходный текст или рабочую коллекцию.</returns>
    private static ScannedTextDto CreateResult(
        ReadOnlySpan<UInt128> keys,
        long offset,
        CancellationToken cancellationToken)
    {
        // Смещение не входит в ключ, поэтому начало документа может выходить за диапазон индекса строки.
        var output = new FindingDto[keys.Length];

        for (int i = 0; i < keys.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            UInt128 key = keys[i];

            output[i] = new FindingDto(
                checked(offset + (long)(key >> StartShift)),
                (long)((key >> CategoryBits) & int.MaxValue),
                (EntityCategory)(uint)(key & CategoryMask));
        }

        cancellationToken.ThrowIfCancellationRequested();

        return new ScannedTextDto(output);
    }
}
