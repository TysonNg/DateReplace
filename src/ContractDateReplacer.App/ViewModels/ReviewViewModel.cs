using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ContractDateReplacer.App.Services;
using ContractDateReplacer.Core.Enums;
using ContractDateReplacer.Core.Helpers;
using ContractDateReplacer.Core.Interfaces;
using ContractDateReplacer.Core.Models;

namespace ContractDateReplacer.App.ViewModels;

/// <summary>
/// ViewModel quản lý màn hình Review & Selection (Phase 6).
/// Cho phép người dùng duyệt tất cả các ngày phát hiện, chọn ngày cần thay,
/// chỉ định ngày mới hàng loạt hoặc riêng từng dòng, và lọc theo nhóm ngữ cảnh.
/// </summary>
public partial class ReviewViewModel : ObservableObject
{
    public int[] OllamaMonths { get; } = Enumerable.Range(1, 12).ToArray();
    public int[] OllamaYears { get; } = Enumerable.Range(1900, 201).ToArray();

    public ObservableCollection<LogEntryItem> AiAnalysisLogs { get; } = new();

    [ObservableProperty] private int _ollamaMonth = DateTime.Today.Month;
    [ObservableProperty] private int _ollamaYear = DateTime.Today.Year;
    [ObservableProperty] private string _ollamaModel = "Tự động chọn";
    [ObservableProperty] private string _ollamaStatus = "";
    [ObservableProperty] private string _ollamaConnectionStatus = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AiProgressText))]
    [NotifyPropertyChangedFor(nameof(IsAiIndeterminate))]
    private int _aiTotalCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AiProgressText))]
    private int _aiProcessedCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AiProgressText))]
    private double _aiProgressPercentage;

    [ObservableProperty]
    private bool _isAiLogExpanded = true;

    public bool HasAiAnalysisLogs => AiAnalysisLogs.Count > 0;
    public bool ShowAiProgressPanel => IsAnalyzingMarkedDates || AiAnalysisLogs.Count > 0;
    public bool IsAiIndeterminate => IsAnalyzingMarkedDates && AiTotalCount == 0;
    public string AiProgressText => AiTotalCount > 0
        ? $"{AiProcessedCount}/{AiTotalCount} ({AiProgressPercentage:F0}%)"
        : string.Empty;

    [RelayCommand]
    private void ToggleAiLogExpanded() => IsAiLogExpanded = !IsAiLogExpanded;

    private bool CanClearAiLogs() => !IsAnalyzingMarkedDates;

    [RelayCommand(CanExecute = nameof(CanClearAiLogs))]
    private void ClearAiLogs() => ResetAiProgress();

    private void AddAiLog(string message, string level = "Info")
    {
        AiAnalysisLogs.Add(new LogEntryItem(message, level));
        OnPropertyChanged(nameof(HasAiAnalysisLogs));
        OnPropertyChanged(nameof(ShowAiProgressPanel));
    }

    private void ResetAiProgress()
    {
        AiAnalysisLogs.Clear();
        AiTotalCount = 0;
        AiProcessedCount = 0;
        AiProgressPercentage = 0;
        OnPropertyChanged(nameof(HasAiAnalysisLogs));
        OnPropertyChanged(nameof(ShowAiProgressPanel));
    }

    private void UpdateAiProgress(int processed, int total)
    {
        AiProcessedCount = processed;
        AiTotalCount = total;
        AiProgressPercentage = total > 0 ? Math.Round((double)processed / total * 100.0, 1) : 0;
    }

    [RelayCommand]
    private async Task CheckOllamaAsync()
    {
        OllamaConnectionStatus = "Đang kiểm tra Ollama cục bộ…";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            string? model = await _chooseOllamaModelAsync(timeout.Token);
            OllamaConnectionStatus = model == null
                ? "Đã kết nối Ollama. Chưa có model chat cục bộ. Trong PowerShell, chạy: ollama pull qwen2.5:3b"
                : $"Đã kết nối Ollama. Model sẵn sàng: {model}.";
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            OllamaConnectionStatus = "Ollama chưa phản hồi trong 10 giây. Hãy mở Ollama rồi kiểm tra lại.";
        }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == null)
        {
            OllamaConnectionStatus = "Không kết nối được Ollama tại 127.0.0.1:11434. Hãy mở Ollama rồi kiểm tra lại.";
        }
        catch (Exception ex)
        {
            OllamaConnectionStatus = $"Chưa xác minh được model Ollama: {ex.Message}";
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanContinueToPreview))]
    [NotifyPropertyChangedFor(nameof(ShowAiProgressPanel))]
    [NotifyPropertyChangedFor(nameof(IsAiIndeterminate))]
    [NotifyCanExecuteChangedFor(nameof(ClearAiLogsCommand))]
    private bool _isAnalyzingMarkedDates;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task AnalyzeMarkedDatesAsync(CancellationToken cancellationToken)
    {
        ResetAiProgress();
        IsAiLogExpanded = true;

        var wordDates = DateItems.Where(item => item.FileItem.DocumentType != "Excel").ToArray();
        var marked = wordDates.Where(item => item.CanReplace && item.Segment != null &&
            MarkedDateRules.IsRed(item.Segment, item.Candidate)).ToArray();
        if (marked.Length == 0)
        {
            OllamaStatus = "Chưa tìm thấy ngày Word có toàn bộ chữ số màu đỏ chuẩn.";
            AddAiLog("Không tìm thấy ngày Word có toàn bộ chữ số màu đỏ chuẩn để phân tích.", "Warning");
            return;
        }

        var period = new DateTime(OllamaYear, OllamaMonth, 1);
        var rangeItems = FindMarkedMonthRanges(wordDates);
        var markedItems = marked.Concat(rangeItems).Distinct().ToArray();
        IsAnalyzingMarkedDates = true;
        UpdateAiProgress(0, 0);
        int processed = 0;
        int review = 0;
        try
        {
            OllamaModel = "Tự động chọn";
            OllamaStatus = "Đang tìm model Ollama cục bộ…";
            AddAiLog($"Phát hiện {markedItems.Length} vị trí ngày cần phân tích cho kỳ {period:MM/yyyy}.", "Info");
            AddAiLog("Đang tìm model Ollama cục bộ hỗ trợ chat...", "Info");

            string? model = await _chooseOllamaModelAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (model == null)
            {
                OllamaStatus = "Ollama chưa có model cục bộ hỗ trợ chat. Hãy tải model một lần rồi bấm Phân tích chữ đỏ lại.";
                AddAiLog("Chưa có model Ollama cục bộ hỗ trợ chat. Hãy chạy 'ollama pull qwen2.5:3b' rồi thử lại.", "Error");
                return;
            }

            if (!DateItems.Contains(marked[0])) return;
            OllamaModel = model;
            UpdateAiProgress(0, markedItems.Length);
            AddAiLog($"Đã sẵn sàng với model: {model}. Bắt đầu phân tích từng vị trí...", "Success");

            foreach (var item in wordDates)
            {
                item.IsSelected = false;
                item.OllamaExplanation = "";
            }

            foreach (var item in markedItems)
            {
                int currentIndex = processed + 1;
                OllamaStatus = $"Đang phân tích {currentIndex}/{markedItems.Length} ngày chữ đỏ cho kỳ {period:MM/yyyy}…";
                AddAiLog($"[{currentIndex}/{markedItems.Length}] Đang phân tích \"{item.RawText}\" ({item.FileName} — {item.SourceLocation})...", "Info");

                if (rangeItems.Contains(item))
                {
                    item.TargetNewDate = MarkedDateRules.ResolveEquivalent(item.Candidate.ParsedDate!.Value, period);
                    item.IsSelected = item.TargetNewDate.HasValue;
                    item.OllamaExplanation = "Quy tắc kỳ tháng: cập nhật đồng thời ngày đầu và ngày cuối tháng.";
                    if (item.TargetNewDate.HasValue)
                    {
                        AddAiLog($"[{currentIndex}/{markedItems.Length}] \"{item.RawText}\" → Áp dụng quy tắc kỳ tháng: {item.TargetNewDate:dd/MM/yyyy}.", "Success");
                    }
                    else
                    {
                        AddAiLog($"[{currentIndex}/{markedItems.Length}] \"{item.RawText}\" → Không quy đổi được theo quy tắc kỳ tháng.", "Warning");
                    }
                    processed++;
                    UpdateAiProgress(processed, markedItems.Length);
                    continue;
                }

                string rule;
                string reason;
                bool timedOut = false;
                try
                {
                    (rule, reason) = await _classifyOllamaDateAsync(model,
                        $"Tên mẫu: {item.FileName}\nVị trí: {item.SourceLocation}\nKỳ đích: {period:MM/yyyy}\nĐoạn có ngày đánh dấu trong ngoặc vuông: {item.FormattedContextDisplay}",
                        cancellationToken);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    rule = "review";
                    reason = "Ollama mất quá nhiều thời gian cho ngày này.";
                    timedOut = true;
                }
                if (!DateItems.Contains(item)) return;

                bool monthOnly = item.Candidate.PatternType is DatePatternType.MonthYearDelimited or DatePatternType.VietnameseMonthYear;
                var target = monthOnly == (rule == "month_year")
                    ? rule is "month_start" or "month_end" or "same_day" && item.Candidate.ParsedDate is DateTime sourceDate
                        ? MarkedDateRules.ResolveEquivalent(sourceDate, period)
                        : MarkedDateRules.Resolve(rule, period, item.Candidate.Day)
                    : null;
                if (item.IsSensitivePersonalData) target = null;
                if (target.HasValue)
                {
                    item.TargetNewDate = target;
                    item.IsSelected = true;
                    AddAiLog($"[{currentIndex}/{markedItems.Length}] \"{item.RawText}\" → Đề xuất {target:dd/MM/yyyy} (quy tắc: {rule}). {reason}", "Success");
                }
                else if (rule == "keep")
                {
                    AddAiLog($"[{currentIndex}/{markedItems.Length}] \"{item.RawText}\" → Giữ nguyên (quy tắc: keep). {reason}", "Info");
                }
                else
                {
                    review++;
                    AddAiLog($"[{currentIndex}/{markedItems.Length}] \"{item.RawText}\" → Cần xem lại ({(timedOut ? "hết thời gian" : $"quy tắc: {rule}")}). {reason}", "Warning");
                }

                item.OllamaExplanation = target.HasValue ? $"Ollama đề xuất {target:dd/MM/yyyy}. {reason}" :
                    rule == "keep" ? $"Ollama đề xuất giữ nguyên. {reason}" : $"Cần xem lại. {reason}";
                processed++;
                UpdateAiProgress(processed, markedItems.Length);
            }
            OllamaStatus = $"Đã phân tích {processed} vị trí, {review} ngày cần xem lại. Kiểm tra lựa chọn trước khi xuất.";
            AddAiLog($"Hoàn tất phân tích {processed}/{markedItems.Length} vị trí ({review} ngày cần xem lại).", review > 0 ? "Warning" : "Success");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            OllamaStatus = $"Đã dừng sau {processed}/{markedItems.Length} ngày. Các ngày còn lại chưa được phân tích.";
            AddAiLog($"Đã dừng phân tích theo yêu cầu sau {processed}/{markedItems.Length} vị trí.", "Warning");
        }
        catch (Exception ex)
        {
            OllamaStatus = $"Ollama dừng sau {processed}/{markedItems.Length} ngày. Kiểm tra Ollama đang chạy trên máy. {ex.Message}";
            AddAiLog($"Lỗi khi phân tích sau {processed}/{markedItems.Length} vị trí: {ex.Message}", "Error");
        }
        finally
        {
            IsAnalyzingMarkedDates = false;
        }
    }

    private static HashSet<DateItemViewModel> FindMarkedMonthRanges(IEnumerable<DateItemViewModel> dates)
    {
        var result = new HashSet<DateItemViewModel>();
        foreach (var group in dates.Where(item => item.Segment != null).GroupBy(item => item.Segment!))
        {
            var items = group.OrderBy(item => item.Candidate.StartIndex).ToArray();
            for (int i = 1; i < items.Length; i++)
            {
                var first = items[i - 1];
                var last = items[i];
                if (!first.CanReplace || !last.CanReplace || first.IsSensitivePersonalData || last.IsSensitivePersonalData ||
                    !MarkedDateRules.IsFullMonthRange(group.Key, first.Candidate, last.Candidate))
                    continue;

                result.Add(first);
                result.Add(last);
            }
        }
        return result;
    }

    private const string AllFilesFilter = "Tất cả các file";
    private readonly IDateIntelligenceService? _dateIntelligenceService;
    private readonly Func<CancellationToken, Task<string?>> _chooseOllamaModelAsync;
    private readonly Func<string, string, CancellationToken, Task<(string Rule, string Reason)>> _classifyOllamaDateAsync;
    private readonly List<ContractFileItem> _previewFiles = new();
    private readonly Dictionary<string, string> _fileFilterPathByLabel = new(StringComparer.OrdinalIgnoreCase);

    [ObservableProperty]
    private string _selectedSheetFilter = "Tất cả sheet";
    public ObservableCollection<string> SheetFilterOptions { get; } = new() { "Tất cả sheet" };
    public bool IsSpreadsheetPreview => SelectedDateItem?.FileItem.DocumentType == "Excel";
    public DataView ExcelContextRows { get; private set; } = new DataTable().DefaultView;
    public string ContinueButtonText => $"Xem trước {DateItems.Count(d => d.HasEffectiveChange)} thay đổi";
    public string ReadinessMessage
    {
        get
        {
            var selected = DateItems.Where(d => d.IsSelected).ToList();
            if (selected.Count == 0) return "Chọn ít nhất một ngày có thể thay thế. Ô công thức luôn được giữ nguyên.";
            int missing = selected.Count(d => !d.TargetNewDate.HasValue);
            if (missing > 0) return $"{missing} ngày đã chọn chưa có giá trị mới.";
            int changes = selected.Count(d => d.HasEffectiveChange);
            return changes == 0 ? "Ngày mới trùng ngày hiện tại; chưa có thay đổi để xem trước." :
                $"{changes} thay đổi sẵn sàng · {DateItems.Count - selected.Count} ngày giữ nguyên";
        }
    }

    partial void OnSelectedSheetFilterChanged(string value)
    {
        FilteredDateItemsView.Refresh();
        EnsureVisiblePreviewSelection();
    }
    public ObservableCollection<DateItemViewModel> DateItems { get; } = new();
    public ICollectionView FilteredDateItemsView { get; }

    public ObservableCollection<string> FileFilterOptions { get; } = new();

    [ObservableProperty]
    private string? _selectedFileFilter = "Tất cả các file";

    [ObservableProperty]
    private string _activeCategoryFilter = "All";

    [ObservableProperty]
    private string _searchKeyword = string.Empty;

    [ObservableProperty]
    private DateTime _batchTargetDate = DateTime.Today;

    [ObservableProperty]
    private string _currentFileInfoText = string.Empty;

    [ObservableProperty]
    private DateItemViewModel? _selectedDateItem;

    [ObservableProperty]
    private string _previewFileName = "Chưa chọn file";

    [ObservableProperty]
    private string _previewLocation = "Chọn một ngày để xem đúng vị trí trong tài liệu";

    [ObservableProperty]
    private int _previewRevision;

    public ObservableCollection<PreviewTextSegment> PreviewSegments { get; } = new();
    public bool HasPreviewContent => PreviewSegments.Any(x => !string.IsNullOrWhiteSpace(x.Text));
    public bool HasDateItems => DateItems.Count > 0;
    public bool HasSensitiveWarnings => SensitiveWarningsCount > 0;

    // Events điều hướng
    public event Action? RequestNavigateBack;
    public event Action? RequestNavigateToPreview;

    public ReviewViewModel(IDateIntelligenceService? dateIntelligenceService = null)
        : this(dateIntelligenceService, OllamaDateAnalysis.ChooseModelAsync, OllamaDateAnalysis.ClassifyAsync)
    {
    }

    internal ReviewViewModel(
        IDateIntelligenceService? dateIntelligenceService,
        Func<CancellationToken, Task<string?>> chooseOllamaModelAsync,
        Func<string, string, CancellationToken, Task<(string Rule, string Reason)>> classifyOllamaDateAsync)
    {
        _dateIntelligenceService = dateIntelligenceService;
        _chooseOllamaModelAsync = chooseOllamaModelAsync ?? throw new ArgumentNullException(nameof(chooseOllamaModelAsync));
        _classifyOllamaDateAsync = classifyOllamaDateAsync ?? throw new ArgumentNullException(nameof(classifyOllamaDateAsync));
        FilteredDateItemsView = CollectionViewSource.GetDefaultView(DateItems);
        FilteredDateItemsView.Filter = FilterDateItem;

        FileFilterOptions.Add("Tất cả các file");
    }

    public void LoadCandidates(IEnumerable<(ContractFileItem File, DocumentTextSegment Segment, List<DateCandidate> Candidates)> detectedItems)
    {
        ResetAiProgress();
        OllamaStatus = string.Empty;
        var detected = detectedItems.ToList();
        SelectedSheetFilter = "Tất cả sheet";
        SheetFilterOptions.Clear();
        SheetFilterOptions.Add("Tất cả sheet");
        DateItems.Clear();
        _previewFiles.Clear();
        _fileFilterPathByLabel.Clear();
        PreviewSegments.Clear();
        SelectedDateItem = null;
        FileFilterOptions.Clear();
        FileFilterOptions.Add(AllFilesFilter);

        _previewFiles.AddRange(detected
            .Select(x => x.File)
            .DistinctBy(x => x.FilePath, StringComparer.OrdinalIgnoreCase));

        foreach (var fileGroup in _previewFiles.GroupBy(x => x.FileName, StringComparer.OrdinalIgnoreCase))
        {
            bool needsPath = fileGroup.Count() > 1;
            foreach (var file in fileGroup)
            {
                string label = needsPath ? $"{file.FileName} — {file.DirectoryPath}" : file.FileName;
                FileFilterOptions.Add(label);
                _fileFilterPathByLabel[label] = file.FilePath;
            }
        }

        SelectedFileFilter = AllFilesFilter;
        ActiveCategoryFilter = "All";
        SearchKeyword = string.Empty;

        foreach (var (file, segment, candidates) in detected)
        {
            foreach (var candidate in candidates)
            {
                var itemVm = new DateItemViewModel(candidate, file, segment, _dateIntelligenceService);
                itemVm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName is nameof(DateItemViewModel.IsSelected) or nameof(DateItemViewModel.TargetNewDate))
                    {
                        UpdateCounters();
                    }
                };
                DateItems.Add(itemVm);
            }
        }

        PopulateSheetOptions();
        UpdateCounters();
        FilteredDateItemsView.Refresh();
        EnsureVisiblePreviewSelection();
        RefreshPreview();
    }

    partial void OnSelectedFileFilterChanged(string? value)
    {
        PopulateSheetOptions();
        FilteredDateItemsView.Refresh();
        UpdateCurrentFileInfoText();
        EnsureVisiblePreviewSelection();
    }

    partial void OnActiveCategoryFilterChanged(string value)
    {
        FilteredDateItemsView.Refresh();
        EnsureVisiblePreviewSelection();
    }

    partial void OnSearchKeywordChanged(string value)
    {
        FilteredDateItemsView.Refresh();
        EnsureVisiblePreviewSelection();
    }

    private void PopulateSheetOptions()
    {
        string previous = SelectedSheetFilter;
        SheetFilterOptions.Clear();
        SheetFilterOptions.Add("Tất cả sheet");
        _fileFilterPathByLabel.TryGetValue(SelectedFileFilter ?? "", out string? selectedPath);
        foreach (var sheet in DateItems.Where(d => selectedPath == null || d.FilePath == selectedPath)
            .Select(d => d.Segment?.WorksheetName).Where(n => !string.IsNullOrEmpty(n)).Distinct())
            SheetFilterOptions.Add(sheet!);
        SelectedSheetFilter = SheetFilterOptions.Contains(previous) ? previous : "Tất cả sheet";
    }
    private bool FilterDateItem(object obj)
    {
        if (obj is not DateItemViewModel item) return false;
        if (SelectedSheetFilter != "Tất cả sheet" && item.Segment?.WorksheetName != SelectedSheetFilter) return false;

        // 1. Lọc theo file
        if (!string.IsNullOrWhiteSpace(SelectedFileFilter) &&
            !string.Equals(SelectedFileFilter, AllFilesFilter, StringComparison.OrdinalIgnoreCase))
        {
            if (!_fileFilterPathByLabel.TryGetValue(SelectedFileFilter, out string? selectedPath) ||
                !string.Equals(item.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        // 2. Lọc theo nhóm ngữ cảnh
        bool matchesCategory = ActiveCategoryFilter switch
        {
            "SignAndEffective" => item.ClassificationType is DateClassificationType.ContractSignDate
                                                          or DateClassificationType.ContractEffectiveDate
                                                          or DateClassificationType.ContractStartDate
                                                          or DateClassificationType.ContractEndDate,

            "PaymentAndHandover" => item.ClassificationType is DateClassificationType.PaymentDate
                                                            or DateClassificationType.HandoverDate
                                                            or DateClassificationType.AppendixDate,

            "Personal" => item.IsSensitivePersonalData,

            "Review" => item.IsReviewRequired || item.ClassificationType == DateClassificationType.Unknown,

            _ => true
        };

        if (!matchesCategory) return false;

        // 3. Lọc theo từ khóa tìm kiếm
        if (!string.IsNullOrWhiteSpace(SearchKeyword))
        {
            string kw = SearchKeyword.Trim();
            bool matchesSearch = item.RawText.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                                 item.FormattedContextDisplay.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                                 item.ClassificationTypeName.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                                 item.FileName.Contains(kw, StringComparison.OrdinalIgnoreCase);

            if (!matchesSearch) return false;
        }

        return true;
    }

    #region Commands

    [RelayCommand]
    public void SelectDateForPreview(DateItemViewModel? item)
    {
        if (item == null) return;

        string itemFilter = _fileFilterPathByLabel.FirstOrDefault(x =>
            string.Equals(x.Value, item.FilePath, StringComparison.OrdinalIgnoreCase)).Key ?? item.FileName;
        if (!string.Equals(SelectedFileFilter, itemFilter, StringComparison.OrdinalIgnoreCase))
        {
            SelectedFileFilter = itemFilter;
        }

        SelectedDateItem = item;
        RefreshPreview();
    }

    [RelayCommand]
    public void SetCategoryFilter(string category)
    {
        ActiveCategoryFilter = category;
    }

    [RelayCommand]
    public void SelectAllRecommended()
    {
        foreach (var item in FilteredDateItemsView.Cast<DateItemViewModel>().ToList())
        {
            item.IsSelected = item.IsRecommendedForReplacement;
        }
        UpdateCounters();
    }

    [RelayCommand]
    public void SelectAll()
    {
        foreach (var item in FilteredDateItemsView.Cast<DateItemViewModel>().ToList())
        {
            item.IsSelected = true;
        }
        UpdateCounters();
    }

    [RelayCommand]
    public void DeselectAll()
    {
        foreach (var item in FilteredDateItemsView.Cast<DateItemViewModel>().ToList())
        {
            item.IsSelected = false;
        }
        UpdateCounters();
    }

    [RelayCommand]
    public void ApplyBatchDate()
    {
        int appliedCount = 0;
        foreach (var item in FilteredDateItemsView.Cast<DateItemViewModel>().ToList())
        {
            if (item.IsSelected)
            {
                item.TargetNewDate = BatchTargetDate;
                appliedCount++;
            }
        }

        UpdateCounters();
    }

    [RelayCommand]
    public void NavigateBack()
    {
        AnalyzeMarkedDatesCommand.Cancel();
        RequestNavigateBack?.Invoke();
    }

    [RelayCommand]
    public void ContinueToPreview()
    {
        if (CanContinueToPreview) RequestNavigateToPreview?.Invoke();
    }

    #endregion

    partial void OnSelectedDateItemChanged(DateItemViewModel? value)
    {
        RefreshPreview();
    }

    private void EnsureVisiblePreviewSelection()
    {
        var visibleItems = FilteredDateItemsView.Cast<DateItemViewModel>().ToList();
        if (SelectedDateItem == null || !visibleItems.Contains(SelectedDateItem))
        {
            var nextSelection = visibleItems.FirstOrDefault();
            if (!ReferenceEquals(SelectedDateItem, nextSelection))
            {
                SelectedDateItem = nextSelection;
            }
            else
            {
                RefreshPreview();
            }
        }
        else
        {
            RefreshPreview();
        }
    }

    private void RefreshPreview()
    {
        var selectedFile = ResolvePreviewFile();
        BuildExcelContext();
        OnPropertyChanged(nameof(IsSpreadsheetPreview));
        PreviewSegments.Clear();

        if (selectedFile == null)
        {
            PreviewFileName = "Chưa chọn file";
            PreviewLocation = "Không có nội dung đã quét để xem trước";
            OnPropertyChanged(nameof(HasPreviewContent));
            PreviewRevision++;
            return;
        }

        PreviewFileName = selectedFile.FileName;
        PreviewLocation = SelectedDateItem != null &&
                          string.Equals(SelectedDateItem.FilePath, selectedFile.FilePath, StringComparison.OrdinalIgnoreCase)
            ? SelectedDateItem.SourceLocation
            : "Toàn bộ nội dung text đã quét";

        IEnumerable<DocumentTextSegment> segments = selectedFile.Segments;
        if (!segments.Any())
        {
            segments = DateItems
                .Where(x => string.Equals(x.FilePath, selectedFile.FilePath, StringComparison.OrdinalIgnoreCase))
                .Select(x => x.Segment)
                .Where(x => x != null)
                .Cast<DocumentTextSegment>()
                .DistinctBy(x => x.Id);
        }

        foreach (var segment in segments)
        {
            bool isTarget = ReferenceEquals(SelectedDateItem?.Segment, segment) ||
                            (!string.IsNullOrEmpty(segment.Id) && SelectedDateItem?.Segment?.Id == segment.Id);
            int highlightStart = isTarget ? SelectedDateItem!.Candidate.StartIndex : -1;
            int highlightLength = isTarget ? SelectedDateItem!.Candidate.Length : 0;

            if (isTarget && highlightLength <= 0)
            {
                highlightLength = SelectedDateItem!.RawText.Length;
            }

            PreviewSegments.Add(new PreviewTextSegment(
                segment.Id,
                GetStoryLabel(segment.StoryType),
                segment.SourceLocation,
                segment.LogicalText,
                highlightStart,
                highlightLength));
        }

        OnPropertyChanged(nameof(HasPreviewContent));
        PreviewRevision++;
    }

    private void BuildExcelContext()
    {
        var table = new DataTable();
        var target = SelectedDateItem?.Segment;
        if (IsSpreadsheetPreview && target != null && !string.IsNullOrEmpty(target.CellAddress))
        {
            static (int Column, int Row) ParseAddress(string address)
            {
                int column = 0, index = 0;
                while (index < address.Length && char.IsLetter(address[index]))
                    column = column * 26 + char.ToUpperInvariant(address[index++]) - 'A' + 1;
                return (column, int.TryParse(address[index..], out int row) ? row : 1);
            }
            static string ColumnName(int value)
            {
                string name = "";
                while (value > 0) { value--; name = (char)('A' + value % 26) + name; value /= 26; }
                return name;
            }
            var center = ParseAddress(target.CellAddress);
            int firstColumn = Math.Max(1, center.Column - 2);
            int lastColumn = Math.Min(16384, firstColumn + 4);
            int firstRow = Math.Max(1, center.Row - 3);
            int lastRow = Math.Min(1048576, firstRow + 6);
            table.Columns.Add("Hàng");
            for (int col = firstColumn; col <= lastColumn; col++) table.Columns.Add(ColumnName(col));
            var cells = SelectedDateItem!.FileItem.Segments
                .Where(s => s.WorksheetName == target.WorksheetName && !string.IsNullOrEmpty(s.CellAddress))
                .GroupBy(s => s.CellAddress).ToDictionary(g => g.Key!, g => g.First().LogicalText);
            for (int row = firstRow; row <= lastRow; row++)
            {
                var values = new object[lastColumn - firstColumn + 2];
                values[0] = row.ToString();
                for (int col = firstColumn; col <= lastColumn; col++)
                {
                    string address = ColumnName(col) + row;
                    cells.TryGetValue(address, out string? text);
                    values[col - firstColumn + 1] = (address == target.CellAddress ? "▶ " : "") + (text ?? "");
                }
                table.Rows.Add(values);
            }
        }
        ExcelContextRows = table.DefaultView;
        OnPropertyChanged(nameof(ExcelContextRows));
    }
    private ContractFileItem? ResolvePreviewFile()
    {
        if (!string.IsNullOrWhiteSpace(SelectedFileFilter) &&
            !string.Equals(SelectedFileFilter, AllFilesFilter, StringComparison.OrdinalIgnoreCase))
        {
            return _fileFilterPathByLabel.TryGetValue(SelectedFileFilter, out string? selectedPath)
                ? _previewFiles.FirstOrDefault(x => string.Equals(x.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase))
                : null;
        }

        return SelectedDateItem?.FileItem ?? _previewFiles.FirstOrDefault();
    }

    private static string GetStoryLabel(StoryType storyType) => storyType switch
    {
        StoryType.MainDocument => "Nội dung chính",
        StoryType.Table => "Bảng",
        StoryType.Header => "Đầu trang",
        StoryType.Footer => "Chân trang",
        StoryType.TextBox => "Hộp văn bản",
        StoryType.Footnote => "Chú thích cuối trang",
        StoryType.Endnote => "Chú thích cuối văn bản",
        StoryType.ContentControl => "Trường nội dung",
        StoryType.SpreadsheetCell => "Ô Excel",
        _ => "Vùng khác"
    };

    #region Counters & Properties

    public int TotalDatesCount => DateItems.Count;
    public int SelectedDatesCount => DateItems.Count(d => d.IsSelected);
    public int SensitiveWarningsCount => DateItems.Count(d => d.HasSensitiveWarning);
    public int ReviewRequiredCount => DateItems.Count(d => d.IsReviewRequired);

    public int SignAndEffectiveCount => DateItems.Count(d => d.ClassificationType is DateClassificationType.ContractSignDate 
                                                                                  or DateClassificationType.ContractEffectiveDate
                                                                                  or DateClassificationType.ContractStartDate
                                                                                  or DateClassificationType.ContractEndDate);

    public int PaymentAndHandoverCount => DateItems.Count(d => d.ClassificationType is DateClassificationType.PaymentDate 
                                                                                    or DateClassificationType.HandoverDate
                                                                                    or DateClassificationType.AppendixDate);

    public int PersonalCount => DateItems.Count(d => d.IsSensitivePersonalData);

    public bool CanContinueToPreview
    {
        get
        {
            var selectedItems = DateItems.Where(d => d.IsSelected).ToList();
            return !IsAnalyzingMarkedDates && selectedItems.Count > 0 && selectedItems.All(d => d.CanReplace && d.TargetNewDate.HasValue) && selectedItems.Any(d => d.HasEffectiveChange);
        }
    }

    public void UpdateCounters()
    {
        OnPropertyChanged(nameof(TotalDatesCount));
        OnPropertyChanged(nameof(SelectedDatesCount));
        OnPropertyChanged(nameof(SensitiveWarningsCount));
        OnPropertyChanged(nameof(ReviewRequiredCount));
        OnPropertyChanged(nameof(SignAndEffectiveCount));
        OnPropertyChanged(nameof(PaymentAndHandoverCount));
        OnPropertyChanged(nameof(PersonalCount));
        OnPropertyChanged(nameof(HasDateItems));
        OnPropertyChanged(nameof(HasSensitiveWarnings));
        OnPropertyChanged(nameof(CanContinueToPreview));
        OnPropertyChanged(nameof(ReadinessMessage));
        OnPropertyChanged(nameof(ContinueButtonText));

        UpdateCurrentFileInfoText();
    }

    private void UpdateCurrentFileInfoText()
    {
        if (string.IsNullOrWhiteSpace(SelectedFileFilter) ||
            string.Equals(SelectedFileFilter, AllFilesFilter, StringComparison.OrdinalIgnoreCase))
        {
            CurrentFileInfoText = $"TẤT CẢ FILE: {DateItems.Count} ngày được phát hiện ({SelectedDatesCount} ngày được chọn thay)";
        }
        else
        {
            _fileFilterPathByLabel.TryGetValue(SelectedFileFilter, out string? selectedPath);
            int fileDates = DateItems.Count(d => string.Equals(d.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase));
            int fileSelected = DateItems.Count(d => string.Equals(d.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase) && d.IsSelected);
            CurrentFileInfoText = $"FILE: {SelectedFileFilter} ({fileDates} ngày phát hiện • {fileSelected} ngày chọn thay)";
        }
    }

    #endregion
}

public sealed record PreviewTextSegment(
    string SegmentId,
    string StoryLabel,
    string SourceLocation,
    string Text,
    int HighlightStart,
    int HighlightLength);



