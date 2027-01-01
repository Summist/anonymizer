using System.Runtime.InteropServices;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

namespace Anonymizer.Anonymization.Application.Features.ScanText;

/// <summary>Проверяет и упорядочивает выдачу детекторов в пределах одного окна с локальными координатами.</summary>
internal sealed class FindingNormalizer
{
    // Координаты относятся к строке с нулевым смещением и не превышают максимальный индекс.
    private const int _categoryBits = 2;
    private const int _startShift = 31 + _categoryBits;
    private const uint _categoryMask = (1u << _categoryBits) - 1;

    private readonly List<ulong> _items = [];
    private HashSet<ulong>? _keys;
    private bool _ascending = true;
    private bool _descending = true;

    /// <summary>Проверяет очередную выдачу сразу, не удерживая окно или коллекцию детектора.</summary>
    internal void Append(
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
            ulong key = GetKey(finding);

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
                ulong previousKey = _items[^1];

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

                    _keys = new HashSet<ulong>(Math.Max(
                        _items.Count,
                        estimate));

                    foreach (ulong previous in _items)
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

    /// <summary>Завершает нормализацию целого документа без смещения.</summary>
    internal ScannedTextDto Finish(CancellationToken cancellationToken)
    {
        // Полная строка начинается с нуля.
        return Finish(
            0,
            cancellationToken);
    }

    /// <summary>Завершает обработку и материализует независимую выдачу один раз в конце запроса.</summary>
    internal ScannedTextDto Finish(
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

    /// <summary>Формирует упорядоченный ключ уже проверенной находки в пределах одной строки.</summary>
    private static ulong GetKey(Finding finding)
    {
        // Координаты внутри одной строки занимают до 31 бита каждая. Остаток отводим категории.
        uint category = (uint)finding.Category;

        if (category > _categoryMask)
        {
            throw new InvalidOperationException("Категория выходит за пределы ключа находки.");
        }

        return ((ulong)finding.Range.Start << _startShift) | ((ulong)finding.Range.Length << _categoryBits) | category;
    }

    /// <summary>Сортирует точные ключи смешанной выдачи и восстанавливает все три поля результата.</summary>
    private static ScannedTextDto CreateMixedResult(
        HashSet<ulong> uniqueKeys,
        long offset,
        CancellationToken cancellationToken)
    {
        // Порядок чисел совпадает с порядком начала, длины и категории.
        ulong[] keys = uniqueKeys.ToArray();

        cancellationToken.ThrowIfCancellationRequested();

        Array.Sort(keys);

        cancellationToken.ThrowIfCancellationRequested();

        // Исходный текст и коллекции детекторов в результат не попадают.
        return CreateResult(
            keys,
            offset,
            cancellationToken);
    }

    /// <summary>Восстанавливает итоговые глобальные координаты из упорядоченных локальных ключей.</summary>
    private static ScannedTextDto CreateResult(
        ReadOnlySpan<ulong> keys,
        long offset,
        CancellationToken cancellationToken)
    {
        // Смещение не входит в ключ, поэтому начало документа может выходить за диапазон индекса строки.
        var output = new FindingDto[keys.Length];

        for (int i = 0; i < keys.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ulong key = keys[i];

            output[i] = new FindingDto(
                checked(offset + (long)(key >> _startShift)),
                (long)((key >> _categoryBits) & int.MaxValue),
                (EntityCategory)(key & _categoryMask));
        }

        cancellationToken.ThrowIfCancellationRequested();

        return new ScannedTextDto(output);
    }
}
