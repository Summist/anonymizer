using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

using Anonymizer.Anonymization.Application.Abstractions.Documents;
using Anonymizer.Anonymization.Infrastructure.Documents;
using Anonymizer.BuildingBlocks.Results;

using Xunit;

namespace Anonymizer.Anonymization.Tests.Infrastructure.Documents;

/// <summary>
/// Проверяет сохранение форматов и безопасные границы чтения и записи документов.
/// </summary>
public sealed class DocumentAdapterTests
{
    /// <summary>
    /// Текст сохраняет BOM, переносы, суррогатные пары и позицию замен.
    /// </summary>
    [Theory]
    [InlineData(".txt")]
    [InlineData("MD")]
    public void Rewrite_Text_PreservesEncodingAndLayout(string extension)
    {
        var adapter = new DocumentAdapter();
        var encoding = new UTF8Encoding(true, true);
        byte[] source = [.. encoding.GetPreamble(), .. encoding.GetBytes("😀 abc\r\nend")];

        IReadOnlyList<DocumentTextSegment> segments = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            source,
            extension,
            CancellationToken.None).Value);

        Assert.Single(segments);
        Assert.Equal("😀 abc\r\nend", segments[0].Text);

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            extension,
            [new DocumentReplacement(0, 3, 3, "[MARK]")],
            CancellationToken.None).Value);

        Assert.Equal<byte>(
            [.. encoding.GetPreamble(), .. encoding.GetBytes("😀 [MARK]\r\nend")],
            result);
    }

    /// <summary>
    /// CSV разбирает экранирование кавычек, многострочные ячейки и сохраняет разделители.
    /// </summary>
    [Fact]
    public void Rewrite_Csv_RewritesOnlySelectedCell()
    {
        var adapter = new DocumentAdapter();
        byte[] source = Encoding.UTF8.GetBytes("name;note\r\n\"alpha;\";let\r\n\"x\"\"y\nz\";tail\r\n");

        IReadOnlyList<DocumentTextSegment> segments = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            source,
            ".csv",
            CancellationToken.None).Value);

        Assert.Equal(
            ["name", "note", "alpha;", "let", "x\"y\nz", "tail"],
            segments.Select(segment => segment.Text));

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".csv",
            [new DocumentReplacement(2, 0, 6, "safe;\"name")],
            CancellationToken.None).Value);

        Assert.Equal(
            "name;note\r\n\"safe;\"\"name\";let\r\n\"x\"\"y\nz\";tail\r\n",
            Encoding.UTF8.GetString(result));
    }

    /// <summary>
    /// Подстановка в CSV не создаёт формулу электронных таблиц.
    /// </summary>
    [Fact]
    public void Rewrite_Csv_NeutralizesFormula()
    {
        var adapter = new DocumentAdapter();

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            Encoding.UTF8.GetBytes("safe,other"),
            ".csv",
            [new DocumentReplacement(0, 0, 4, "=SUM(1+1)")],
            CancellationToken.None).Value);

        Assert.StartsWith("'=SUM", Encoding.UTF8.GetString(result));
    }

    /// <summary>
    /// DOCX объединяет текст форматированных фрагментов одной строки и заменяет их без утраты структуры.
    /// </summary>
    [Fact]
    public void Rewrite_Docx_PreservesRuns()
    {
        const string xml = """
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body>
                <w:p><w:r><w:rPr><w:b/></w:rPr><w:t>before al</w:t></w:r>
                <w:r><w:t>pha after</w:t></w:r></w:p>
                <w:p><w:r><w:t>second</w:t></w:r></w:p>
              </w:body>
            </w:document>
            """;

        var adapter = new DocumentAdapter();
        byte[] source = WordFile(xml);

        IReadOnlyList<DocumentTextSegment> segments = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            source,
            ".docx",
            CancellationToken.None).Value);

        Assert.Equal(
            ["before alpha after", "second"],
            segments.Select(segment => segment.Text));

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".docx",
            [new DocumentReplacement(0, 7, 5, "MARK")],
            CancellationToken.None).Value);

        IReadOnlyList<DocumentTextSegment> rewritten = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            result,
            ".docx",
            CancellationToken.None).Value);

        Assert.Equal(
            ["before MARK after", "second"],
            rewritten.Select(segment => segment.Text));

        var document = XDocument.Parse(
            GetEntry(
                result,
                "word/document.xml"));

        XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        Assert.Single(document.Descendants(word + "b"));
        Assert.Equal(3, document.Descendants(word + "r").Count());
        Assert.DoesNotContain("alpha", document.ToString());
    }

    /// <summary>
    /// XLSX обрабатывает ячейки общей таблицы строк независимо и удаляет старую таблицу.
    /// </summary>
    [Fact]
    public void Rewrite_Xlsx_ConvertsSharedStringsWithoutLeavingUnusedValues()
    {
        var adapter = new DocumentAdapter();
        byte[] source = ExcelFile(
            """
            <c r="A1" t="s"><v>0</v></c>
            <c r="B1" t="s"><v>0</v></c>
            <c r="C1"><v>42</v></c>
            """,
            """
            <si><r><t>al</t></r><r><t>pha</t></r></si>
            <si><t>unused-original</t></si>
            """);

        IReadOnlyList<DocumentTextSegment> segments = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            source,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal(
            ["alpha", "alpha", "42"],
            segments.Select(segment => segment.Text));

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".xlsx",
            [new DocumentReplacement(0, 0, 5, "MARK"), new DocumentReplacement(1, 0, 5, "OTHER")],
            CancellationToken.None).Value);

        IReadOnlyList<DocumentTextSegment> rewritten = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            result,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal(
            ["MARK", "OTHER", "42"],
            rewritten.Select(segment => segment.Text));

        using var stream = new MemoryStream(result);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);

        Assert.Null(zip.GetEntry("xl/sharedStrings.xml"));

        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            string value = reader.ReadToEnd();

            Assert.DoesNotContain("unused-original", value);
            Assert.DoesNotContain("alpha", value);
        }
    }

    /// <summary>
    /// Запись проверяет диапазоны и не разрезает суррогатную пару.
    /// </summary>
    [Theory]
    [InlineData(-1, 1, 1)]
    [InlineData(0, 0, 1)]
    [InlineData(0, 2, 100)]
    [InlineData(1, 2, 1)]
    [InlineData(0, 3, 0)]
    public void Rewrite_InvalidRanges_Fails(
        int segment,
        int start,
        int length)
    {
        var adapter = new DocumentAdapter();

        Assert.IsType<OperationError>(adapter.Rewrite(
            Encoding.UTF8.GetBytes("😀 text"),
            ".txt",
            [new DocumentReplacement(segment, start, length, "value")],
            CancellationToken.None).Value);
    }

    /// <summary>
    /// Пересекающиеся замены отклоняются вместо неоднозначной записи.
    /// </summary>
    [Fact]
    public void Rewrite_OverlappingRanges_Fails()
    {
        var adapter = new DocumentAdapter();

        Assert.IsType<OperationError>(adapter.Rewrite(
            Encoding.UTF8.GetBytes("0123456789"),
            ".txt",
            [new DocumentReplacement(0, 3, 4, "A"), new DocumentReplacement(0, 4, 2, "B")],
            CancellationToken.None).Value);
    }

    /// <summary>
    /// Внешние связи, DTD и опасные части архива отклоняются.
    /// </summary>
    [Fact]
    public void Read_UnsafeOfficeFiles_FailsClosed()
    {
        const string document = """
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body><w:p><w:r><w:t>text</w:t></w:r></w:p></w:body>
            </w:document>
            """;

        var adapter = new DocumentAdapter();

        Assert.IsType<OperationError>(adapter.Read(
            WordFile("<!DOCTYPE x [<!ENTITY z SYSTEM 'file:///local'>]>" + document),
            ".docx",
            CancellationToken.None).Value);

        Assert.IsType<OperationError>(adapter.Read(
            WordFile(
                document,
                ("word/../escape.xml", "<xml/>")),
            ".docx",
            CancellationToken.None).Value);

        Assert.IsType<OperationError>(adapter.Read(
            WordFile(
                document,
                ("word/vbaProject.bin", "fake macro")),
            ".docx",
            CancellationToken.None).Value);

        Assert.IsType<OperationError>(adapter.Read(
            WordFile(
                document,
                ("word/_rels/document.xml.rels", """
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink" Target="https://example.test/" TargetMode="External"/>
                    </Relationships>
                    """)),
            ".docx",
            CancellationToken.None).Value);

        Assert.IsType<OperationError>(adapter.Read(
            ExcelFile("<c r=\"A1\"><f>SUM(1+1)</f><v>2</v></c>", "<si><t>unused</t></si>"),
            ".xlsx",
            CancellationToken.None).Value);
    }

    /// <summary>
    /// DTO не раскрывают содержимое при стандартном строковом преобразовании.
    /// </summary>
    [Fact]
    public void Records_ToString_OmitText()
    {
        const string original = "synthetic-secret";

        Assert.DoesNotContain(original, new DocumentTextSegment(1, original).ToString());
        Assert.DoesNotContain(original, new DocumentReplacement(1, 0, 1, original).ToString());
    }

    /// <summary>
    /// Отмена прерывает обработку до разбора содержимого.
    /// </summary>
    [Fact]
    public void Read_Canceled_Throws()
    {
        var adapter = new DocumentAdapter();
        using var cancellation = new CancellationTokenSource();

        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => adapter.Read(
            [0],
            ".docx",
            cancellation.Token));
    }

    /// <summary>
    /// Метаданные автора, миниатюры, комментарии XML и неиспользуемые данные не остаются в DOCX.
    /// </summary>
    [Fact]
    public void Rewrite_Docx_RemovesMetadata()
    {
        const string main = """
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <!-- native-metadata-synthetic -->
              <w:body><w:p><w:r><w:t>content</w:t></w:r></w:p></w:body>
            </w:document>
            """;

        byte[] source = WordFile(
            main,
            ("docProps/core.xml", "<metadata>native-metadata-synthetic</metadata>"),
            ("docProps/thumbnail.jpeg", "native-metadata-synthetic"),
            ("customXml/item1.xml", "<data>native-metadata-synthetic</data>"));

        var adapter = new DocumentAdapter();

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".docx",
            [],
            CancellationToken.None).Value);

        using var stream = new MemoryStream(result);
        using var zip = new ZipArchive(
            stream,
            ZipArchiveMode.Read);

        Assert.DoesNotContain(
            zip.Entries,
            entry => entry.FullName.StartsWith("docProps/", StringComparison.Ordinal) ||
                     entry.FullName.StartsWith("customXml/", StringComparison.Ordinal));

        Assert.DoesNotContain(
            "native-metadata-synthetic",
            GetEntry(
                result,
                "word/document.xml"));
    }

    /// <summary>
    /// Повторяющиеся имена частей и превышение размера распакованного XML отклоняются.
    /// </summary>
    [Fact]
    public void Read_OfficeArchiveLimits_ReturnsSafeError()
    {
        const string main = """
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body><w:p><w:r><w:t>content</w:t></w:r></w:p></w:body>
            </w:document>
            """;

        var adapter = new DocumentAdapter();

        OperationError duplicate = Assert.IsType<OperationError>(adapter.Read(
            WordFile(
                main,
                ("word/document.xml", main)),
            ".docx",
            CancellationToken.None).Value);

        Assert.Equal("anonymization.invalid_document", duplicate.Code);

        string oversized = main.Replace(
            "content",
            new string('x', 33 * 1024 * 1024),
            StringComparison.Ordinal);

        OperationError limit = Assert.IsType<OperationError>(adapter.Read(
            WordFile(oversized),
            ".docx",
            CancellationToken.None).Value);

        Assert.Equal("anonymization.invalid_document", limit.Code);
    }

    /// <summary>
    /// Запись значения формулы в XLSX создаёт строковую ячейку, не вычисляемую формулу.
    /// </summary>
    [Fact]
    public void Rewrite_Xlsx_FormulaLikeValueIsAnInlineString()
    {
        var adapter = new DocumentAdapter();
        byte[] source = ExcelFile(
            "<c r=\"A1\"><v>42</v></c>",
            "<si><t>unused</t></si>");

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".xlsx",
            [new DocumentReplacement(
                0,
                0,
                2,
                "=1+2")],
            CancellationToken.None).Value);

        var sheet = XDocument.Parse(
            GetEntry(
                result,
                "xl/worksheets/sheet1.xml"));

        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

        Assert.Empty(sheet.Descendants(spreadsheet + "f"));

        XElement cell = Assert.Single(sheet.Descendants(spreadsheet + "c"));

        Assert.Equal(
            "inlineStr",
            cell.Attribute("t")?.Value);

        Assert.Equal(
            "=1+2",
            cell.Descendants(spreadsheet + "t").Single().Value);
    }

    /// <summary>
    /// CSV нейтрализует и формулы, оставшиеся в неизменённых полях.
    /// </summary>
    [Fact]
    public void Rewrite_Csv_NeutralizesExistingFormula()
    {
        var adapter = new DocumentAdapter();

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            Encoding.UTF8.GetBytes("header,other\r\n=1+2,\"\t@x\""),
            ".csv",
            [],
            CancellationToken.None).Value);

        Assert.Equal(
            "header,other\r\n'=1+2,\"'\t@x\"",
            Encoding.UTF8.GetString(result));
    }

    /// <summary>
    /// UTF-16 с BOM сохраняется, а некорректная последовательность UTF-8 отклоняется.
    /// </summary>
    [Fact]
    public void Rewrite_UnicodeEncoding_IsPreserved()
    {
        var encoding = new UnicodeEncoding(
            false,
            true,
            true);

        var adapter = new DocumentAdapter();
        byte[] source = [.. encoding.GetPreamble(), .. encoding.GetBytes("text")];

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".txt",
            [new DocumentReplacement(
                0,
                0,
                4,
                "new")],
            CancellationToken.None).Value);

        Assert.Equal<byte>(
            [.. encoding.GetPreamble(), .. encoding.GetBytes("new")],
            result);

        OperationError error = Assert.IsType<OperationError>(adapter.Read(
            [0xC0, 0xAF],
            ".txt",
            CancellationToken.None).Value);

        Assert.Equal("anonymization.invalid_document", error.Code);
    }


    /// <summary>
    /// Пользовательские имена стилей и закладок удаляются без потери ссылок на оформление.
    /// </summary>
    [Fact]
    public void Rewrite_Docx_SanitizesStyleMetadata()
    {
        const string main = """
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body><w:p><w:pPr><w:pStyle w:val="syntheticSecret"/></w:pPr>
                <w:bookmarkStart w:id="1" w:name="syntheticSecret"/>
                <w:r><w:t>content</w:t></w:r>
                <w:bookmarkEnd w:id="1"/></w:p></w:body>
            </w:document>
            """;

        const string styles = """
            <w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:style w:type="paragraph" w:styleId="syntheticSecret">
                <w:name w:val="syntheticSecret"/><w:aliases w:val="syntheticSecret"/>
                <w:rPr><w:b/></w:rPr>
              </w:style>
            </w:styles>
            """;

        var adapter = new DocumentAdapter();

        byte[] source = WordFile(
            main,
            ("word/styles.xml", styles));

        byte[] result = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".docx",
            [],
            CancellationToken.None).Value);

        string rewrittenMain = GetEntry(
            result,
            "word/document.xml");

        string rewrittenStyles = GetEntry(
            result,
            "word/styles.xml");

        Assert.DoesNotContain("syntheticSecret", rewrittenMain);
        Assert.DoesNotContain("syntheticSecret", rewrittenStyles);

        XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

        var document = XDocument.Parse(rewrittenMain);
        var styleDocument = XDocument.Parse(rewrittenStyles);

        Assert.Single(styleDocument.Descendants(word + "b"));
        Assert.Equal(
            styleDocument.Descendants(word + "style").Single().Attribute(word + "styleId")?.Value,
            document.Descendants(word + "pStyle").Single().Attribute(word + "val")?.Value);
    }

    /// <summary>
    /// Подписи нумерации и форматы чисел с пользовательским текстом не экспортируются молча.
    /// </summary>
    [Fact]
    public void Read_OfficeFormattingWithLiteralText_FailsClosed()
    {
        const string main = """
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body><w:p><w:r><w:t>content</w:t></w:r></w:p></w:body>
            </w:document>
            """;

        var adapter = new DocumentAdapter();

        OperationError word = Assert.IsType<OperationError>(adapter.Read(
            WordFile(
                main,
                ("word/numbering.xml", """
                    <w:numbering xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                      <w:abstractNum w:abstractNumId="0"><w:lvl w:ilvl="0"><w:lvlText w:val="sample@example.test %1"/></w:lvl></w:abstractNum>
                    </w:numbering>
                    """)),
            ".docx",
            CancellationToken.None).Value);

        Assert.Equal("anonymization.invalid_document", word.Code);

        OperationError excel = Assert.IsType<OperationError>(adapter.Read(
            ExcelFile(
                "<c r=\"A1\" s=\"1\"><v>1</v></c>",
                "<si><t>unused</t></si>",
                ("xl/styles.xml", """
                    <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                      <numFmts count="1"><numFmt numFmtId="164" formatCode="&quot;sample@example.test&quot;0"/></numFmts>
                    </styleSheet>
                    """)),
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal("anonymization.invalid_document", excel.Code);
    }


    /// <summary>
    /// XLSX-таблица сохраняет диапазон и оформление, а заголовки синхронизируются с заменёнными ячейками.
    /// </summary>
    [Fact]
    public void Rewrite_XlsxTable_UpdatesHeadersAndClearsFilterValues()
    {
        const string sheet = """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                       xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheetData>
                <row r="1">
                  <c r="A1" t="inlineStr"><is><t>header-secret</t></is></c>
                  <c r="B1" t="inlineStr"><is><t>Other</t></is></c>
                </row>
                <row r="2"><c r="A2" t="inlineStr"><is><t>filter-secret</t></is></c></row>
              </sheetData>
              <autoFilter ref="A1:B2"><filterColumn colId="0"><filters><filter val="filter-secret"/></filters></filterColumn></autoFilter>
              <headerFooter/>
              <tableParts count="1"><tablePart r:id="rId1"/></tableParts>
            </worksheet>
            """;

        const string table = """
            <table xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" id="1"
                   name="TableSecret" displayName="TableSecret" ref="A1:B2" totalsRowShown="0">
              <autoFilter ref="A1:B2">
                <filterColumn colId="0"><filters><filter val="filter-secret"/></filters></filterColumn>
              </autoFilter>
              <tableColumns count="2">
                <tableColumn id="1" name="header-secret"/>
                <tableColumn id="2" name="Other"/>
              </tableColumns>
              <tableStyleInfo name="TableStyleMedium2" showRowStripes="1"/>
            </table>
            """;

        var adapter = new DocumentAdapter();
        byte[] source = TableFile(
            sheet,
            table);

        IReadOnlyList<DocumentTextSegment> segments = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            source,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal(
            ["header-secret", "Other", "filter-secret"],
            segments.Select(segment => segment.Text));

        byte[] rewritten = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".xlsx",
            [
                new DocumentReplacement(
                    0,
                    0,
                    13,
                    "SafeHeader"),
                new DocumentReplacement(
                    2,
                    0,
                    13,
                    "SafeCell")
            ],
            CancellationToken.None).Value);

        IReadOnlyList<DocumentTextSegment> roundTrip = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            rewritten,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal(
            ["SafeHeader", "Other", "SafeCell"],
            roundTrip.Select(segment => segment.Text));

        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        string tableXml = GetEntry(
            rewritten,
            "xl/tables/table1.xml");

        string sheetXml = GetEntry(
            rewritten,
            "xl/worksheets/sheet1.xml");

        Assert.DoesNotContain("header-secret", tableXml);
        Assert.DoesNotContain("filter-secret", tableXml);
        Assert.DoesNotContain("TableSecret", tableXml);
        Assert.DoesNotContain("filter-secret", sheetXml);

        var tableDocument = XDocument.Parse(tableXml);
        var sheetDocument = XDocument.Parse(sheetXml);

        Assert.Equal(
            "A1:B2",
            tableDocument.Root?.Attribute("ref")?.Value);

        Assert.Equal(
            ["SafeHeader", "Other"],
            tableDocument.Descendants(spreadsheet + "tableColumn").Select(column => column.Attribute("name")?.Value));

        Assert.Equal(
            "TableStyleMedium2",
            tableDocument.Descendants(spreadsheet + "tableStyleInfo").Single().Attribute("name")?.Value);

        Assert.Empty(tableDocument.Descendants(spreadsheet + "filterColumn"));
        Assert.Empty(sheetDocument.Descendants(spreadsheet + "filterColumn"));
        Assert.Single(sheetDocument.Descendants(spreadsheet + "tablePart"));
    }

    /// <summary>
    /// Вычисляемые формулы, внешнее содержимое и рассогласованные заголовки таблицы отклоняются.
    /// </summary>
    [Theory]
    [InlineData("<calculatedColumnFormula>1+2</calculatedColumnFormula>", "Header")]
    [InlineData("<xmlColumnPr mapId=\"1\" xpath=\"/secret\" xmlDataType=\"string\"/>", "Header")]
    [InlineData("", "WrongHeader")]
    public void Read_XlsxTable_RejectsUnsupportedTable(
        string columnContent,
        string columnName)
    {
        const string sheet = """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                       xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>Header</t></is></c></row></sheetData>
              <tableParts count="1"><tablePart r:id="rId1"/></tableParts>
            </worksheet>
            """;

        string table = $"""
            <table xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" id="1" name="Table" displayName="Table" ref="A1:A1">
              <tableColumns count="1"><tableColumn id="1" name="{columnName}">{columnContent}</tableColumn></tableColumns>
            </table>
            """;

        var adapter = new DocumentAdapter();

        OperationError failure = Assert.IsType<OperationError>(adapter.Read(
            TableFile(
                sheet,
                table),
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal("anonymization.invalid_document", failure.Code);
    }

    /// <summary>
    /// Большой лист проходит предел, преждевременно ограничивавший число ячеек.
    /// </summary>
    [Fact]
    public void Read_XlsxTable_LargeDataSet()
    {
        const int rows = 4_371;
        const int columns = 30;

        var sheet = new StringBuilder("""
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                       xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
            <sheetData>
            """);

        for (int row = 1; row <= rows; row++)
        {
            sheet.Append(CultureInfo.InvariantCulture, $"<row r=\"{row}\">");

            for (int column = 0; column < columns; column++)
            {
                string address = ColumnName(column) + row.ToString(CultureInfo.InvariantCulture);

                if (row == 1)
                {
                    sheet.Append(CultureInfo.InvariantCulture, $"<c r=\"{address}\" t=\"inlineStr\"><is><t>Header{column}</t></is></c>");
                }
                else
                {
                    sheet.Append(CultureInfo.InvariantCulture, $"<c r=\"{address}\" t=\"s\"><v>0</v></c>");
                }
            }

            sheet.Append("</row>");
        }

        sheet.Append("</sheetData><tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts></worksheet>");

        var table = new StringBuilder($"""
            <table xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" id="1"
                   name="LargeTable" displayName="LargeTable" ref="A1:AD{rows}" totalsRowShown="0">
              <autoFilter ref="A1:AD{rows}"/>
              <tableColumns count="{columns}">
            """);

        for (int index = 0; index < columns; index++)
        {
            table.Append(CultureInfo.InvariantCulture, $"<tableColumn id=\"{index + 1}\" name=\"Header{index}\"/>");
        }

        table.Append("</tableColumns><tableStyleInfo name=\"TableStyleMedium9\"/></table>");

        var adapter = new DocumentAdapter();
        byte[] source = TableFile(
            sheet.ToString(),
            table.ToString());

        IReadOnlyList<DocumentTextSegment> segments = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            source,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal(
            rows * columns,
            segments.Count);

        Assert.True(segments.Sum(segment => (long)segment.Text.Length) > 2_800_000);

        byte[] rewritten = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".xlsx",
            [
                new DocumentReplacement(
                    columns,
                    0,
                    6,
                    "new")
            ],
            CancellationToken.None).Value);

        Assert.Contains(
            "new",
            GetEntry(
                rewritten,
                "xl/worksheets/sheet1.xml"));
    }

    /// <summary>
    /// XLSX декодирует стандартный escape CR, сохраняет локальные координаты и обратимо записывает CR.
    /// </summary>
    [Fact]
    public void Rewrite_Xlsx_EncodedCarriageReturnRoundTrips()
    {
        var adapter = new DocumentAdapter();
        byte[] source = ExcelFile(
            "<c r=\"A1\" t=\"s\"><v>0</v></c>",
            "<si><t>first_x000D_second</t></si>");

        IReadOnlyList<DocumentTextSegment> segments = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            source,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal("first\rsecond", Assert.Single(segments).Text);

        byte[] rewritten = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".xlsx",
            [new DocumentReplacement(
                0,
                6,
                6,
                "changed")],
            CancellationToken.None).Value);

        Assert.Contains(
            "first_x000D_changed",
            GetEntry(
                rewritten,
                "xl/worksheets/sheet1.xml"));

        IReadOnlyList<DocumentTextSegment> roundTrip = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            rewritten,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal("first\rchanged", Assert.Single(roundTrip).Text);

        Assert.IsType<OperationError>(adapter.Read(
            ExcelFile(
                "<c r=\"A1\" t=\"s\"><v>0</v></c>",
                "<si><t>literal_x005F_x000D_value</t></si>"),
            ".xlsx",
            CancellationToken.None).Value);
    }

    /// <summary>
    /// Заголовок таблицы с переводом строки и маркером восстанавливается без рассогласования столбцов.
    /// </summary>
    [Fact]
    public void Rewrite_XlsxTable_EncodedHeaderRoundTrips()
    {
        const string sheet = """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                       xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheetData>
                <row r="1"><c r="A1" t="inlineStr"><is><t>first_x000D_header</t></is></c></row>
              </sheetData>
              <tableParts count="1"><tablePart r:id="rId1"/></tableParts>
            </worksheet>
            """;

        const string table = """
            <table xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" id="1"
                   name="Table" displayName="Table" ref="A1:A1">
              <tableColumns count="1"><tableColumn id="1" name="first_x000D_header"/></tableColumns>
            </table>
            """;

        const string marker = "⟦ANON-PRJ-EMAIL-1-0-ABCD1234⟧";

        var adapter = new DocumentAdapter();

        byte[] source = TableFile(
            sheet,
            table);

        byte[] exported = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".xlsx",
            [new DocumentReplacement(
                0,
                6,
                6,
                marker)],
            CancellationToken.None).Value);

        Assert.Contains(
            "first_x000D_" + marker,
            GetEntry(
                exported,
                "xl/tables/table1.xml"));

        IReadOnlyList<DocumentTextSegment> exportedText = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            exported,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal("first\r" + marker, Assert.Single(exportedText).Text);

        byte[] restored = Assert.IsType<byte[]>(adapter.Rewrite(
            exported,
            ".xlsx",
            [new DocumentReplacement(
                0,
                6,
                marker.Length,
                "header")],
            CancellationToken.None).Value);

        IReadOnlyList<DocumentTextSegment> restoredText = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            restored,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal("first\rheader", Assert.Single(restoredText).Text);
        Assert.Contains(
            "first_x000D_header",
            GetEntry(
                restored,
                "xl/tables/table1.xml"));
    }


    /// <summary>
    /// Пустой заголовок получает уникальное нейтральное имя до извлечения фрагментов.
    /// </summary>
    [Fact]
    public void Rewrite_XlsxTable_EmptyHeaderKeepsStableSegmentIndexes()
    {
        const string sheet = """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                       xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheetData>
                <row r="1">
                  <c r="A1" t="inlineStr"><is><t/></is></c>
                  <c r="B1" t="inlineStr"><is><t>AnonColumn1</t></is></c>
                </row>
                <row r="2"><c r="A2" t="inlineStr"><is><t>data</t></is></c></row>
              </sheetData>
              <tableParts count="1"><tablePart r:id="rId1"/></tableParts>
            </worksheet>
            """;

        const string table = """
            <table xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" id="1"
                   name="Table" displayName="Table" ref="A1:B2">
              <tableColumns count="2">
                <tableColumn id="1" name=""/>
                <tableColumn id="2" name="AnonColumn1"/>
              </tableColumns>
            </table>
            """;

        var adapter = new DocumentAdapter();
        byte[] source = TableFile(
            sheet,
            table);

        IReadOnlyList<DocumentTextSegment> first = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            source,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal(
            ["AnonColumn1_2", "AnonColumn1", "data"],
            first.Select(segment => segment.Text));

        byte[] rewritten = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".xlsx",
            [new DocumentReplacement(
                2,
                0,
                4,
                "new")],
            CancellationToken.None).Value);

        IReadOnlyList<DocumentTextSegment> second = Assert.IsAssignableFrom<IReadOnlyList<DocumentTextSegment>>(adapter.Read(
            rewritten,
            ".xlsx",
            CancellationToken.None).Value);

        Assert.Equal(
            ["AnonColumn1_2", "AnonColumn1", "new"],
            second.Select(segment => segment.Text));

        Assert.Contains(
            "name=\"AnonColumn1_2\"",
            GetEntry(
                rewritten,
                "xl/tables/table1.xml"));
    }


    /// <summary>
    /// Лист не может скрыть таблицу вне tableParts или использовать связь с неверным типом.
    /// </summary>
    [Theory]
    [InlineData(true, "table")]
    [InlineData(false, "styles")]
    public void Read_XlsxTable_RejectsOrphanOrWrongRelationship(
        bool orphan,
        string relationshipType)
    {
        string links = orphan ? string.Empty : "<tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts>";

        string sheet = $"""
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                       xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheetData>
                <row r="1"><c r="A1" t="inlineStr"><is><t>Header</t></is></c></row>
              </sheetData>
              {links}
            </worksheet>
            """;

        const string table = """
            <table xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" id="1"
                   name="Table" displayName="Table" ref="A1:A1">
              <tableColumns count="1"><tableColumn id="1" name="Header"/></tableColumns>
            </table>
            """;

        var adapter = new DocumentAdapter();

        Assert.IsType<OperationError>(adapter.Read(
            TableFile(
                sheet,
                table,
                relationshipType),
            ".xlsx",
            CancellationToken.None).Value);
    }

    /// <summary>
    /// Неиспользуемые пользовательские имена стилей таблиц удаляются из метаданных XLSX.
    /// </summary>
    [Fact]
    public void Rewrite_XlsxTable_RemovesUnusedCustomStyleNames()
    {
        const string sheet = """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                       xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheetData>
                <row r="1"><c r="A1" t="inlineStr"><is><t>Header</t></is></c></row>
              </sheetData>
              <tableParts count="1"><tablePart r:id="rId1"/></tableParts>
            </worksheet>
            """;

        const string table = """
            <table xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" id="1"
                   name="Table" displayName="Table" ref="A1:A1">
              <tableColumns count="1"><tableColumn id="1" name="Header"/></tableColumns>
              <tableStyleInfo name="TableStyleMedium2"/>
            </table>
            """;

        const string styles = """
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <tableStyles count="1" defaultTableStyle="TableStyleMedium2" defaultPivotStyle="private-style">
                <tableStyle name="private-style" count="0"/>
              </tableStyles>
            </styleSheet>
            """;

        var adapter = new DocumentAdapter();

        byte[] source = TableFile(
            sheet,
            table,
            styles: styles);

        byte[] output = Assert.IsType<byte[]>(adapter.Rewrite(
            source,
            ".xlsx",
            [],
            CancellationToken.None).Value);

        string resultStyles = GetEntry(
            output,
            "xl/styles.xml");

        Assert.Contains("TableStyleMedium2", resultStyles);
        Assert.DoesNotContain("private-style", resultStyles);
    }


    private static string ColumnName(int column)
    {
        if (column < 26)
        {
            return ((char)('A' + column)).ToString();
        }

        return "A" + (char)('A' + column - 26);
    }

    private static byte[] TableFile(
        string sheet,
        string table,
        string relationshipType = "table",
        string? styles = null)
    {
        return Zip([
            ("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>
                  <Override PartName="/xl/tables/table1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml"/>
                </Types>
                """),
            ("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """),
            ("xl/workbook.xml", """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                   <sheets><sheet name="Sheet" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """),
            ("xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/>
                </Relationships>
                """),
            ("xl/worksheets/sheet1.xml", sheet),
            ("xl/worksheets/_rels/sheet1.xml.rels", $"""
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/{relationshipType}" Target="../tables/table1.xml"/>
                </Relationships>
                """),
            ("xl/tables/table1.xml", table),
            ("xl/sharedStrings.xml", """
               <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><t>synthetic-shared-cell-value</t></si></sst>
               """),
            .. (styles is null ? Array.Empty<(string Name, string Content)>() : new[] { ("xl/styles.xml", styles) })
        ]);
    }


    private static byte[] WordFile(
        string xml,
        params (string Name, string Content)[] extra)
    {
        return Zip([
            ("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                </Types>
                """),
            ("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """),
            ("word/document.xml", xml),
            .. extra
        ]);
    }

    private static byte[] ExcelFile(
        string cells,
        string sharedStrings,
        params (string Name, string Content)[] extra)
    {
        return Zip([
            ("[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>
                </Types>
                """),
            ("_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """),
            ("xl/workbook.xml", """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                   <sheets><sheet name="Sheet" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """),
            ("xl/_rels/workbook.xml.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/>
                </Relationships>
                """),
            ("xl/worksheets/sheet1.xml", $"""
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <sheetData><row r="1">{cells}</row></sheetData>
                </worksheet>
                """),
            ("xl/sharedStrings.xml", $"""
                <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">{sharedStrings}</sst>
                """),
            .. extra
        ]);
    }

    private static byte[] Zip(IEnumerable<(string Name, string Content)> entries)
    {
        using var stream = new MemoryStream();

        using (var archive = new ZipArchive(
            stream,
            ZipArchiveMode.Create,
            leaveOpen: true))
        {
            foreach ((string name, string content) in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));

                writer.Write(content);
            }
        }

        return stream.ToArray();
    }

    private static string GetEntry(
        byte[] content,
        string name)
    {
        using var stream = new MemoryStream(content);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        using var reader = new StreamReader(archive.GetEntry(name)!.Open());

        return reader.ReadToEnd();
    }
}
