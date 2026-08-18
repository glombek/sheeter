using System.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sheeter.App.Models;
using Sheeter.Core.Filtering;
using Sheeter.Core.Model;

namespace Sheeter.App.ViewModels;

/// <summary>A tree of <see cref="FilterGroupViewModel"/> nodes rooted at <see cref="RootGroup"/>,
/// matching <see cref="FilterGroup"/>'s nestable shape one-to-one (see Phase 5 "Filter builder
/// polish" in PLAN.md — the flat single-group version was Phase 3/4's deliberate simplification).</summary>
public partial class FilterViewModel : ObservableObject
{
    private readonly JoinViewModel _joinViewModel;

    [ObservableProperty]
    private FilterGroupViewModel _rootGroup;

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private DataTable? _previewTable;

    [ObservableProperty]
    private IReadOnlyList<string> _availableFields = [];

    public MergeResult? FilteredResult { get; private set; }

    public FilterViewModel(JoinViewModel joinViewModel)
    {
        _joinViewModel = joinViewModel;
        _rootGroup = new FilterGroupViewModel(this);
        _joinViewModel.ResultChanged += OnUpstreamResultChanged;
    }

    /// <summary>Keeps the filter in step when the data underneath it changes (a replaced
    /// spreadsheet, a re-run join). The field pickers always refresh; the filter itself is only
    /// re-applied if it had already been applied once, so this never runs a filter the user hasn't
    /// asked for — it just stops an already-shown result from going stale behind their back.</summary>
    private void OnUpstreamResultChanged(object? sender, EventArgs e)
    {
        RefreshAvailableFields();

        if (FilteredResult is not null)
        {
            ApplyFilter();
        }
    }

    /// <summary>Refreshes the field picker from the upstream join/pass-through result without
    /// requiring the user to apply a filter first just to see what fields are available.</summary>
    private void RefreshAvailableFields()
    {
        var input = _joinViewModel.GetEffectiveMergeResult();
        AvailableFields = input?.Columns.Select(c => c.Name).ToList() ?? [];
    }

    [RelayCommand]
    private void ApplyFilter()
    {
        Error = null;
        FilteredResult = null;
        PreviewTable = null;
        Summary = string.Empty;

        var input = _joinViewModel.GetEffectiveMergeResult();
        if (input is null)
        {
            Error = "Load data sources and, if there's more than one, run a join preview first.";
            return;
        }

        RefreshAvailableFields();

        // An empty tree (no conditions, no subgroups anywhere) matches every row, same as before
        // the tree existed — RootGroup.Build() returns null in that case, so fall back to an
        // explicitly empty top-level group rather than treating "nothing configured" as an error.
        var group = RootGroup.Build() ?? new FilterGroup { Combinator = RootGroup.Combinator };

        try
        {
            var filtered = FilterEngine.Apply(input, group);
            FilteredResult = filtered;
            Summary = $"{filtered.Rows.Count} of {input.Rows.Count} rows match";
            PreviewTable = DataTableConverter.Build(
                filtered.Columns,
                filtered.Rows.Count,
                (i, field) => filtered.Rows[i][field]);
        }
        catch (FilterException ex)
        {
            Error = ex.Message;
        }
    }

    /// <summary>The rows an action (or a template preview) should run against. Applying a filter
    /// is optional: with no conditions configured this is simply every upstream row, so a
    /// single-spreadsheet project can go straight from Data Sources to Actions without visiting
    /// this tab at all.
    ///
    /// It applies the filter itself rather than reading whatever <see cref="FilteredResult"/>
    /// happens to hold, so configured-but-never-applied conditions are honoured instead of being
    /// silently ignored — quietly acting on unfiltered rows would be the dangerous failure here.
    /// Returns <c>null</c> only when there's genuinely nothing upstream, with the reason in
    /// <see cref="Error"/>.</summary>
    public MergeResult? GetRowsForActions()
    {
        ApplyFilter();
        return FilteredResult;
    }

    /// <summary>Captures the whole group tree, or <c>null</c> when nothing is configured
    /// anywhere in it.</summary>
    public FilterGroup? BuildFilterGroup() => RootGroup.Build();

    /// <summary>Rehydrates the Filter tab's whole group tree from a saved project and re-applies
    /// it immediately.</summary>
    public void LoadFrom(FilterGroup? group)
    {
        if (group is null)
        {
            return;
        }

        RootGroup = FilterGroupViewModel.LoadFrom(group, this);
        ApplyFilter();
    }
}
