using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ContractDateReplacer.Core.Interfaces;
using ContractDateReplacer.Core.Models;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace ContractDateReplacer.Word;

public sealed class WordAttendanceCalendarService : IAttendanceCalendarService
{
    private const string SundayFill = "92D050";
    private static readonly Regex Period = new(@"\bTHÁNG\s+(?<period>(?<month>0?[1-9]|1[0-2])\s*/\s*(?<year>\d{4}))\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CalendarHeading = new(@"BẢNG\s+(?:XÁC NHẬN VỊ TRÍ TRỰC|CHẤM CÔNG|GIỜ BẢO VỆ)", RegexOptions.IgnoreCase);
    private static readonly Regex WeekdayToken = new(@"^(?:T[2-7]|CN|THỨ\s*[2-7]|CHỦ\s*NHẬT|[2-7])$", RegexOptions.IgnoreCase);

    private sealed record Layout(AttendanceTable Model, TableCell[][] Rows, int DayRow, int FirstDay,
        int? WeekdayRow, Paragraph Heading, Group PeriodMatch);

    public AttendanceAnalysis Analyze(string path)
    {
        using var document = WordprocessingDocument.Open(path, false);
        var tables = FindLayouts(document).Select(layout => layout.Model).ToArray();
        return new AttendanceAnalysis(tables, tables.Length == 0
            ? new[] { "Không nhận diện được bảng lịch Word có tiêu đề tháng/năm và dãy cột ngày theo mẫu." }
            : Array.Empty<string>());
    }

    public static IReadOnlyList<AttendanceDay> BuildDays(int year, int month) =>
        Enumerable.Range(1, DateTime.DaysInMonth(year, month)).Select(day =>
        {
            var weekday = new DateTime(year, month, day).DayOfWeek;
            return new AttendanceDay(day, weekday == DayOfWeek.Sunday ? "CN" : $"T{(int)weekday + 1}", weekday == DayOfWeek.Sunday);
        }).ToArray();

    public AttendancePreview Preview(string path, string tableId, int year, int month)
    {
        using var stream = File.OpenRead(path);
        string checksum = Convert.ToHexString(SHA256.HashData(stream));
        stream.Position = 0;
        using var document = WordprocessingDocument.Open(stream, false);
        var table = FindLayouts(document).FirstOrDefault(layout => layout.Model.Id == tableId)?.Model;
        var days = BuildDays(year, month);
        var errors = table == null ? new[] { "Bảng lịch Word đã thay đổi hoặc không còn nhận diện được." } :
            table.DayColumnCount < days.Count ? new[] { "Mẫu thiếu cột ngày cho tháng này." } : Array.Empty<string>();
        return new AttendancePreview(table, year, month, $"Tháng {month:00}/{year}", days, errors, checksum);
    }

    public void Export(string source, string destination, string tableId, int year, int month, string? expectedSourceChecksum = null)
    {
        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Chọn đường dẫn khác để lưu bản sao.");
        string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!, $".calendar-{Guid.NewGuid():N}.docx");
        try
        {
            File.Copy(source, temp);
            var preview = Preview(temp, tableId, year, month);
            if (!preview.CanExport) throw new InvalidOperationException(string.Join(" ", preview.Errors));
            if (expectedSourceChecksum != null && !string.Equals(preview.SourceChecksum, expectedSourceChecksum, StringComparison.Ordinal))
                throw new InvalidOperationException("Tệp nguồn đã thay đổi. Hãy xem trước lại.");
            using (var document = WordprocessingDocument.Open(temp, true))
            {
                var layout = FindLayouts(document).Single(candidate => candidate.Model.Id == tableId);
                Apply(layout, preview.Days);
                ReplaceText(layout.Heading, layout.PeriodMatch.Index, layout.PeriodMatch.Length, $"{month:00}/{year}");
            }
            var verified = Preview(temp, tableId, year, month);
            if (!verified.CanExport || verified.Table!.SourceMonth != month || verified.Table.SourceYear != year)
                throw new InvalidOperationException("Không xác minh được kỳ mới trong bản sao Word.");
            File.Move(temp, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static IEnumerable<Layout> FindLayouts(WordprocessingDocument document)
    {
        var body = document.MainDocumentPart?.Document.Body;
        if (body == null) yield break;

        Paragraph? heading = null;
        Match? period = null;
        int tableIndex = 0;
        foreach (var element in body.ChildElements)
        {
            if (element is Paragraph paragraph && CalendarHeading.IsMatch(paragraph.InnerText))
            {
                heading = paragraph;
                period = Period.Match(paragraph.InnerText);
            }
            if (element is not Table table) continue;
            tableIndex++;
            if (heading == null || period is not { Success: true }) continue;
            int year = int.Parse(period.Groups["year"].Value);
            int month = int.Parse(period.Groups["month"].Value);
            if (year == 0) continue;
            int count = DateTime.DaysInMonth(year, month);
            var rows = table.Elements<TableRow>().Select(row => row.Elements<TableCell>().ToArray()).ToArray();
            for (int dayRow = 0; dayRow < Math.Min(rows.Length, 6); dayRow++)
            {
                var header = rows[dayRow];
                int first = Array.FindIndex(header, cell => IsNumber(cell, 1));
                if (first < 0 || first + count > header.Length ||
                    !Enumerable.Range(1, count).All(day => IsNumber(header[first + day - 1], day)))
                    continue;

                int capacity = count;
                while (capacity < 31 && first + capacity < header.Length &&
                    string.IsNullOrWhiteSpace(header[first + capacity].InnerText) &&
                    rows.Skip(dayRow + 1).Any(row => row.Length == header.Length &&
                        row.Skip(first + capacity + 1).Any(cell => !string.IsNullOrWhiteSpace(cell.InnerText))))
                    capacity++;

                int? weekday = new[] { dayRow - 1, dayRow + 1 }.Where(index => index >= 0 && index < rows.Length)
                    .Where(index => rows[index].Length == header.Length && IsWeekdayRow(rows[index], first, year, month, count))
                    .Select(index => (int?)index).FirstOrDefault();
                var model = new AttendanceTable($"word:{tableIndex}", $"Bảng Word {tableIndex}", "", dayRow + 1,
                    first + 1, dayRow + 2, rows.Length, first + 1 + capacity, "", year, month, false);
                yield return new Layout(model, rows, dayRow, first, weekday, heading, period.Groups["period"]);
                heading = null;
                period = null;
                break;
            }
        }
    }

    private static bool IsNumber(TableCell cell, int expected) => int.TryParse(cell.InnerText.Trim(), out int value) && value == expected;

    private static bool IsWeekdayRow(TableCell[] cells, int first, int year, int month, int count) =>
        BuildDays(year, month).Take(count).All(day =>
        {
            string text = cells[first + day.Day - 1].InnerText.Trim();
            return WeekdayToken.IsMatch(text) && (day.IsSunday
                ? text.Equals("CN", StringComparison.OrdinalIgnoreCase) || text.Equals("CHỦ NHẬT", StringComparison.OrdinalIgnoreCase)
                : text.EndsWith(day.Weekday[1..], StringComparison.Ordinal));
        });

    private static void Apply(Layout layout, IReadOnlyList<AttendanceDay> days)
    {
        var header = layout.Rows[layout.DayRow];
        var weekdayCells = layout.WeekdayRow is int index ? layout.Rows[index] : null;
        string weekdayStyle = weekdayCells?[layout.FirstDay].InnerText.Trim() ?? "";
        bool padded = header[layout.FirstDay].InnerText.Trim() == "01";

        for (int offset = 0; offset < layout.Model.DayColumnCount; offset++)
        {
            int column = layout.FirstDay + offset;
            var day = offset < days.Count ? days[offset] : null;
            SetCellLabel(header[column], day == null ? "" : day.Day.ToString(padded ? "00" : "0"));
            if (weekdayCells != null)
                SetCellLabel(weekdayCells[column], day == null ? "" : FormatWeekday(day, weekdayStyle));
            for (int row = layout.WeekdayRow.HasValue ? Math.Min(layout.DayRow, layout.WeekdayRow.Value) : layout.DayRow;
                row < layout.Rows.Length; row++)
            {
                if (layout.Rows[row].Length != header.Length || !SameGrid(header, layout.Rows[row])) continue;
                var cell = layout.Rows[row][column];
                var shading = cell.TableCellProperties?.GetFirstChild<Shading>();
                if (day?.IsSunday == true)
                {
                    var properties = cell.TableCellProperties ?? cell.PrependChild(new TableCellProperties());
                    if (shading == null) properties.AddChild(new Shading { Val = ShadingPatternValues.Clear, Fill = SundayFill });
                    else
                    {
                        shading.Fill = SundayFill;
                        shading.ThemeFill = null;
                        shading.ThemeFillTint = null;
                        shading.ThemeFillShade = null;
                    }
                }
                else if (string.Equals(shading?.Fill?.Value, SundayFill, StringComparison.OrdinalIgnoreCase))
                {
                    shading!.Fill = "auto";
                }
            }
        }
    }

    private static bool SameGrid(TableCell[] header, TableCell[] row) =>
        header.Select(Span).SequenceEqual(row.Select(Span));

    private static int Span(TableCell cell) => cell.TableCellProperties?.GetFirstChild<GridSpan>()?.Val?.Value ?? 1;

    private static string FormatWeekday(AttendanceDay day, string style)
    {
        if (style.StartsWith("THỨ", StringComparison.OrdinalIgnoreCase) || style.Equals("CHỦ NHẬT", StringComparison.OrdinalIgnoreCase))
            return day.IsSunday ? "Chủ nhật" : $"Thứ {day.Weekday[1..]}";
        if (style.Length == 1 && char.IsDigit(style[0])) return day.IsSunday ? "CN" : day.Weekday[1..];
        return day.Weekday;
    }

    private static void SetCellLabel(TableCell cell, string value)
    {
        var paragraph = cell.GetFirstChild<Paragraph>() ?? cell.AppendChild(new Paragraph());
        if (paragraph.InnerText.Length == 0)
        {
            var run = paragraph.GetFirstChild<Run>() ?? paragraph.AppendChild(new Run());
            run.AppendChild(new Text(value));
        }
        else
        {
            int start = paragraph.InnerText.Length - paragraph.InnerText.TrimStart().Length;
            ReplaceText(paragraph, start, paragraph.InnerText.Trim().Length, value);
        }
    }

    private static void ReplaceText(Paragraph paragraph, int start, int length, string replacement)
    {
        int offset = 0;
        bool inserted = false;
        foreach (var node in paragraph.Descendants<Text>())
        {
            string original = node.Text;
            int end = offset + original.Length;
            if (end > start && offset < start + length)
            {
                int localStart = Math.Max(0, start - offset);
                int localEnd = Math.Min(original.Length, start + length - offset);
                node.Text = original[..localStart] + (inserted ? "" : replacement) + original[localEnd..];
                node.Space = SpaceProcessingModeValues.Preserve;
                inserted = true;
            }
            offset = end;
        }
    }
}
