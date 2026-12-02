using ContractDateReplacer.Core.Helpers;
using ContractDateReplacer.Core.Models;
using Xunit;

namespace ContractDateReplacer.Core.Tests;

public class MarkedDateTests
{
    [Fact]
    public void MarkingMustCoverAllDigitsOfTheCandidate()
    {
        var segment = new DocumentTextSegment { LogicalText = "Ngày 01/11/2026 và 30/11/2026" };
        segment.RunMappings.Add(new TextRunMapping { LogicalStart = 5, LogicalLength = 5, Color = "FF0000" });
        segment.RunMappings.Add(new TextRunMapping { LogicalStart = 10, LogicalLength = 5, Color = "ff0000" });
        Assert.True(MarkedDateRules.IsRed(segment, new DateCandidate { StartIndex = 0, Length = 15 }));
        Assert.False(MarkedDateRules.IsRed(segment, new DateCandidate { StartIndex = 18, Length = 10 }));
        segment.RunMappings[1].Color = "000000";
        Assert.False(MarkedDateRules.IsRed(segment, new DateCandidate { StartIndex = 5, Length = 10 }));
    }

    [Fact]
    public void EndOfMonthUsesTargetCalendar()
    {
        Assert.Equal(new DateTime(2028, 2, 29), MarkedDateRules.Resolve("month_end", new DateTime(2028, 2, 1), 31));
        Assert.Null(MarkedDateRules.Resolve("same_day", new DateTime(2027, 2, 1), 31));
    }

    [Theory]
    [InlineData("-")]
    [InlineData(" – ")]
    [InlineData(" đến ")]
    public void MonthlyRangeMovesTogetherWhenOnlyOneEndpointIsMarked(string separator)
    {
        string text = "Thời gian đánh giá: Từ 01/10/2026" + separator + "31/10/2026";
        var segment = new DocumentTextSegment { LogicalText = text };
        var start = new DateCandidate { StartIndex = text.IndexOf("01/10/2026"), Length = 10, ParsedDate = new DateTime(2026, 10, 1) };
        var end = new DateCandidate { StartIndex = text.IndexOf("31/10/2026"), Length = 10, ParsedDate = new DateTime(2026, 10, 31) };
        Assert.False(MarkedDateRules.IsFullMonthRange(segment, start, end));
        segment.RunMappings.Add(new TextRunMapping { LogicalStart = end.StartIndex, LogicalLength = 10, Color = "FF0000" });
        Assert.True(MarkedDateRules.IsFullMonthRange(segment, start, end));
        Assert.Equal(new DateTime(2026, 11, 30), MarkedDateRules.ResolveEquivalent(end.ParsedDate.Value, new DateTime(2026, 11, 1)));
        end.ParsedDate = new DateTime(2026, 10, 30);
        Assert.False(MarkedDateRules.IsFullMonthRange(segment, start, end));
    }

    [Theory]
    [InlineData("FF0000", true)]
    [InlineData("C00000", true)]
    [InlineData("CC0000", true)]
    [InlineData("990000", true)]
    [InlineData("DC2626", true)]
    [InlineData("B91C1C", true)]
    [InlineData("C0504D", true)]
    [InlineData("#C00000", true)]
    [InlineData("000000", false)]
    [InlineData("auto", false)]
    [InlineData("FF8000", false)]
    [InlineData("ED7D31", false)]
    [InlineData("FFC000", false)]
    [InlineData("0070C0", false)]
    [InlineData("FF00FF", false)]
    [InlineData("808080", false)]
    public void IsRedColor_SupportsWordRedAndDarkRedShades_WhileRejectingOtherColors(string color, bool expected)
    {
        Assert.Equal(expected, MarkedDateRules.IsRedColor(color));
    }

    [Fact]
    public void DarkRedVietnameseDate_IsRecognizedAsRed()
    {
        const string text = "Hôm nay, ngày 31 tháng 10 năm 2026, tại dự án.";
        int start = text.IndexOf("ngày 31 tháng 10 năm 2026", StringComparison.Ordinal);
        int length = "ngày 31 tháng 10 năm 2026".Length;
        var segment = new DocumentTextSegment { LogicalText = text };
        segment.RunMappings.Add(new TextRunMapping { LogicalStart = start, LogicalLength = length, Color = "C00000" });

        Assert.True(MarkedDateRules.IsRed(segment, new DateCandidate { StartIndex = start, Length = length }));
    }
}


