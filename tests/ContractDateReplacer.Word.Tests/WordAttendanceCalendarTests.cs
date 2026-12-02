using ContractDateReplacer.Word;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Xunit;

namespace ContractDateReplacer.Word.Tests;

public class WordAttendanceCalendarTests
{
    [Theory]
    [InlineData(2027, 2, 28, 7)]
    [InlineData(2028, 2, 29, 6)]
    public void PreviewCalculatesDaysAndSundays(int year, int month, int days, int firstSunday)
    {
        var result = WordAttendanceCalendarService.BuildDays(year, month);
        Assert.Equal(days, result.Count);
        Assert.Equal(firstSunday, result.First(day => day.IsSunday).Day);
        Assert.Equal("CN", result[firstSunday - 1].Weekday);
    }

    [Fact]
    public void ExportReusesDayAndWeekdayCellsAndMovesSundayFill()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string source = Path.Combine(folder, "source.docx");
        string output = Path.Combine(folder, "output.docx");
        try
        {
            using (var document = WordprocessingDocument.Create(source, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
            {
                var main = document.AddMainDocumentPart();
                var start = WordAttendanceCalendarService.BuildDays(2026, 11);
                var dates = Row("Ca trực", start.Select(day => day.Day.ToString("00")).Append(""));
                var weekdays = Row("Thứ", start.Select(day => day.Weekday).Append(""));
                var shifts = Row("Ca ngày", Enumerable.Repeat("3", 30).Append(""));
                foreach (var row in new[] { dates, weekdays, shifts })
                    row.Elements<TableCell>().ElementAt(1).PrependChild(new TableCellProperties(new Shading { Fill = "92D050" }));
                main.Document = new Document(new Body(new Paragraph(new Run(new Text("BẢNG CHẤM CÔNG THÁNG 11/2026"))),
                    new Table(dates, weekdays, shifts)));
            }
            var service = new WordAttendanceCalendarService();
            var table = Assert.Single(service.Analyze(source).Tables);
            var preview = service.Preview(source, table.Id, 2026, 12);
            Assert.True(preview.CanExport, string.Join(" ", preview.Errors));
            service.Export(source, output, table.Id, 2026, 12, preview.SourceChecksum);
            using var result = WordprocessingDocument.Open(output, false);
            var body = result.MainDocumentPart!.Document.Body!;
            Assert.Contains("12/2026", body.InnerText);
            var rows = body.Elements<Table>().Single().Elements<TableRow>().Select(row => row.Elements<TableCell>().ToArray()).ToArray();
            Assert.All(rows, row => Assert.Equal(33, row.Length));
            Assert.Equal("31", rows[0][31].InnerText);
            Assert.Equal("T5", rows[1][31].InnerText);
            Assert.Equal("3", rows[2][6].InnerText);
            foreach (var row in rows)
            {
                Assert.Equal("auto", row[1].TableCellProperties!.GetFirstChild<Shading>()!.Fill!.Value);
                Assert.Equal(new[] { 6, 13, 20, 27 }, Enumerable.Range(1, 31)
                    .Where(day => row[day].TableCellProperties?.GetFirstChild<Shading>()?.Fill?.Value == "92D050").ToArray());
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static TableRow Row(string label, IEnumerable<string> days) =>
        new TableRow(days.Prepend(label).Append("Tổng").Select(value => new TableCell(new Paragraph(new Run(new Text(value))))));
}

