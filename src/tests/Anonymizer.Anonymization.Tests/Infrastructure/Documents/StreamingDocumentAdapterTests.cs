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
/// Проверяет документную потоковую обработку с ограниченной памятью и устойчивыми координатами.
/// </summary>
public sealed class StreamingDocumentAdapterTests
{
    /// <summary>
    /// Большой CSV читается из непозиционируемого потока без накопления строк.
    /// </summary>
    [Fact]
    public async Task ReadAsync_LargeCsv_UsesBoundedReads()
    {
        const string row = "synthetic-text-with-many-characters,second-column-value\r\n";
        const int rows = 60_000;

        using var source = new RepeatedStream(
            row,
            rows);

        var adapter = new StreamingDocumentAdapter();
        int expected = 0;

        Result<DocumentReadSummary, OperationError> result = await adapter.ReadAsync(
            source,
            ".csv",
            (segment, _) =>
            {
                Assert.Equal(expected++, segment.Index);
                Assert.Equal(
                    segment.Index % 2 == 0 ? "synthetic-text-with-many-characters" : "second-column-value",
                    segment.Text);

                return ValueTask.CompletedTask;
            },
            CancellationToken.None);

        DocumentReadSummary summary = Assert.IsType<DocumentReadSummary>(result.Value);

        Assert.Equal(rows * 2, summary.SegmentCount);
        Assert.True(summary.TextLength > 3_000_000);
        Assert.True(source.MaximumReadRequest <= 65_536);
    }

