using System.Globalization;
using ContractDateReplacer.Core.Models;

namespace ContractDateReplacer.Core.Helpers;

public static class MarkedDateRules
{
    public static bool IsRed(DocumentTextSegment segment, DateCandidate candidate)
    {
        int end = candidate.StartIndex + candidate.Length;
        if (candidate.StartIndex < 0 || candidate.Length <= 0 || end > segment.LogicalText.Length)
            return false;

        bool hasDigit = false;
        for (int index = candidate.StartIndex; index < end; index++)
        {
            if (!char.IsDigit(segment.LogicalText[index])) continue;
            hasDigit = true;
            if (!segment.RunMappings.Any(run => run.LogicalStart <= index &&
                index < run.LogicalStart + run.LogicalLength &&
                IsRedColor(run.Color)))
                return false;
        }
        return hasDigit;
    }

    public static bool IsRedColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return false;

        string hex = color.Trim().TrimStart('#');
        if (hex.Equals("red", StringComparison.OrdinalIgnoreCase) ||
            hex.Equals("darkRed", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (hex.Length == 8)
        {
            hex = hex[2..];
        }

        if (hex.Length != 6 ||
            !byte.TryParse(hex[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) ||
            !byte.TryParse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) ||
            !byte.TryParse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
        {
            return false;
        }

        // Accept standard red shades in Word (Red #FF0000, Dark Red #C00000, #990000, #CC0000, #DC2626, #C0504D, etc.)
        // while rejecting black, gray, orange, yellow, brown, and purple/magenta.
        return r >= 120 &&
               r - g >= 60 &&
               r - b >= 60 &&
               g <= r * 0.45 &&
               b <= r * 0.45 &&
               Math.Abs(g - b) <= 50;
    }

    public static bool IsFullMonthRange(DocumentTextSegment segment, DateCandidate first, DateCandidate last)
    {
        if (first.ParsedDate is not DateTime start || last.ParsedDate is not DateTime end ||
            start.Day != 1 || start.Year != end.Year || start.Month != end.Month ||
            end.Day != DateTime.DaysInMonth(end.Year, end.Month))
            return false;

        int startEnd = first.StartIndex + first.Length;
        string text = segment.LogicalText;
        if (first.StartIndex < 0 || startEnd > last.StartIndex || last.StartIndex + last.Length > text.Length)
            return false;

        return System.Text.RegularExpressions.Regex.IsMatch(text[..first.StartIndex], @"\btừ\s*$",
                   System.Text.RegularExpressions.RegexOptions.IgnoreCase) &&
               text[startEnd..last.StartIndex].Trim().ToLowerInvariant() is "-" or "–" or "—" or "đến" or "tới" &&
               (IsRed(segment, first) || IsRed(segment, last));
    }

    public static DateTime? ResolveEquivalent(DateTime source, DateTime period)
    {
        string rule = source.Day == DateTime.DaysInMonth(source.Year, source.Month) ? "month_end" : "same_day";
        return Resolve(rule, period, source.Day);
    }

    public static DateTime? Resolve(string rule, DateTime period, int? sourceDay)
    {
        int last = DateTime.DaysInMonth(period.Year, period.Month);
        int? day = rule switch
        {
            "month_start" or "month_year" => 1,
            "month_end" => last,
            "same_day" => sourceDay,
            _ => null
        };
        return day >= 1 && day <= last ? new DateTime(period.Year, period.Month, day.Value) : null;
    }
}
