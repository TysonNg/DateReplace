using System.IO;
using Microsoft.Win32;
namespace ContractDateReplacer.App.Services;
public sealed class AttendanceFileDialogService : IAttendanceFileDialogService
{
    public string? OpenWorkbook()
    {
        var dialog = new OpenFileDialog { Title = "Chọn bảng chấm công", Filter = "Bảng chấm công (*.xlsx;*.docx)|*.xlsx;*.docx", CheckFileExists = true };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
    public string? SaveWorkbook(string suggestedPath)
    {
        string extension = Path.GetExtension(suggestedPath);
        string filter = extension.Equals(".docx", System.StringComparison.OrdinalIgnoreCase) ? "Word (*.docx)|*.docx" : "Excel (*.xlsx)|*.xlsx";
        var dialog = new SaveFileDialog
        {
            Title = "Xuất bảng chấm công mới", Filter = filter, DefaultExt = extension, AddExtension = true,
            InitialDirectory = Path.GetDirectoryName(suggestedPath), FileName = Path.GetFileName(suggestedPath), OverwritePrompt = true
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
