using Anonymizer.Anonymization.Application.Features.ScanText;
using Anonymizer.Anonymization.Domain.Findings;

namespace Anonymizer.Anonymization.Benchmarks.Primitives;

/// <summary>
/// Формирует синтетическую нагрузку и вычисляет ожидаемый результат независимо от обработчика.
/// </summary>
internal static class ScanTextReference
{
    /// <summary>Создаёт выборку с заданной долей точных повторов и порядком.</summary>
    internal static Finding[] CreateInput(
        int count,
        int duplicates,
        string order)
    {
        // Одна уникальная находка остаётся даже при округлении на малых сериях.
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            count,
            PrimitiveInputs.DenseFindingCount);
        ArgumentOutOfRangeException.ThrowIfNegative(duplicates);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            duplicates,
            99);
        int unique = count - count * duplicates / 100;
        var input = new Finding[count];

        for (int i = 0; i < count; i++)
        {
            input[i] = PrimitiveInputs.DenseFindings[(int)((long)i * unique / count)];
        }

        // Разные профили меняют только порядок одного и того же набора.
        switch (order)
        {
            case "sorted":
                break;
            case "reverse":
                Array.Reverse(input);
                break;
            case "random":
                new Random(PrimitiveInputs.Seed).Shuffle(input);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(order));
        }

        return input;
    }

    /// <summary>Строит эталон по тройкам полей без доменного сравнения находок.</summary>
    internal static FindingDto[] Normalize(IEnumerable<Finding> input)
    {
        // Равенство и порядок кортежей задают независимую проверку всех трёх полей.
        return input.Select(item => (item.Range.Start, item.Range.Length, item.Category))
            .Distinct()
            .Order()
            .Select(key => new FindingDto(
                key.Start,
                key.Length,
                key.Category))
            .ToArray();
    }

    /// <summary>Сверяет оба режима с эталоном до начала замеров.</summary>
    internal static void Verify(
        string name,
        IEnumerable<Finding> input,
        ScannedTextDto ready,
        ScannedTextDto creating)
    {
        // Совпадения двух вызовов одного обработчика недостаточно для проверки правильности.
        FindingDto[] expected = Normalize(input);

        if (!expected.SequenceEqual(ready.Findings) || !expected.SequenceEqual(creating.Findings))
        {
            throw new InvalidOperationException($"Выдача сценария {name} расходится с эталоном.");
        }
    }
}