    /// <summary>
    /// CSV сохраняет разделители, кавычки и нейтрализует опасную формулу после замены.
    /// </summary>
    [Fact]
    public async Task RewriteAsync_Csv_PreservesLayoutAndEscapesFormula()
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("header;field\r\n\"some;data\";\"escaped\"\"quote\"\r\n"));
        using var destination = new MemoryStream();
        var adapter = new StreamingDocumentAdapter();

        Result<DocumentWriteSummary, OperationError> result = await adapter.RewriteAsync(
            source,
            ".csv",
            destination,
            Replacements(new DocumentReplacement(
                2,
                0,
                9,
                "=1+2")),
            CancellationToken.None);

        DocumentWriteSummary summary = Assert.IsType<DocumentWriteSummary>(result.Value);

        Assert.Equal(4, summary.SegmentCount);
        Assert.Equal(1, summary.ReplacementsApplied);
        Assert.Equal(
            "header;field\r\n\"'=1+2\";\"escaped\"\"quote\"\r\n",
            Encoding.UTF8.GetString(destination.ToArray()));
    }

    /// <summary>
    /// Непоследовательные и пересекающиеся входные диапазоны не публикуются как успешный результат.
    /// </summary>
    [Fact]
    public async Task RewriteAsync_UnorderedReplacements_Fails()
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("one,two"));
        using var destination = new MemoryStream();
        var adapter = new StreamingDocumentAdapter();

        Result<DocumentWriteSummary, OperationError> result = await adapter.RewriteAsync(
            source,
            ".csv",
            destination,
            Replacements(
                new DocumentReplacement(
                    1,
                    0,
                    3,
                    "x"),
                new DocumentReplacement(
                    0,
                    0,
                    3,
                    "y")),
            CancellationToken.None);

        Assert.IsType<OperationError>(result.Value);
    }

    /// <summary>
    /// Текст читается по логическим строкам с независимыми координатами, без потери переводов.
    /// </summary>
    [Fact]
    public async Task RewriteAsync_Text_PreservesLineEndings()
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("one\r\ntwo\nthree"));
        using var destination = new MemoryStream();

        var adapter = new StreamingDocumentAdapter();

        Result<DocumentWriteSummary, OperationError> result = await adapter.RewriteAsync(
            source,
            ".txt",
            destination,
            Replacements(new DocumentReplacement(
                1,
                0,
                3,
                "same")),
            CancellationToken.None);

        Assert.IsType<DocumentWriteSummary>(result.Value);

        Assert.Equal(
            "one\r\nsame\nthree",
            Encoding.UTF8.GetString(destination.ToArray()));
    }

    /// <summary>
    /// Большая XLSX-таблица с общими строками читается и переписывается без materialize всего листа.
    /// </summary>
    [Fact]
    public async Task RewriteAsync_LargeXlsx_StreamsSharedStringsAndTable()
    {
        const int rows = 4_371;
        const int columns = 30;
        const string repeatedText = "synthetic-shared-text-for-large-cell";

        using MemoryStream source = BuildWorkbook(
            rows,
            columns,
            repeatedText);

        var adapter = new StreamingDocumentAdapter();

        int expected = 0;

        Result<DocumentReadSummary, OperationError> read = await adapter.ReadAsync(
            source,
            ".xlsx",
            (segment, _) =>
            {
                Assert.Equal(expected++, segment.Index);

                if (segment.Index >= columns)
                {
                    Assert.Equal(repeatedText, segment.Text);
                }

                return ValueTask.CompletedTask;
            },
            CancellationToken.None);

        DocumentReadSummary summary = Assert.IsType<DocumentReadSummary>(read.Value);

        Assert.Equal(rows * columns, summary.SegmentCount);
        Assert.True(summary.TextLength > 2_800_000);

        source.Position = 0;

        using var destination = new MemoryStream();

        Result<DocumentWriteSummary, OperationError> rewrite = await adapter.RewriteAsync(
            source,
            ".xlsx",
            destination,
            Replacements(
                new DocumentReplacement(
                    0,
                    0,
                    7,
                    "SafeHeader"),
                new DocumentReplacement(
                    columns,
                    0,
                    repeatedText.Length,
                    "changed")),
            CancellationToken.None);

        Assert.Equal(2, Assert.IsType<DocumentWriteSummary>(rewrite.Value).ReplacementsApplied);

        destination.Position = 0;

        int roundTrip = 0;

        Result<DocumentReadSummary, OperationError> readOutput = await adapter.ReadAsync(
            destination,
            ".xlsx",
            (segment, _) =>
            {
                Assert.Equal(roundTrip++, segment.Index);

                if (segment.Index == 0)
                {
                    Assert.Equal("SafeHeader", segment.Text);
                }
                else if (segment.Index == columns)
                {
                    Assert.Equal("changed", segment.Text);
                }
                else if (segment.Index > columns)
                {
                    Assert.Equal(repeatedText, segment.Text);
                }

                return ValueTask.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(rows * columns, Assert.IsType<DocumentReadSummary>(readOutput.Value).SegmentCount);

        destination.Position = 0;

        using var archive = new ZipArchive(
            destination,
            ZipArchiveMode.Read,
            leaveOpen: true);

        Assert.Null(archive.GetEntry("xl/sharedStrings.xml"));

        using var table = new StreamReader(archive.GetEntry("xl/tables/table1.xml")!.Open());

        Assert.Contains("SafeHeader", await table.ReadToEndAsync(CancellationToken.None));
    }

    /// <summary>
    /// Shared string spool stores only authenticated ciphertext and releases its streams.
    /// </summary>
    [Fact]
    public void SharedStringSpool_EncryptsAndDisposesTemporaryStreams()
    {
        const string text = "synthetic confidential string";
        using var data = new MemoryStream();
        using var index = new MemoryStream();
        var files = new Queue<Stream>([data, index]);

        using (var spool = new EncryptedSharedStringSpool(
            new StreamingDocumentLimits(),
            files.Dequeue))
        {
            var entry = new XElement(
                XName.Get("si", "http://schemas.openxmlformats.org/spreadsheetml/2006/main"),
                new XElement(
                    XName.Get("t", "http://schemas.openxmlformats.org/spreadsheetml/2006/main"),
                    text));

            spool.Add(
                entry,
                CancellationToken.None);

            Assert.DoesNotContain(text, Encoding.UTF8.GetString(data.ToArray()));
            Assert.Equal(text, spool.Get(0, CancellationToken.None).Value);
        }

        Assert.False(data.CanRead);
        Assert.False(index.CanRead);
    }

    /// <summary>
    /// Encoded spreadsheet carriage returns survive streaming read, replacement and reread.
    /// </summary>
    [Fact]
    public async Task RewriteAsync_Xlsx_PreservesEscapedCarriageReturns()
    {
        using MemoryStream source = BuildWorkbook(2, 30, "first_x000D_second");
        using var destination = new MemoryStream();
        var adapter = new StreamingDocumentAdapter();

        Result<DocumentReadSummary, OperationError> read = await adapter.ReadAsync(
            source,
            ".xlsx",
            (segment, _) =>
            {
                if (segment.Index >= 30)
                {
                    Assert.Equal("first\rsecond", segment.Text);
                }

                return ValueTask.CompletedTask;
            },
            CancellationToken.None);
        Assert.IsType<DocumentReadSummary>(read.Value);
        source.Position = 0;

        Result<DocumentWriteSummary, OperationError> rewrite = await adapter.RewriteAsync(
            source,
            ".xlsx",
            destination,
            Replacements(new DocumentReplacement(
                30,
                6,
                6,
                "changed")),
            CancellationToken.None);
        Assert.IsType<DocumentWriteSummary>(rewrite.Value);
        destination.Position = 0;

        Result<DocumentReadSummary, OperationError> readOutput = await adapter.ReadAsync(
            destination,
            ".xlsx",
            (segment, _) =>
            {
                if (segment.Index == 30)
                {
                    Assert.Equal("first\rchanged", segment.Text);
                }

                return ValueTask.CompletedTask;
            },
            CancellationToken.None);
        Assert.IsType<DocumentReadSummary>(readOutput.Value);
    }

    /// <summary>
    /// Потоковая запись сообщает о промежуточных обработанных фрагментах и точном итоге.
    /// </summary>
    [Fact]
    public async Task RewriteAsync_LargeCsv_ReportsMonotonicProgress()
    {
        using var source = new RepeatedStream(
            "synthetic-first-value,synthetic-second-value\r\n",
            600);
        using var destination = new MemoryStream();
        var adapter = new StreamingDocumentAdapter();
        var reports = new List<long>();
        using var cancellation = new CancellationTokenSource();

        Result<DocumentWriteSummary, OperationError> result = await adapter.RewriteAsync(
            source,
            ".csv",
            destination,
            Replacements(),
            (count, token) =>
            {
                Assert.Equal(cancellation.Token, token);
                reports.Add(count);

                return ValueTask.CompletedTask;
            },
            cancellation.Token);

        DocumentWriteSummary summary = Assert.IsType<DocumentWriteSummary>(result.Value);

        Assert.Equal(1_200, summary.SegmentCount);
        Assert.Equal([256L, 512L, 768L, 1_024L, 1_200L], reports);
    }

    private static async IAsyncEnumerable<DocumentReplacement> Replacements(params DocumentReplacement[] items)
    {
        foreach (DocumentReplacement item in items)
        {
            yield return item;

            await Task.Yield();
        }
    }

    private static MemoryStream BuildWorkbook(
        int rows,
        int columns,
        string text)
    {
        var stream = new MemoryStream();

        using (var zip = new ZipArchive(
            stream,
            ZipArchiveMode.Create,
            leaveOpen: true))
        {
            WritePart(
                zip,
                "[Content_Types].xml",
                """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>
                  <Override PartName="/xl/tables/table1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml"/>
                </Types>
                """);

            WritePart(
                zip,
                "_rels/.rels",
                """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);

            WritePart(
                zip,
                "xl/workbook.xml",
                """
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                    xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                   <sheets><sheet name="Sheet" sheetId="1" r:id="rId1"/></sheets>
                </workbook>
                """);

            WritePart(
                zip,
                "xl/_rels/workbook.xml.rels",
                """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/>
                </Relationships>
                """);

            WritePart(
                zip,
                "xl/worksheets/_rels/sheet1.xml.rels",
                """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/table" Target="../tables/table1.xml"/>
                </Relationships>
                """);

            WritePart(
                zip,
                "xl/sharedStrings.xml",
                $"""
                 <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><t>{text}</t></si></sst>
                 """);

            using (var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open()))
            {
                writer.Write("""
                    <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                               xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheetData>
                    """);

                for (int row = 1; row <= rows; row++)
                {
                    writer.Write(FormattableString.Invariant($"<row r=\"{row}\">"));

                    for (int column = 0; column < columns; column++)
                    {
                        string address = ColumnName(column) + row.ToString(CultureInfo.InvariantCulture);

                        if (row == 1)
                        {
                            writer.Write(FormattableString.Invariant($"<c r=\"{address}\" t=\"inlineStr\"><is><t>Header{column}</t></is></c>"));
                        }
                        else
                        {
                            writer.Write(FormattableString.Invariant($"<c r=\"{address}\" t=\"s\"><v>0</v></c>"));
                        }
                    }

                    writer.Write("</row>");
                }

                writer.Write("</sheetData><tableParts count=\"1\"><tablePart r:id=\"rId1\"/></tableParts></worksheet>");
            }

            using var table = new StreamWriter(zip.CreateEntry("xl/tables/table1.xml").Open());

            table.Write(FormattableString.Invariant($"""
                <table xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" id="1"
                       name="Table" displayName="Table" ref="A1:AD{rows}" totalsRowShown="0">
                  <autoFilter ref="A1:AD{rows}"/>
                  <tableColumns count="{columns}">
                """));

            for (int index = 0; index < columns; index++)
            {
                table.Write(FormattableString.Invariant($"<tableColumn id=\"{index + 1}\" name=\"Header{index}\"/>"));
            }

            table.Write("</tableColumns><tableStyleInfo name=\"TableStyleMedium9\"/></table>");
        }

        stream.Position = 0;

        return stream;
    }

    private static void WritePart(
        ZipArchive zip,
        string name,
        string xml)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());

        writer.Write(xml);
    }

    private static string ColumnName(int column)
    {
        if (column < 26)
        {
            return ((char)('A' + column)).ToString();
        }

        return "A" + (char)('A' + column - 26);
    }

    /// <summary>
    /// Синтетический непозиционируемый поток, генерирующий строки по требованию.
    /// </summary>
    private sealed class RepeatedStream : Stream
    {
        private readonly byte[] _row;
        private readonly long _length;
        private long _position;

        internal RepeatedStream(
            string row,
            int repetitions)
        {
            _row = Encoding.UTF8.GetBytes(row);
            _length = (long)_row.Length * repetitions;
        }

        internal int MaximumReadRequest { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(
            byte[] buffer,
            int offset,
            int count)
        {
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            MaximumReadRequest = Math.Max(MaximumReadRequest, buffer.Length);

            if (buffer.Length > 65_536)
            {
                throw new InvalidOperationException("Запрошен слишком большой буфер.");
            }

            int count = (int)Math.Min(buffer.Length, _length - _position);
            int copied = 0;

            while (copied < count)
            {
                int rowOffset = (int)(_position % _row.Length);
                int chunk = Math.Min(_row.Length - rowOffset, count - copied);

                _row.AsSpan(rowOffset, chunk).CopyTo(buffer[copied..]);

                copied += chunk;
                _position += chunk;
            }

            return count;
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return ValueTask.FromResult(Read(buffer.Span));
        }

        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
