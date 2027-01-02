using System.Security.Cryptography;
using System.Text;

using Anonymizer.Anonymization.Domain.Categories;
using Anonymizer.Anonymization.Domain.Errors;
using Anonymizer.Anonymization.Domain.Findings;
using Anonymizer.Anonymization.Domain.Markers;
using Anonymizer.Anonymization.Domain.Text;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Domain.Markers;

/// <summary>
/// Проверяет обратимую замену, подлинность маркеров и границы находок.
/// </summary>
public sealed class MarkerEngineTests
{
    private const string ProjectTag = "P1";

    private readonly MarkerEngine _engine = new();
    private readonly byte[] _key = Enumerable.Range(
        1,
        32).Select(value => (byte)value).ToArray();

    /// <summary>
    /// Повторяющееся значение получает один маркер, а порядок входных находок не влияет на результат.
    /// </summary>
    [Fact]
    public void Export_RepeatedValue_ReturnsStableMarkerAndRestoresOriginal()
    {
        const string first = "test@example.test";
        const string second = "192.0.2.1";
        string source = $"{first}; {second}; {first}";

        MarkerExportResult exported = ExportSuccess(
            source,
            [
                CreateFinding(
                    source.LastIndexOf(
                        first,
                        StringComparison.Ordinal),
                    first.Length,
                    EntityCategory.Email),
                CreateFinding(
                    source.IndexOf(
                        second,
                        StringComparison.Ordinal),
                    second.Length,
                    EntityCategory.IpAddress),
                CreateFinding(
                    0,
                    first.Length,
                    EntityCategory.Email)
            ],
            ProjectTag,
            _key,
            []);

        MarkerEntry email = exported.Entries[0];
        MarkerEntry ip = exported.Entries[1];

        Assert.Equal(
            "⟦ANON-P1-EMAIL-1-1-01D17BC692E89742189E408684097C69⟧",
            email.Marker);
        Assert.Matches(
            @"^⟦ANON-P1-IP_ADDRESS-2-1-[A-F0-9]{32}⟧$",
            ip.Marker);
        Assert.Equal(
            2,
            exported.Entries.Count);
        Assert.Equal(
            $"{email.Marker}; {ip.Marker}; {email.Marker}",
            exported.Text);
        Assert.DoesNotContain(
            first,
            exported.Text);
        Assert.DoesNotContain(
            second,
            exported.Text);
        Assert.Equal(
            3,
            exported.Matches.Count);
        Assert.Equal(
            new MarkerExportMatch(
                0,
                first.Length,
                email.Marker),
            exported.Matches[0]);

        MarkerRestoreResult restored = _engine.Restore(
            exported.Text,
            ProjectTag,
            _key,
            exported.Entries);

        Assert.Empty(restored.Errors);
        Assert.Equal(
            3,
            restored.RestoredCount);
        Assert.Equal(
            source,
            restored.Text);
    }

    /// <summary>
    /// Каталог сохраняется при последовательной обработке сегментов, разные категории получают разные номера.
    /// </summary>
    [Fact]
    public void Export_WithCatalog_MergesEntriesAndPreservesIds()
    {
        const string source = "sample";

        MarkerExportResult first = ExportSuccess(
            source,
            [CreateFinding(
                0,
                source.Length,
                EntityCategory.Login)],
            ProjectTag,
            _key,
            []);

        MarkerExportResult repeated = ExportSuccess(
            source,
            [CreateFinding(
                0,
                source.Length,
                EntityCategory.Login)],
            ProjectTag,
            _key,
            first.Entries);

        MarkerExportResult different = ExportSuccess(
            source,
            [CreateFinding(
                0,
                source.Length,
                EntityCategory.Secret)],
            ProjectTag,
            _key,
            repeated.Entries);

        Assert.Equal(
            first.Text,
            repeated.Text);
        Assert.Single(repeated.Entries);
        Assert.Equal(
            2,
            different.Entries.Count);
        Assert.Equal(
            first.Entries[0],
            different.Entries[0]);
        Assert.NotEqual(
            first.Text,
            different.Text);
        Assert.Matches(
            @"^⟦ANON-P1-SECRET-2-1-[A-F0-9]{32}⟧$",
            different.Text);
    }

