using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ContractDateReplacer.App.ViewModels;

/// <summary>
/// Nhóm các vị trí thay đổi (Diff) thuộc cùng một tệp trên màn hình Preview Changes.
/// </summary>
public partial class DiffFileGroupViewModel : ObservableObject
{
    public string FileName { get; }
    public string FilePath { get; }
    public string DirectoryPath { get; }
    public IReadOnlyList<DiffItemViewModel> Items { get; }

    public int TotalCount => Items.Count;
    public int ChangedCount { get; }

    public string SummaryBadgeText => ChangedCount == TotalCount
        ? $"{ChangedCount} thay đổi"
        : $"{ChangedCount} thay đổi • {TotalCount} vị trí";

    [ObservableProperty]
    private bool _isExpanded = true;

    public DiffFileGroupViewModel(
        string fileName,
        string filePath,
        string directoryPath,
        IReadOnlyList<DiffItemViewModel> items)
    {
        FileName = fileName;
        FilePath = filePath;
        DirectoryPath = directoryPath;
        Items = items ?? throw new ArgumentNullException(nameof(items));
        ChangedCount = items.Count(item => item.IsChanged);
    }

    [RelayCommand]
    private void ToggleExpanded() => IsExpanded = !IsExpanded;
}
