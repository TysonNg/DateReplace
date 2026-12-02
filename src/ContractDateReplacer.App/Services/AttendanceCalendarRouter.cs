using System.IO;
using ContractDateReplacer.Core.Interfaces;
using ContractDateReplacer.Core.Models;
using ContractDateReplacer.Infrastructure.Services;
using ContractDateReplacer.Word;

namespace ContractDateReplacer.App.Services;

public sealed class AttendanceCalendarRouter : IAttendanceCalendarService
{
    private readonly AttendanceCalendarService _excel = new();
    private readonly WordAttendanceCalendarService _word = new();

    private IAttendanceCalendarService Select(string path) =>
        Path.GetExtension(path).Equals(".docx", StringComparison.OrdinalIgnoreCase) ? _word : _excel;

    public AttendanceAnalysis Analyze(string path) => Select(path).Analyze(path);

    public AttendancePreview Preview(string path, string tableId, int year, int month) =>
        Select(path).Preview(path, tableId, year, month);

    public void Export(string source, string destination, string tableId, int year, int month, string? expectedSourceChecksum = null) =>
        Select(source).Export(source, destination, tableId, year, month, expectedSourceChecksum);
}