    /// <summary>
    /// Все категории имеют собственное стабильное обозначение маркера.
    /// </summary>
    [Fact]
    public void Export_AllCategories_ProducesDistinctAuthenticatedMarkers()
    {
        var markers = new HashSet<string>();

        foreach (EntityCategory category in Enum.GetValues<EntityCategory>())
        {
            MarkerExportResult exported = ExportSuccess(
                "x",
                [CreateFinding(
                    0,
                    1,
                    category)],
                ProjectTag,
                _key,
                []);

            Assert.True(markers.Add(exported.Text));

            MarkerRestoreResult restored = _engine.Restore(
                exported.Text,
                ProjectTag,
                _key,
                exported.Entries);

            Assert.Empty(restored.Errors);
            Assert.Equal(
                "x",
                restored.Text);
        }

        Assert.Equal(
            23,
            markers.Count);
    }

    /// <summary>
    /// ASCII-диалект использует ту же подпись, что и исходный Unicode-маркер.
    /// </summary>
    [Fact]
    public void Restore_AsciiMarker_RestoresOriginal()
    {
        MarkerExportResult exported = ExportSingle("sample");
        string ascii = exported.Text.Replace(
            "⟦",
            "[[").Replace(
                "⟧",
                "]]");

        MarkerRestoreResult restored = _engine.Restore(
            ascii,
            ProjectTag,
            _key,
            exported.Entries);

        Assert.Empty(restored.Errors);
        Assert.Equal(
            1,
            restored.RestoredCount);
        Assert.Equal(
            "sample",
            restored.Text);
        MarkerRestoreMatch match = Assert.Single(restored.Matches);
        Assert.Equal(
            0,
            match.Start);
        Assert.Equal(
            ascii.Length,
            match.Length);
        Assert.Equal(
            "sample",
            match.Original);
    }

    /// <summary>
    /// Изменение контрольной суммы исключает восстановление любых маркеров запроса.
    /// </summary>
    [Fact]
    public void Restore_TamperedMarker_FailsWholeOperation()
    {
        MarkerExportResult exported = ExportSingle("sample");
        string tampered = exported.Text[..^2] + (exported.Text[^2] == '0' ? '1' : '0') + "⟧";
        string source = exported.Text + "; " + tampered;

        MarkerRestoreResult restored = _engine.Restore(
            source,
            ProjectTag,
            _key,
            exported.Entries);

        Assert.Equal(
            source,
            restored.Text);
        Assert.Equal(
            0,
            restored.RestoredCount);
        Assert.Empty(restored.Matches);
        Assert.Contains(
            "anonymization.marker_invalid_checksum",
            restored.Errors);
        Assert.DoesNotContain(
            "sample",
            restored.ToString());
    }

    /// <summary>
    /// Тег другого проекта не даёт разрешить маркер даже с таким же ключом и идентификатором.
    /// </summary>
    [Fact]
    public void Restore_MarkerFromAnotherProject_FailsClosed()
    {
        MarkerExportResult local = ExportSingle("local");
        MarkerExportResult foreign = ExportSuccess(
            "foreign",
            [CreateFinding(
                0,
                7,
                EntityCategory.Login)],
            "P2",
            _key,
            []);

        MarkerRestoreResult restored = _engine.Restore(
            foreign.Text,
            ProjectTag,
            _key,
            local.Entries);

        Assert.Equal(
            foreign.Text,
            restored.Text);
        Assert.Equal(
            0,
            restored.RestoredCount);
        Assert.Empty(restored.Matches);
        Assert.Contains(
            "anonymization.marker_foreign_project",
            restored.Errors);
    }

    /// <summary>
    /// Маркер без соответствующей записи каталога не раскрывает данные.
    /// </summary>
    [Fact]
    public void Restore_MissingCatalogEntry_FailsClosed()
    {
        MarkerExportResult exported = ExportSingle("sample");

        MarkerRestoreResult restored = _engine.Restore(
            exported.Text,
            ProjectTag,
            _key,
            []);

        Assert.Equal(
            exported.Text,
            restored.Text);
        Assert.Equal(
            0,
            restored.RestoredCount);
        Assert.Empty(restored.Matches);
        Assert.Contains(
            "anonymization.marker_unknown",
            restored.Errors);
    }

