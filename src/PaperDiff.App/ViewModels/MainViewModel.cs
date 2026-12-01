using System.Collections.ObjectModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using PaperDiff.App.Services;
using PaperDiff.Core.Diff;
using PaperDiff.Core.Docx;
using PaperDiff.Core.Export;
using PaperDiff.Core.Models;

namespace PaperDiff.App.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private readonly DiffEngine _engine = new();
    private readonly List<DiffRowViewModel> _allRows = [];
    private readonly List<Action> _requeryActions = [];
    private readonly AsyncRelayCommand _compareCommand;
    private readonly AsyncRelayCommand _cancelCommand;
    private readonly RelayCommand _nextChangeCommand;
    private readonly RelayCommand _previousChangeCommand;
    private readonly AsyncRelayCommand _exportMarkdownCommand;
    private readonly AsyncRelayCommand _exportHtmlCommand;
    private readonly AsyncRelayCommand _exportWordCommand;
    private readonly RelayCommand _toggleSelectedReviewCommand;
    private CancellationTokenSource? _comparisonCts;

    private DiffResult? _result;
    private string? _oldPath;
    private string? _newPath;
    private DiffRowViewModel? _selectedRow;
    private bool _isBusy;
    private bool _isComparing;
    private DisplayModeOption? _selectedDisplayMode;
    private int _contextParagraphs = 1;
    private ContextOption? _selectedContextOption;
    private string _searchText = "";
    private CategoryFilterOption? _selectedCategory;
    private SectionFilterOption? _selectedSection;
    private int _diffFontSize = 14;
    private bool _isDarkTheme;
    private bool _optionsDirty;
    private bool _isOptionsOpen;
    private string _statusText = "选择或拖入两个 .docx 文件开始比较。源文件只读，不会被修改。";
    private string _busyText = "正在解析并比较文档…";
    private bool _initialized;

    public MainViewModel()
    {
        CategoryFilters =
        [
            new CategoryFilterOption { Name = "全部类型", Category = ChangeCategory.None },
            new CategoryFilterOption { Name = "正文修改", Category = ChangeCategory.Text },
            new CategoryFilterOption { Name = "格式修改", Category = ChangeCategory.Formatting },
            new CategoryFilterOption { Name = "标题修改", Category = ChangeCategory.Heading },
            new CategoryFilterOption { Name = "表格修改", Category = ChangeCategory.Table },
            new CategoryFilterOption { Name = "图片/图表", Category = ChangeCategory.Figure },
            new CategoryFilterOption { Name = "公式修改", Category = ChangeCategory.Equation },
            new CategoryFilterOption { Name = "参考文献", Category = ChangeCategory.Reference },
            new CategoryFilterOption { Name = "脚注修改", Category = ChangeCategory.Footnote },
            new CategoryFilterOption { Name = "域代码", Category = ChangeCategory.Field },
            new CategoryFilterOption { Name = "段落移动", Category = ChangeCategory.Move }
        ];
        _selectedCategory = CategoryFilters[0];

        ContextOptions =
        [
            new ContextOption { Value = 0, Name = "0 段（仅变化）" },
            new ContextOption { Value = 1, Name = "1 段上下文" },
            new ContextOption { Value = 2, Name = "2 段上下文" },
            new ContextOption { Value = 3, Name = "3 段上下文" },
            new ContextOption { Value = 5, Name = "5 段上下文" },
            new ContextOption { Value = 10, Name = "10 段上下文" }
        ];

        DisplayModes =
        [
            new DisplayModeOption
            {
                Mode = ReaderDisplayMode.FullText,
                Name = "全文模式",
                Description = "显示整篇论文，包含所有未变化段落、表格和图片"
            },
            new DisplayModeOption
            {
                Mode = ReaderDisplayMode.ChangesOnly,
                Name = "仅变化",
                Description = "只显示发生变化的段落、表格和图片"
            },
            new DisplayModeOption
            {
                Mode = ReaderDisplayMode.ChangesWithContext,
                Name = "变化 + 上下文",
                Description = "显示变化内容，并保留前后若干段落作为阅读上下文"
            }
        ];
        _selectedDisplayMode = DisplayModes[0];

        _selectedContextOption = ContextOptions[1];
        SectionFilters = [new SectionFilterOption { Name = "全部章节", Path = null, Level = 1 }];
        _selectedSection = SectionFilters[0];

        Options.Changed += (_, _) =>
        {
            if (_result is null)
                return;
            OptionsDirty = true;
            StatusText = "比较选项已更改。点击“重新比较”或“应用并比较”使选项生效。";
        };

        BrowseOldCommand = Register(new AsyncRelayCommand(BrowseOldAsync, () => !IsBusy));
        BrowseNewCommand = Register(new AsyncRelayCommand(BrowseNewAsync, () => !IsBusy));
        SwapCommand = Register(new AsyncRelayCommand(SwapAsync, () => HasOldFile && HasNewFile && !IsBusy));
        _compareCommand = Register(new AsyncRelayCommand(CompareAsync, () => CanCompare && !IsBusy));
        _cancelCommand = Register(new AsyncRelayCommand(CancelComparisonAsync, () => IsBusy)) as AsyncRelayCommand
                         ?? throw new InvalidOperationException();
        _nextChangeCommand = Register(new RelayCommand(NextChange, () => VisibleRows.Any(r => r.IsChanged))) as RelayCommand
                             ?? throw new InvalidOperationException();
        _previousChangeCommand = Register(new RelayCommand(PreviousChange, () => VisibleRows.Any(r => r.IsChanged))) as RelayCommand
                                 ?? throw new InvalidOperationException();
        _toggleSelectedReviewCommand = Register(new RelayCommand(ToggleSelectedReview, () => SelectedRow is not null)) as RelayCommand
                                       ?? throw new InvalidOperationException();
        MarkAllReviewedCommand = Register(new RelayCommand(MarkAllReviewed, () => HasResult && !IsBusy));
        ResetReviewCommand = Register(new RelayCommand(ResetReview, () => HasResult && !IsBusy));
        _exportMarkdownCommand = Register(new AsyncRelayCommand(() => ExportReportAsync("md"), () => HasResult && !IsBusy)) as AsyncRelayCommand
                                 ?? throw new InvalidOperationException();
        _exportHtmlCommand = Register(new AsyncRelayCommand(() => ExportReportAsync("html"), () => HasResult && !IsBusy)) as AsyncRelayCommand
                             ?? throw new InvalidOperationException();
        _exportWordCommand = Register(new AsyncRelayCommand(ExportWordAsync, () => HasResult && !IsBusy)) as AsyncRelayCommand
                             ?? throw new InvalidOperationException();
        ToggleThemeCommand = Register(new RelayCommand(ToggleTheme));
        IncreaseFontCommand = Register(new RelayCommand(() => DiffFontSize = Math.Min(24, DiffFontSize + 1)));
        DecreaseFontCommand = Register(new RelayCommand(() => DiffFontSize = Math.Max(10, DiffFontSize - 1)));
        ClearFiltersCommand = Register(new RelayCommand(ClearFilters));
        ShowIssuesCommand = new RelayCommand(ShowIssues);
        AboutCommand = new RelayCommand(ShowAbout);
        ToggleOptionsCommand = new RelayCommand(() => IsOptionsOpen = !IsOptionsOpen);
        ApplyOptionsCommand = Register(new AsyncRelayCommand(ApplyOptionsAsync, () => CanCompare && !IsBusy));
        _isDarkTheme = ThemeManager.IsDark;
    }

    public ObservableCollection<DiffRowViewModel> VisibleRows { get; } = [];
    public ObservableCollection<DiffRowViewModel> ChangeRows { get; } = [];
    public ObservableCollection<OutlineItemViewModel> OutlineItems { get; } = [];
    public ObservableCollection<SectionFilterOption> SectionFilters { get; }
    public IReadOnlyList<CategoryFilterOption> CategoryFilters { get; }
    public IReadOnlyList<ContextOption> ContextOptions { get; }
    public IReadOnlyList<DisplayModeOption> DisplayModes { get; }
    public ComparisonOptionsViewModel Options { get; } = new();

    public ICommand BrowseOldCommand { get; }
    public ICommand BrowseNewCommand { get; }
    public ICommand SwapCommand { get; }
    public ICommand CompareCommand => _compareCommand;
    public ICommand CancelCompareCommand => _cancelCommand;
    public ICommand NextChangeCommand => _nextChangeCommand;
    public ICommand PreviousChangeCommand => _previousChangeCommand;
    public ICommand ToggleSelectedReviewCommand => _toggleSelectedReviewCommand;
    public ICommand MarkAllReviewedCommand { get; }
    public ICommand ResetReviewCommand { get; }
    public ICommand ExportMarkdownCommand => _exportMarkdownCommand;
    public ICommand ExportHtmlCommand => _exportHtmlCommand;
    public ICommand ExportWordCommand => _exportWordCommand;
    public ICommand ToggleThemeCommand { get; }
    public ICommand IncreaseFontCommand { get; }
    public ICommand DecreaseFontCommand { get; }
    public ICommand ClearFiltersCommand { get; }
    public ICommand ShowIssuesCommand { get; }
    public ICommand AboutCommand { get; }
    public ICommand ToggleOptionsCommand { get; }
    public ICommand ApplyOptionsCommand { get; }

    public string? OldPath
    {
        get => _oldPath;
        private set
        {
            if (!SetProperty(ref _oldPath, value))
                return;
            OnPropertyChanged(nameof(OldFileName));
            OnPropertyChanged(nameof(OldFileSubtitle));
            OnPropertyChanged(nameof(HasOldFile));
            OnPropertyChanged(nameof(CanCompare));
            RaiseCommandStates();
        }
    }

    public string? NewPath
    {
        get => _newPath;
        private set
        {
            if (!SetProperty(ref _newPath, value))
                return;
            OnPropertyChanged(nameof(NewFileName));
            OnPropertyChanged(nameof(NewFileSubtitle));
            OnPropertyChanged(nameof(HasNewFile));
            OnPropertyChanged(nameof(CanCompare));
            RaiseCommandStates();
        }
    }

    public bool HasOldFile => !string.IsNullOrWhiteSpace(OldPath);
    public bool HasNewFile => !string.IsNullOrWhiteSpace(NewPath);
    public bool CanCompare => HasOldFile && HasNewFile && !IsBusy;
    public string OldFileName => OldPath is null ? "选择旧版文件" : Path.GetFileName(OldPath);
    public string NewFileName => NewPath is null ? "选择新版文件" : Path.GetFileName(NewPath);
    public string OldFileSubtitle => OldPath is null
        ? "Original · 点击或拖入"
        : _result?.OldDocument.FileName == Path.GetFileName(OldPath)
            ? $"{_result.OldDocument.Statistics.Paragraphs} 段 · {_result.OldDocument.Statistics.Tables} 表 · {_result.OldDocument.Statistics.Images} 图 · {_result.OldDocument.Statistics.Words} 词"
            : "待比较";
    public string NewFileSubtitle => NewPath is null
        ? "Revised · 点击或拖入"
        : _result?.NewDocument.FileName == Path.GetFileName(NewPath)
            ? $"{_result.NewDocument.Statistics.Paragraphs} 段 · {_result.NewDocument.Statistics.Tables} 表 · {_result.NewDocument.Statistics.Images} 图 · {_result.NewDocument.Statistics.Words} 词"
            : "待比较";

    public DiffResult? Result
    {
        get => _result;
        private set
        {
            if (!SetProperty(ref _result, value))
                return;
            OnPropertyChanged(nameof(HasResult));
            OnPropertyChanged(nameof(HasVisibleRows));
            OnPropertyChanged(nameof(ShowEmptyState));
            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateMessage));
            OnPropertyChanged(nameof(CompareButtonText));
            OnPropertyChanged(nameof(PerformanceText));
            OnPropertyChanged(nameof(DocumentSummary));
            OnPropertyChanged(nameof(OldFileSubtitle));
            OnPropertyChanged(nameof(NewFileSubtitle));
            OnPropertyChanged(nameof(HasIssues));
            OnPropertyChanged(nameof(IssuesSummary));
            OnPropertyChanged(nameof(ReviewSummary));
            OnPropertyChanged(nameof(ReviewProgress));
            RaiseCommandStates();
        }
    }

    public bool HasResult => Result is not null;
    public bool HasVisibleRows => VisibleRows.Count > 0;
    public bool ShowEmptyState => !HasResult || !HasVisibleRows;
    public string EmptyStateTitle => HasResult
        ? (DisplayMode == ReaderDisplayMode.FullText
            ? "没有可显示的段落"
            : "未发现符合当前筛选条件的变化")
        : "拖入两个 .docx 文件开始比较";
    public string EmptyStateMessage => HasResult
        ? (DisplayMode == ReaderDisplayMode.FullText
            ? "当前筛选条件下没有可显示的段落。尝试清除搜索、章节或类型筛选。"
            : "尝试切换到“全文模式”、清除搜索或选择其他章节/类型。")
        : "左侧是旧版，右侧是新版。PaperDiff 完全在本地运行，不会上传或修改源文件。";
    public string CompareButtonText => HasResult ? "重新比较" : "开始比较";
    public string PerformanceText
    {
        get
        {
            if (Result is null)
                return "尚未比较";
            var ms = Result.Timings.TotalMs;
            var memory = Result.Timings.ManagedMemoryBytes / 1024.0 / 1024.0;
            return $"比较 {ms:F0} ms · 托管内存 {memory:F0} MB";
        }
    }

    public string DocumentSummary => Result is null
        ? ""
        : $"旧版 {Result.OldDocument.Statistics.Paragraphs} 段 / {Result.OldDocument.Statistics.Tables} 表 / " +
          $"{Result.OldDocument.Statistics.Images} 图 / {Result.OldDocument.Statistics.Words} 词 · " +
          $"新版 {Result.NewDocument.Statistics.Paragraphs} 段 / {Result.NewDocument.Statistics.Tables} 表 / " +
          $"{Result.NewDocument.Statistics.Images} 图 / {Result.NewDocument.Statistics.Words} 词";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value))
                return;
            OnPropertyChanged(nameof(CanCompare));
            RaiseCommandStates();
        }
    }

    public bool IsComparing
    {
        get => _isComparing;
        private set => SetProperty(ref _isComparing, value);
    }

    public string BusyText
    {
        get => _busyText;
        private set => SetProperty(ref _busyText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public ReaderDisplayMode DisplayMode => _selectedDisplayMode?.Mode ?? ReaderDisplayMode.FullText;
    public bool IsContextMode => DisplayMode == ReaderDisplayMode.ChangesWithContext;
    public bool OnlyChanges => DisplayMode == ReaderDisplayMode.ChangesOnly;

    public DisplayModeOption? SelectedDisplayMode
    {
        get => _selectedDisplayMode;
        set
        {
            if (value is null || !SetProperty(ref _selectedDisplayMode, value))
                return;
            OnPropertyChanged(nameof(DisplayMode));
            OnPropertyChanged(nameof(IsContextMode));
            OnPropertyChanged(nameof(OnlyChanges));
            OnPropertyChanged(nameof(EmptyStateTitle));
            OnPropertyChanged(nameof(EmptyStateMessage));
            ApplyFilters();
        }
    }

    public int ContextParagraphs
    {
        get => _contextParagraphs;
        set
        {
            if (!SetProperty(ref _contextParagraphs, Math.Max(0, value)))
                return;
            _selectedContextOption = ContextOptions.FirstOrDefault(o => o.Value == _contextParagraphs);
            OnPropertyChanged(nameof(SelectedContextOption));
            ApplyFilters();
        }
    }

    public ContextOption? SelectedContextOption
    {
        get => _selectedContextOption;
        set
        {
            if (!SetProperty(ref _selectedContextOption, value) || value is null)
                return;
            _contextParagraphs = value.Value;
            OnPropertyChanged(nameof(ContextParagraphs));
            ApplyFilters();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value ?? ""))
                ApplyFilters();
        }
    }

    public CategoryFilterOption? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value ?? CategoryFilters[0]))
                ApplyFilters();
        }
    }

    public SectionFilterOption? SelectedSection
    {
        get => _selectedSection;
        set
        {
            if (SetProperty(ref _selectedSection, value ?? SectionFilters[0]))
                ApplyFilters();
        }
    }

    public DiffRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (!SetProperty(ref _selectedRow, value))
                return;
            OnPropertyChanged(nameof(CurrentChangeLabel));
            OnPropertyChanged(nameof(HasSelectedRow));
            RaiseCommandStates();
        }
    }

    public bool HasSelectedRow => SelectedRow is not null;
    public string CurrentChangeLabel
    {
        get
        {
            var changed = VisibleRows.Where(r => r.IsChanged).ToList();
            if (changed.Count == 0)
                return "0 / 0";
            var index = SelectedRow is null ? -1 : changed.FindIndex(r => r.RowIndex == SelectedRow.RowIndex);
            return index < 0 ? $"0 / {changed.Count}" : $"{index + 1} / {changed.Count}";
        }
    }

    public int DiffFontSize
    {
        get => _diffFontSize;
        set
        {
            if (SetProperty(ref _diffFontSize, Math.Clamp(value, 10, 24)))
                OnPropertyChanged(nameof(DiffFontSizeLabel));
        }
    }

    public string DiffFontSizeLabel => $"{DiffFontSize} px";

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        private set
        {
            if (!SetProperty(ref _isDarkTheme, value))
                return;
            OnPropertyChanged(nameof(ThemeLabel));
        }
    }

    public string ThemeLabel => IsDarkTheme ? "深色" : "浅色";

    public bool OptionsDirty
    {
        get => _optionsDirty;
        private set
        {
            if (!SetProperty(ref _optionsDirty, value))
                return;
            OnPropertyChanged(nameof(CompareButtonText));
        }
    }

    public bool IsOptionsOpen
    {
        get => _isOptionsOpen;
        set => SetProperty(ref _isOptionsOpen, value);
    }

    public bool HasIssues => Result?.Issues.Count > 0;
    public string IssuesSummary => Result is null || Result.Issues.Count == 0
        ? ""
        : $"{Result.Issues.Count} 条覆盖提示";
    public int TotalChangeCount => Result?.Statistics.ChangedRows ?? 0;
    public int ReviewedCount => _allRows.Count(r => r.IsChanged && r.IsReviewed);
    public string ReviewSummary => $"{ReviewedCount} / {TotalChangeCount} 已审查";
    public double ReviewProgress => TotalChangeCount == 0 ? 0 : (double)ReviewedCount / TotalChangeCount * 100.0;
    public int VisibleCount => VisibleRows.Count;
    public string VisibleCountText => Result is null ? "" : $"显示 {VisibleRows.Count} / {Result.Rows.Count} 段";

    public async Task InitializeAsync()
    {
        if (_initialized)
            return;
        _initialized = true;
        var args = App.StartupArguments;
        if (args.Length == 0)
            return;
        var files = args.Where(File.Exists).Where(p => p.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)
                                                       || p.EndsWith(".docm", StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (files.Length >= 1)
            SetOldPathWithoutCompare(files[0]);
        if (files.Length >= 2)
            SetNewPathWithoutCompare(files[1]);
        if (files.Length >= 2)
            await CompareAsync();
    }

    public async Task HandleDroppedFilesAsync(IReadOnlyList<string> paths)
    {
        if (IsBusy)
            return;
        var files = paths.Where(File.Exists)
            .Where(p => Path.GetExtension(p) is ".docx" or ".docm" or ".DOCX" or ".DOCM")
            .Take(2)
            .ToArray();
        if (files.Length == 0)
        {
            StatusText = "拖入的文件不是受支持的 Word 文档（仅 .docx/.docm）。";
            return;
        }
        if (files.Length == 1)
        {
            if (!HasOldFile)
                SetOldPathWithoutCompare(files[0]);
            else
                SetNewPathWithoutCompare(files[0]);
        }
        else
        {
            SetOldPathWithoutCompare(files[0]);
            SetNewPathWithoutCompare(files[1]);
        }
        await AutoCompareIfReadyAsync();
    }

    public void NavigateToRow(DiffRowViewModel row)
    {
        if (!VisibleRows.Contains(row))
        {
            _selectedCategory = CategoryFilters[0];
            OnPropertyChanged(nameof(SelectedCategory));
            _selectedSection = SectionFilters[0];
            OnPropertyChanged(nameof(SelectedSection));
            _searchText = "";
            OnPropertyChanged(nameof(SearchText));
            _selectedDisplayMode = DisplayModes[0];
            OnPropertyChanged(nameof(SelectedDisplayMode));
            OnPropertyChanged(nameof(DisplayMode));
            OnPropertyChanged(nameof(IsContextMode));
            OnPropertyChanged(nameof(OnlyChanges));
            ApplyFilters();
        }
        SelectedRow = row;
    }

    public void CopyOld(DiffRowViewModel row) => CopyText(row.Row.OldBlock?.DisplayText, "已复制原文");
    public void CopyNew(DiffRowViewModel row) => CopyText(row.Row.NewBlock?.DisplayText, "已复制修改后文本");

    public void CancelWork()
    {
        _comparisonCts?.Cancel();
    }

    public void OnReviewChanged(DiffRowViewModel row)
    {
        OnPropertyChanged(nameof(ReviewedCount));
        OnPropertyChanged(nameof(ReviewSummary));
        OnPropertyChanged(nameof(ReviewProgress));
        StatusText = row.IsReviewed ? "已标记为已审查。" : "已标记为待审查。";
    }

    private void CopyText(string? text, string successMessage)
    {
        if (string.IsNullOrEmpty(text))
        {
            StatusText = "该侧没有可复制的文本。";
            return;
        }
        try
        {
            Clipboard.SetText(text);
            StatusText = successMessage + $"（{text.Length} 字符）";
        }
        catch (Exception ex)
        {
            StatusText = "复制失败：" + ex.Message;
        }
    }

    private async Task BrowseOldAsync()
    {
        var path = PickFile("选择旧版 Word 文档（Original）");
        if (path is null)
            return;
        SetOldPathWithoutCompare(path);
        await AutoCompareIfReadyAsync();
    }

    private async Task BrowseNewAsync()
    {
        var path = PickFile("选择新版 Word 文档（Revised）");
        if (path is null)
            return;
        SetNewPathWithoutCompare(path);
        await AutoCompareIfReadyAsync();
    }

    private async Task SwapAsync()
    {
        if (!HasOldFile || !HasNewFile)
            return;
        var old = OldPath!;
        var next = NewPath!;
        SetOldPathWithoutCompare(next);
        SetNewPathWithoutCompare(old);
        await AutoCompareIfReadyAsync();
    }

    private string? PickFile(string title)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "Word 文档 (*.docx;*.docm)|*.docx;*.docm|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private void SetOldPathWithoutCompare(string path)
    {
        path = Path.GetFullPath(path);
        if (string.Equals(path, OldPath, StringComparison.OrdinalIgnoreCase))
            return;
        if (HasResult)
            ClearResult();
        OldPath = path;
        StatusText = HasNewFile ? "已选择旧版。点击“开始比较”或重新选择新版自动比较。" : "已选择旧版，请继续选择新版。";
    }

    private void SetNewPathWithoutCompare(string path)
    {
        path = Path.GetFullPath(path);
        if (string.Equals(path, NewPath, StringComparison.OrdinalIgnoreCase))
            return;
        if (HasResult)
            ClearResult();
        NewPath = path;
        StatusText = HasOldFile ? "已选择新版。点击“开始比较”或等待自动比较。" : "已选择新版，请继续选择旧版。";
    }

    private async Task AutoCompareIfReadyAsync()
    {
        if (CanCompare && HasOldFile && HasNewFile)
            await CompareAsync();
    }

    private async Task CompareAsync()
    {
        if (!CanCompare)
            return;
        var oldPath = OldPath!;
        var newPath = NewPath!;
        if (string.Equals(oldPath, newPath, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show("新旧版本选择了同一个文件，请选择不同文件。", "PaperDiff",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _comparisonCts?.Cancel();
        var cts = new CancellationTokenSource();
        _comparisonCts = cts;
        ImagePreviewCache.Clear();
        IsBusy = true;
        IsComparing = true;
        BusyText = "正在解析、对齐并比较文档…";
        StatusText = "比较中：正在读取 DOCX 结构与文本…";
        try
        {
            var options = Options.ToOptions();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = await Task.Run(() =>
            {
                var diff = _engine.CompareFiles(oldPath, newPath, options, cts.Token);
                cts.Token.ThrowIfCancellationRequested();
                AddSourceIntegrityIssue(diff, oldPath, newPath);
                return diff;
            }, cts.Token);
            watch.Stop();
            if (cts.IsCancellationRequested)
                return;
            if (!string.Equals(OldPath, oldPath, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(NewPath, newPath, StringComparison.OrdinalIgnoreCase))
                return;

            Result = result;
            OptionsDirty = false;
            BuildRowsAndOutline(result);
            ApplyFilters();
            SelectedRow = DisplayMode == ReaderDisplayMode.FullText
                ? VisibleRows.FirstOrDefault()
                : VisibleRows.FirstOrDefault(r => r.IsChanged) ?? VisibleRows.FirstOrDefault();
            StatusText = result.Statistics.ChangedRows == 0
                ? "比较完成：当前选项下未发现差异。"
                : $"比较完成：{result.Statistics.SummaryText}。";
            BusyText = "正在准备界面…";
            OnPropertyChanged(nameof(TotalChangeCount));
            OnPropertyChanged(nameof(ReviewedCount));
            OnPropertyChanged(nameof(ReviewSummary));
            OnPropertyChanged(nameof(ReviewProgress));
            OnPropertyChanged(nameof(HasIssues));
            OnPropertyChanged(nameof(IssuesSummary));
            OnPropertyChanged(nameof(VisibleCountText));
            OnPropertyChanged(nameof(EmptyStateTitle));
            RaiseCommandStates();
        }
        catch (OperationCanceledException)
        {
            StatusText = "比较已取消。";
        }
        catch (DocumentReadException ex)
        {
            StatusText = "读取文档失败。";
            MessageBox.Show(ex.Message + "\n\n错误代码：" + ex.Code, "无法读取文档",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            StatusText = "比较失败。";
            MessageBox.Show("比较文档时发生错误：\n\n" + ex.Message, "PaperDiff",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (ReferenceEquals(_comparisonCts, cts))
                _comparisonCts = null;
            cts.Dispose();
            IsBusy = false;
            IsComparing = false;
            RaiseCommandStates();
        }
    }

    private async Task CancelComparisonAsync()
    {
        _comparisonCts?.Cancel();
        StatusText = "正在取消比较…";
        await Task.CompletedTask;
    }

    private async Task ApplyOptionsAsync()
    {
        IsOptionsOpen = false;
        await CompareAsync();
    }

    private void BuildRowsAndOutline(DiffResult result)
    {
        _allRows.Clear();
        foreach (var row in result.Rows)
            _allRows.Add(new DiffRowViewModel(row, this));

        OutlineItems.Clear();
        foreach (var rowVm in _allRows)
        {
            var block = rowVm.Row.NewBlock ?? rowVm.Row.OldBlock;
            if (block is null)
                continue;
            var isHeading = block.Category is ParagraphCategory.Title or ParagraphCategory.Heading or ParagraphCategory.AbstractHeading
                            || block.OutlineLevel > 0;
            if (!isHeading)
                continue;
            var level = Math.Clamp(block.OutlineLevel <= 0 ? 1 : block.OutlineLevel, 1, 6);
            var title = block.DisplayText.Trim();
            if (string.IsNullOrWhiteSpace(title))
                title = "（空标题）";
            OutlineItems.Add(new OutlineItemViewModel
            {
                Title = title,
                Prefix = new string('·', Math.Max(0, level - 1)),
                Level = level,
                Indent = new Thickness((level - 1) * 13, 0, 0, 0),
                Row = rowVm,
                NavigateCommand = new RelayCommand(() => NavigateToRow(rowVm))
            });
        }

        var selectedSectionPath = SelectedSection?.Path;
        SectionFilters.Clear();
        SectionFilters.Add(new SectionFilterOption { Name = "全部章节", Path = null, Level = 1 });
        foreach (var section in result.Sections)
        {
            SectionFilters.Add(new SectionFilterOption
            {
                Name = section.FullPath,
                Path = section.FullPath,
                Level = Math.Clamp(section.Level, 1, 8),
                Indent = new Thickness(Math.Max(0, section.Level - 1) * 12, 0, 0, 0)
            });
        }
        _selectedSection = SectionFilters.FirstOrDefault(s => s.Path == selectedSectionPath) ?? SectionFilters[0];
        OnPropertyChanged(nameof(SelectedSection));
        OnPropertyChanged(nameof(SectionFilters));
        OnPropertyChanged(nameof(TotalChangeCount));
        OnPropertyChanged(nameof(ReviewedCount));
        OnPropertyChanged(nameof(ReviewSummary));
        OnPropertyChanged(nameof(ReviewProgress));
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(IssuesSummary));
        OnPropertyChanged(nameof(OldFileSubtitle));
        OnPropertyChanged(nameof(NewFileSubtitle));
        OnPropertyChanged(nameof(DocumentSummary));
        OnPropertyChanged(nameof(PerformanceText));
    }

    private void ApplyFilters()
    {
        if (Result is null)
        {
            VisibleRows.Clear();
            ChangeRows.Clear();
            SelectedRow = null;
            UpdateVisibleState();
            return;
        }

        var selectedId = SelectedRow?.Row.ChangeId;
        var matched = _allRows.Where(MatchesFilters).ToList();
        var changed = matched.Where(r => r.IsChanged).ToList();

        ChangeRows.Clear();
        foreach (var row in changed)
            ChangeRows.Add(row);

        IEnumerable<DiffRowViewModel> selected;
        if (DisplayMode == ReaderDisplayMode.FullText)
        {
            // Full text is always complete; search/category/section filters narrow it without hiding
            // unchanged paragraphs that match.
            selected = matched;
        }
        else
        {
            selected = changed;
        }

        var include = new HashSet<int>(selected.Select(r => r.RowIndex));
        if (DisplayMode == ReaderDisplayMode.ChangesWithContext && ContextParagraphs > 0)
        {
            foreach (var row in selected.ToList())
            {
                for (var offset = -ContextParagraphs; offset <= ContextParagraphs; offset++)
                {
                    var index = row.RowIndex + offset;
                    if (index >= 0 && index < _allRows.Count)
                        include.Add(index);
                }
            }
        }

        var visible = _allRows.Where(r => include.Contains(r.RowIndex)).OrderBy(r => r.RowIndex).ToList();
        VisibleRows.Clear();
        foreach (var row in visible)
            VisibleRows.Add(row);

        if (selectedId is not null)
        {
            var current = _allRows.FirstOrDefault(r => r.Row.ChangeId == selectedId);
            if (current is not null && VisibleRows.Contains(current))
                SelectedRow = current;
            else if (SelectedRow is not null && !VisibleRows.Contains(SelectedRow))
                SelectedRow = null;
        }
        else if (SelectedRow is null && visible.Count > 0)
        {
            SelectedRow = visible.FirstOrDefault(r => r.IsChanged);
        }

        UpdateVisibleState();
    }

    private bool MatchesFilters(DiffRowViewModel row)
    {
        if (SelectedCategory is { Category: not ChangeCategory.None } category
            && (row.Row.Categories & category.Category) == 0)
            return false;
        if (SelectedSection is { Path: not null } section)
        {
            var path = row.Row.SectionPath;
            if (!string.Equals(path, section.Path, StringComparison.Ordinal)
                && !(path?.StartsWith(section.Path + " › ", StringComparison.Ordinal) ?? false))
                return false;
        }
        var query = SearchText.Trim();
        if (query.Length > 0)
        {
            var haystack = string.Join("\n",
                row.Row.OldDisplayText,
                row.Row.NewDisplayText,
                row.Row.SectionPath,
                row.Row.ChangeSummary,
                row.CategoryText,
                string.Join("\n", row.Row.Details.Select(d => $"{d.Label} {d.OldValue} {d.NewValue}")));
            if (!haystack.Contains(query, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private void UpdateVisibleState()
    {
        OnPropertyChanged(nameof(HasVisibleRows));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateTitle));
        OnPropertyChanged(nameof(EmptyStateMessage));
        OnPropertyChanged(nameof(VisibleCount));
        OnPropertyChanged(nameof(VisibleCountText));
        OnPropertyChanged(nameof(CurrentChangeLabel));
        OnPropertyChanged(nameof(TotalChangeCount));
        OnPropertyChanged(nameof(ReviewedCount));
        OnPropertyChanged(nameof(ReviewSummary));
        OnPropertyChanged(nameof(ReviewProgress));
        RaiseCommandStates();
    }

    private void ClearResult()
    {
        Result = null;
        _allRows.Clear();
        VisibleRows.Clear();
        ChangeRows.Clear();
        OutlineItems.Clear();
        SectionFilters.Clear();
        SectionFilters.Add(new SectionFilterOption { Name = "全部章节", Path = null, Level = 1 });
        SelectedRow = null;
        OnPropertyChanged(nameof(SectionFilters));
        OnPropertyChanged(nameof(TotalChangeCount));
        OnPropertyChanged(nameof(ReviewedCount));
        OnPropertyChanged(nameof(ReviewSummary));
        OnPropertyChanged(nameof(ReviewProgress));
    }

    private void ClearFilters()
    {
        _selectedCategory = CategoryFilters[0];
        OnPropertyChanged(nameof(SelectedCategory));
        _selectedSection = SectionFilters.Count > 0 ? SectionFilters[0] : null;
        OnPropertyChanged(nameof(SelectedSection));
        _searchText = "";
        OnPropertyChanged(nameof(SearchText));
        _contextParagraphs = 1;
        _selectedContextOption = ContextOptions[1];
        OnPropertyChanged(nameof(ContextParagraphs));
        OnPropertyChanged(nameof(SelectedContextOption));
        _selectedDisplayMode = DisplayModes[0];
        OnPropertyChanged(nameof(SelectedDisplayMode));
        OnPropertyChanged(nameof(DisplayMode));
        OnPropertyChanged(nameof(IsContextMode));
        OnPropertyChanged(nameof(OnlyChanges));
        ApplyFilters();
    }

    private void NextChange()
    {
        var changed = VisibleRows.Where(r => r.IsChanged).ToList();
        if (changed.Count == 0)
            return;
        var index = SelectedRow is null ? -1 : changed.FindIndex(r => r.RowIndex == SelectedRow.RowIndex);
        SelectedRow = changed[(index + 1 + changed.Count) % changed.Count];
        OnPropertyChanged(nameof(CurrentChangeLabel));
    }

    private void PreviousChange()
    {
        var changed = VisibleRows.Where(r => r.IsChanged).ToList();
        if (changed.Count == 0)
            return;
        var index = SelectedRow is null ? 0 : changed.FindIndex(r => r.RowIndex == SelectedRow.RowIndex);
        if (index <= 0)
            index = changed.Count;
        SelectedRow = changed[(index - 1 + changed.Count) % changed.Count];
        OnPropertyChanged(nameof(CurrentChangeLabel));
    }

    private void ToggleSelectedReview()
    {
        if (SelectedRow is null)
            return;
        SelectedRow.IsReviewed = !SelectedRow.IsReviewed;
        OnPropertyChanged(nameof(ReviewedCount));
        OnPropertyChanged(nameof(ReviewSummary));
        OnPropertyChanged(nameof(ReviewProgress));
    }

    private void MarkAllReviewed()
    {
        foreach (var row in _allRows.Where(r => r.IsChanged))
            row.IsReviewed = true;
        OnPropertyChanged(nameof(ReviewedCount));
        OnPropertyChanged(nameof(ReviewSummary));
        OnPropertyChanged(nameof(ReviewProgress));
        StatusText = "所有变化已标记为已审查。";
    }

    private void ResetReview()
    {
        foreach (var row in _allRows.Where(r => r.IsChanged))
            row.IsReviewed = false;
        OnPropertyChanged(nameof(ReviewedCount));
        OnPropertyChanged(nameof(ReviewSummary));
        OnPropertyChanged(nameof(ReviewProgress));
        StatusText = "审查状态已重置。";
    }

    private async Task ExportReportAsync(string format)
    {
        if (Result is null)
            return;
        var extension = format == "md" ? ".md" : ".html";
        var filter = format == "md" ? "Markdown (*.md)|*.md" : "HTML (*.html)|*.html";
        var dialog = new SaveFileDialog
        {
            Title = "导出修改对照报告",
            Filter = filter,
            DefaultExt = extension,
            AddExtension = true,
            FileName = DefaultExportName(extension),
            InitialDirectory = OldPath is not null ? Path.GetDirectoryName(OldPath) : null
        };
        if (dialog.ShowDialog() != true)
            return;
        var path = dialog.FileName;
        IsBusy = true;
        BusyText = "正在生成报告…";
        StatusText = "正在导出报告…";
        try
        {
            var result = Result;
            await Task.Run(() =>
            {
                if (format == "md")
                    new MarkdownReportExporter().Export(result, path);
                else
                    new HtmlReportExporter().Export(result, path);
            });
            StatusText = "报告已导出：" + path;
            MessageBox.Show("报告已导出：\n\n" + path + "\n\n报告包含章节位置、原文、修改后文本、修改类型与审查状态。",
                "导出完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusText = "报告导出失败。";
            MessageBox.Show("导出报告失败：\n\n" + ex.Message, "PaperDiff",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private async Task ExportWordAsync()
    {
        if (Result is null || OldPath is null || NewPath is null)
            return;
        var dialog = new SaveFileDialog
        {
            Title = "导出 Word 原生 Track Changes 修订文档",
            Filter = "Word 文档 (*.docx)|*.docx",
            DefaultExt = ".docx",
            AddExtension = true,
            FileName = DefaultExportName("_track_changes.docx"),
            InitialDirectory = Path.GetDirectoryName(OldPath)
        };
        if (dialog.ShowDialog() != true)
            return;

        IsBusy = true;
        BusyText = "正在生成 Word 原生修订文档…";
        StatusText = "正在调用本地 OOXML 比较引擎生成 Track Changes…";
        try
        {
            var options = Options.ToOptions();
            var output = dialog.FileName;
            var author = "PaperDiff";
            var exportResult = await Task.Run(() =>
                new NativeRedlineExporter().Export(OldPath, NewPath, output, options, author));
            if (!exportResult.Success)
            {
                StatusText = "Word 修订文档导出失败。";
                MessageBox.Show(exportResult.ErrorMessage ?? "未知错误。", "导出失败",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            StatusText = "Word 修订文档已导出：" + output;
            var verificationText = exportResult.Verification.FullyVerified
                ? "接受全部修订 = 新版正文：通过\n拒绝全部修订 = 旧版正文：通过"
                : "自动校验未完全通过。\n" +
                  $"接受全部修订 = 新版正文：{(exportResult.Verification.AcceptMatchesRevised ? "通过" : "未通过")}\n" +
                  $"拒绝全部修订 = 旧版正文：{(exportResult.Verification.RejectMatchesOriginal ? "通过" : "未通过")}";
            var warningText = exportResult.Warnings.Count > 0
                ? "\n\n兼容性提示：\n" + string.Join("\n", exportResult.Warnings.Take(8))
                : "";
            MessageBox.Show(
                "已生成带 Word 原生 Track Changes 的独立 .docx 文件：\n\n" + output +
                $"\n\n修订条目：{exportResult.RevisionCount}；文件大小：{exportResult.FileSize:N0} 字节" +
                "\n\n" + verificationText +
                "\n\n校验覆盖：" + exportResult.Verification.Coverage +
                warningText +
                "\n\n源文件未被修改，不会覆盖旧版或新版。",
                exportResult.Verification.FullyVerified ? "Word 修订导出完成" : "Word 修订导出完成（请核对校验）",
                MessageBoxButton.OK,
                exportResult.Verification.FullyVerified ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            StatusText = "Word 修订文档导出失败。";
            MessageBox.Show("导出 Word 修订文档失败：\n\n" + ex.Message, "PaperDiff",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private string DefaultExportName(string extension)
    {
        var oldName = OldPath is null ? "original" : Path.GetFileNameWithoutExtension(OldPath);
        var newName = NewPath is null ? "revised" : Path.GetFileNameWithoutExtension(NewPath);
        var name = $"{oldName}__vs__{newName}{extension}";
        foreach (var invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '_');
        return name;
    }

    private void ToggleTheme()
    {
        var selectedId = SelectedRow?.Row.ChangeId;
        ThemeManager.Apply(!IsDarkTheme);
        IsDarkTheme = ThemeManager.IsDark;
        if (_result is not null)
        {
            var rowStates = _allRows.ToDictionary(r => r.Row.ChangeId, r => r.IsReviewed);
            BuildRowsAndOutline(_result);
            foreach (var row in _allRows)
            {
                if (rowStates.TryGetValue(row.Row.ChangeId, out var reviewed))
                    row.IsReviewed = reviewed;
            }
            ApplyFilters();
            SelectedRow = _allRows.FirstOrDefault(r => r.Row.ChangeId == selectedId)
                         ?? VisibleRows.FirstOrDefault();
        }
    }

    private void ShowIssues()
    {
        if (Result is null)
            return;
        if (Result.Issues.Count == 0)
        {
            MessageBox.Show("未检测到需要提示的元素。", "覆盖范围", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var lines = Result.Issues.Select(issue =>
            $"[{issue.Level}] {issue.Message}" + (string.IsNullOrEmpty(issue.Location) ? "" : $"\n位置：{issue.Location}"));
        MessageBox.Show(string.Join("\n\n", lines),
            "覆盖范围与限制",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ShowAbout()
    {
        MessageBox.Show(
            "PaperDiff 0.2.0\n轻量级学术论文 Word 版本对比工具\n\n" +
            "• 全文 / 仅变化 / 变化+上下文三种阅读模式\n" +
            "• 类 Word/PDF 阅读器的居中页面布局\n" +
            "• 按真实表格结构渲染行列、合并单元格、列宽、边框和对齐\n" +
            "• 正文图片本地渲染，并提示新增、删除、替换和尺寸变化\n" +
            "• 完全本地运行，无联网、无登录、无遥测\n" +
            "• 核心差异引擎确定性、可复现，不使用 LLM\n" +
            "• 源文件只读，不保存或覆盖原始文档\n" +
            "• Word 原生 Track Changes 导出使用本地 OOXML 引擎，无需安装 Word\n\n" +
            "开源组件：Open XML SDK（MIT）、Docxodus（MIT）\n" +
            "差异算法：自实现 Myers 序列差异 + 段落/表格对齐",
            "关于 PaperDiff",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void AddSourceIntegrityIssue(DiffResult diff, string oldPath, string newPath)
    {
        try
        {
            var oldHash = ComputeHash(oldPath);
            var newHash = ComputeHash(newPath);
            if (!string.Equals(oldHash, diff.OldDocument.Sha256, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(newHash, diff.NewDocument.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                diff.Issues.Add(new DocumentIssue(IssueLevel.Warning, "source_changed",
                    "比较期间源文件内容发生了变化。显示结果对应比较开始时的只读快照，请重新比较。"));
            }
        }
        catch (Exception ex)
        {
            diff.Issues.Add(new DocumentIssue(IssueLevel.Info, "source_hash_failed",
                "无法完成源文件完整性复核：" + ex.Message));
        }
    }

    private static string ComputeHash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private T Register<T>(T command) where T : class
    {
        switch (command)
        {
            case AsyncRelayCommand asyncCommand:
                _requeryActions.Add(asyncCommand.RaiseCanExecuteChanged);
                break;
            case RelayCommand relayCommand:
                _requeryActions.Add(relayCommand.RaiseCanExecuteChanged);
                break;
        }
        return command;
    }

    private void RaiseCommandStates()
    {
        foreach (var action in _requeryActions)
            action();
    }
}
