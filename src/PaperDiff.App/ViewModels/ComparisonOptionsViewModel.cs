using PaperDiff.Core.Models;

namespace PaperDiff.App.ViewModels;

public sealed class ComparisonOptionsViewModel : ObservableObject
{
    private bool _ignoreWhitespace;
    private bool _ignoreLineBreaks = true;
    private bool _ignorePageBreaks = true;
    private bool _ignoreFormatting;
    private bool _compareFields = true;
    private bool _compareFootnotes = true;
    private bool _compareTables = true;
    private bool _detectMoves = true;

    public event EventHandler? Changed;

    public bool IgnoreWhitespace
    {
        get => _ignoreWhitespace;
        set { if (SetProperty(ref _ignoreWhitespace, value)) Changed?.Invoke(this, EventArgs.Empty); }
    }

    public bool IgnoreLineBreaks
    {
        get => _ignoreLineBreaks;
        set { if (SetProperty(ref _ignoreLineBreaks, value)) Changed?.Invoke(this, EventArgs.Empty); }
    }

    public bool IgnorePageBreaks
    {
        get => _ignorePageBreaks;
        set { if (SetProperty(ref _ignorePageBreaks, value)) Changed?.Invoke(this, EventArgs.Empty); }
    }

    public bool IgnoreFormatting
    {
        get => _ignoreFormatting;
        set { if (SetProperty(ref _ignoreFormatting, value)) Changed?.Invoke(this, EventArgs.Empty); }
    }

    public bool CompareFields
    {
        get => _compareFields;
        set { if (SetProperty(ref _compareFields, value)) Changed?.Invoke(this, EventArgs.Empty); }
    }

    public bool CompareFootnotes
    {
        get => _compareFootnotes;
        set { if (SetProperty(ref _compareFootnotes, value)) Changed?.Invoke(this, EventArgs.Empty); }
    }

    public bool CompareTables
    {
        get => _compareTables;
        set { if (SetProperty(ref _compareTables, value)) Changed?.Invoke(this, EventArgs.Empty); }
    }

    public bool DetectMoves
    {
        get => _detectMoves;
        set { if (SetProperty(ref _detectMoves, value)) Changed?.Invoke(this, EventArgs.Empty); }
    }

    public ComparisonOptions ToOptions() => new()
    {
        IgnoreWhitespace = IgnoreWhitespace,
        IgnoreLineBreaks = IgnoreLineBreaks,
        IgnorePageBreaks = IgnorePageBreaks,
        IgnoreFormatting = IgnoreFormatting,
        CompareFields = CompareFields,
        CompareFootnotes = CompareFootnotes,
        CompareTables = CompareTables,
        DetectMoves = DetectMoves
    };

    public void CopyFrom(ComparisonOptions options)
    {
        _ignoreWhitespace = options.IgnoreWhitespace;
        _ignoreLineBreaks = options.IgnoreLineBreaks;
        _ignorePageBreaks = options.IgnorePageBreaks;
        _ignoreFormatting = options.IgnoreFormatting;
        _compareFields = options.CompareFields;
        _compareFootnotes = options.CompareFootnotes;
        _compareTables = options.CompareTables;
        _detectMoves = options.DetectMoves;
        OnPropertyChanged(string.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