    /// <summary>
    /// Некорректный синтаксис в общей выдаче не допускает частичного восстановления.
    /// </summary>
    [Theory]
    [InlineData("⟦ANON-P1-EMAIL-1-1-ABC")]
    [InlineData("[[ANON-P1-LOGIN-1-1-AB⟧")]
    [InlineData("⟦anon-P1-LOGIN-1-1-ABC⟧")]
    [InlineData("⟦ANON-P1-LOGIN-01-1-ABC⟧")]
    [InlineData("⟦ANON-P1-LOGIN-1-2-ABC⟧")]
    public void Restore_MalformedMarker_FailsWholeOperation(string malformed)
    {
        MarkerExportResult exported = ExportSingle("sample");
        string source = exported.Text + " " + malformed;

        MarkerRestoreResult restored = _engine.Restore(
            source,
            ProjectTag,
            _key,
            exported.Entries);

        Assert.Equal(
            source,
            restored.Text);
        Assert.Equal(
            0,
            restored.RestoredCount);
        Assert.Empty(restored.Matches);
        Assert.Contains(
            "anonymization.marker_malformed",
            restored.Errors);
    }

    /// <summary>
    /// Подпись каталога связывает маркер не только с проектом и номером, но и с оригиналом.
    /// </summary>
    [Fact]
    public void Restore_AlteredCatalogOriginal_FailsClosed()
    {
        MarkerExportResult exported = ExportSingle("sample");
        MarkerEntry tampered = exported.Entries[0] with { Original = "other" };

        MarkerRestoreResult restored = _engine.Restore(
            exported.Text,
            ProjectTag,
            _key,
            [tampered]);

        Assert.Equal(
            exported.Text,
            restored.Text);
        Assert.Equal(
            0,
            restored.RestoredCount);
        Assert.Empty(restored.Matches);
        Assert.Contains(
            "anonymization.marker_invalid_catalog",
            restored.Errors);
    }

    /// <summary>
    /// Ключ другого проекта не позволяет открыть каталог.
    /// </summary>
    [Fact]
    public void Restore_WrongKey_FailsClosed()
    {
        MarkerExportResult exported = ExportSingle("sample");

        MarkerRestoreResult restored = _engine.Restore(
            exported.Text,
            ProjectTag,
            new byte[32],
            exported.Entries);

        Assert.Equal(
            exported.Text,
            restored.Text);
        Assert.Equal(
            0,
            restored.RestoredCount);
        Assert.Empty(restored.Matches);
        Assert.Contains(
            "anonymization.marker_invalid_catalog",
            restored.Errors);
    }

    /// <summary>
    /// Двойной номер в каталоге не позволяет выбрать неоднозначный оригинал.
    /// </summary>
    [Fact]
    public void Export_DuplicateCatalogId_RejectsCorruptCatalog()
    {
        MarkerExportResult first = ExportSingle("first");
        MarkerExportResult second = ExportSingle("second");

        OperationError error = Assert.IsType<OperationError>(_engine.Export(
            "new",
            [],
            ProjectTag,
            _key,
            [first.Entries[0], second.Entries[0]]).Value);

        Assert.Equal(
            MarkerErrorCodes.InvalidCatalog,
            error.Code);
        Assert.DoesNotContain(
            first.Text,
            error.Message);
        Assert.DoesNotContain(
            second.Text,
            error.Message);
    }

    /// <summary>
    /// Пересечения и точные дубли принятых находок отклоняются.
    /// </summary>
    [Theory]
    [InlineData(
        0,
        3,
        0,
        3)]
    [InlineData(
        0,
        3,
        1,
        2)]
    [InlineData(
        0,
        3,
        2,
        3)]
    public void Export_OverlappingFindings_RejectsSelection(
        int firstStart,
        int firstLength,
        int secondStart,
        int secondLength)
    {
        OperationError error = Assert.IsType<OperationError>(_engine.Export(
            "abcdef",
            [
                CreateFinding(
                    firstStart,
                    firstLength,
                    EntityCategory.Person),
                CreateFinding(
                    secondStart,
                    secondLength,
                    EntityCategory.Login)
            ],
            ProjectTag,
            _key,
            []).Value);

        Assert.Equal(
            MarkerErrorCodes.InvalidSelection,
            error.Code);
    }

    /// <summary>
    /// Находка не может указывать за пределы или разрывать суррогатную пару.
    /// </summary>
    [Theory]
    [InlineData(
        4,
        2)]
    [InlineData(
        1,
        1)]
    [InlineData(
        2,
        2)]
    public void Export_InvalidRange_RejectsSelection(
        int start,
        int length)
    {
        OperationError error = Assert.IsType<OperationError>(_engine.Export(
            "a😀b",
            [CreateFinding(
                start,
                length,
                EntityCategory.Person)],
            ProjectTag,
            _key,
            []).Value);

        Assert.Equal(
            MarkerErrorCodes.InvalidSelection,
            error.Code);
    }

    /// <summary>
    /// Соседние и полноценные Unicode-диапазоны допустимы.
    /// </summary>
    [Fact]
    public void Export_AdjacentUnicodeFindings_RestoresExactly()
    {
        const string source = "a😀b";

        MarkerExportResult exported = ExportSuccess(
            source,
            [
                CreateFinding(
                    1,
                    2,
                    EntityCategory.Person),
                CreateFinding(
                    3,
                    1,
                    EntityCategory.Login)
            ],
            ProjectTag,
            _key,
            []);

        MarkerRestoreResult restored = _engine.Restore(
            exported.Text,
            ProjectTag,
            _key,
            exported.Entries);

        Assert.Empty(restored.Errors);
        Assert.Equal(
            source,
            restored.Text);
    }

    /// <summary>
    /// Восстановление не обрабатывает вложенную строку маркера второй раз.
    /// </summary>
    [Fact]
    public void Restore_ReplacedOriginalContainsMarker_DoesNotRestoreRecursively()
    {
        MarkerExportResult first = ExportSingle("sample");

        // Независимое построение подписанного каталога моделирует отметку из ранее импортированного источника.
        const string header = "ANON-P1-SECRET-2-1";

        byte[] material =
        [
            .. Encoding.ASCII.GetBytes(header),
            0,
            .. Encoding.Unicode.GetBytes(first.Text)
        ];

        byte[] hash = HMACSHA256.HashData(
            _key,
            material);

        string marker = $"⟦{header}-{Convert.ToHexString(hash.AsSpan(0, 16))}⟧";

        var nested = new MarkerEntry(
            marker,
            first.Text,
            EntityCategory.Secret);

        MarkerRestoreResult restored = _engine.Restore(
            marker,
            ProjectTag,
            _key,
            [first.Entries[0], nested]);

        Assert.Empty(restored.Errors);
        Assert.Equal(
            1,
            restored.RestoredCount);
        Assert.Equal(
            first.Text,
            restored.Text);
    }

    /// <summary>
    /// Экспорт не оставляет зарезервированный префикс исходного текста без обработки.
    /// </summary>
    [Fact]
    public void Export_ReservedMarker_ReturnsFailure()
    {
        MarkerExportResult first = ExportSingle("sample");

        OperationError unselected = Assert.IsType<OperationError>(_engine.Export(
            first.Text,
            [],
            ProjectTag,
            _key,
            []).Value);

        OperationError selected = Assert.IsType<OperationError>(_engine.Export(
            first.Text,
            [CreateFinding(
                0,
                first.Text.Length,
                EntityCategory.Secret)],
            ProjectTag,
            _key,
            []).Value);

        Assert.Equal(
            MarkerErrorCodes.Reserved,
            unselected.Code);
        Assert.Equal(
            MarkerErrorCodes.Reserved,
            selected.Code);
    }

    /// <summary>
    /// Строковые представления моделей не содержат оригиналов и маркеров.
    /// </summary>
    [Fact]
    public void Result_ToString_ContainsNoSensitiveData()
    {
        const string original = "synthetic-secret";

        MarkerExportResult exported = ExportSingle(original);

        MarkerRestoreResult restored = _engine.Restore(
            exported.Text,
            ProjectTag,
            _key,
            exported.Entries);

        Assert.DoesNotContain(
            original,
            exported.ToString());
        Assert.DoesNotContain(
            exported.Text,
            exported.ToString());
        Assert.DoesNotContain(
            original,
            exported.Entries[0].ToString());
        Assert.DoesNotContain(
            exported.Text,
            exported.Entries[0].ToString());
        Assert.DoesNotContain(
            original,
            restored.ToString());
    }


    /// <summary>
    /// Ограничивает увеличение результата от повторяющихся маркеров.
    /// </summary>
    [Fact]
    public void Restore_RepeatedLargeOriginal_RejectsExcessiveOutput()
    {
        string original = new string(
            'x',
            10_000);

        MarkerExportResult exported = ExportSingle(original);

        string source = string.Concat(Enumerable.Repeat(
            exported.Text,
            1_000));

        MarkerRestoreResult restored = _engine.Restore(
            source,
            ProjectTag,
            _key,
            exported.Entries);

        Assert.Contains(
            "anonymization.marker_output_too_large",
            restored.Errors);
        Assert.Equal(
            source,
            restored.Text);
        Assert.Equal(
            0,
            restored.RestoredCount);
        Assert.Empty(restored.Matches);
    }

    /// <summary>
    /// Ограничивает работу над повторными вхождениями большого оригинала до отказа.
    /// </summary>
    [Fact]
    public void Restore_RepeatedVeryLargeOriginal_RejectsWithBoundedAllocations()
    {
        string original = new string(
            'x',
            500_000);

        MarkerExportResult exported = ExportSingle(original);

        string source = string.Concat(Enumerable.Repeat(
            exported.Text,
            100));

        // Учитываем только восстановление, а не создание входа и каталога.
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();

        MarkerRestoreResult restored = _engine.Restore(
            source,
            ProjectTag,
            _key,
            exported.Entries);

        long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.Contains(
            MarkerErrorCodes.OutputTooLarge,
            restored.Errors);
        Assert.Equal(
            source,
            restored.Text);
        Assert.Equal(
            0,
            restored.RestoredCount);
        Assert.Empty(restored.Matches);

        // Старый вариант повторно выделял около 100 МБ для HMAC одного оригинала.
        Assert.InRange(
            allocated,
            0,
            16 * 1024 * 1024);
    }

    /// <summary>
    /// Отклоняет экспорт с избыточным увеличением выходного текста.
    /// </summary>
    [Fact]
    public void Export_ManyShortFindings_RejectsExcessiveOutput()
    {
        string source = new string(
            'x',
            100_000);

        Finding[] findings = Enumerable.Range(
            0,
            source.Length)
            .Select(index => CreateFinding(
                index,
                1,
                EntityCategory.Login))
            .ToArray();

        string projectTag = new string(
            'P',
            64);

        OperationError error = Assert.IsType<OperationError>(_engine.Export(
            source,
            findings,
            projectTag,
            _key,
            []).Value);

        Assert.Equal(
            MarkerErrorCodes.OutputTooLarge,
            error.Code);
    }


    private MarkerExportResult ExportSingle(string source)
    {
        return ExportSuccess(
            source,
            [CreateFinding(
                0,
                source.Length,
                EntityCategory.Login)],
            ProjectTag,
            _key,
            []);
    }

    private MarkerExportResult ExportSuccess(
        string source,
        IReadOnlyList<Finding> findings,
        string projectTag,
        byte[] key,
        IReadOnlyList<MarkerEntry> entries)
    {
        return Assert.IsType<MarkerExportResult>(_engine.Export(
            source,
            findings,
            projectTag,
            key,
            entries).Value);
    }


    private static Finding CreateFinding(
        int start,
        int length,
        EntityCategory category)
    {
        TextRange range = Assert.IsType<TextRange>(TextRange.Create(
            start,
            length).Value);

        return Assert.IsType<Finding>(Finding.Create(
            range,
            category).Value);
    }
}
