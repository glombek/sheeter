using System.Collections.ObjectModel;
using System.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sheeter.App.Models;
using Sheeter.Core.Filtering;
using Sheeter.Core.Model;

namespace Sheeter.App.ViewModels;

/// <summary>
/// A flat list of conditions combined with a single AND/OR (nested filter groups are a phase 4
/// "Filter builder polish" concern per PLAN.md — <see cref="FilterGroup"/> already supports them).
/// </summary>
public partial class FilterViewModel : ObservableObject
{
    private readonly JoinViewModel _joinViewModel;

    public ObservableCollection<FilterConditionEntry> Conditions { get; } = [];

    public IReadOnlyList<FilterOperator> Operators { get; } = Enum.GetValues<FilterOperator>();
    public IReadOnlyList<LogicalOperator> Combinators { get; } = Enum.GetValues<LogicalOperator>();

    [ObservableProperty]
    private LogicalOperator _combinator = LogicalOperator.And;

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
    }

    /// <summary>Refreshes the field picker from the upstream join/pass-through result without
    /// requiring the user to apply a filter first just to see what fields are available.</summary>
    private void RefreshAvailableFields()
    {
        var input = _joinViewModel.GetEffectiveMergeResult();
        AvailableFields = input?.Columns.Select(c => c.Name).ToList() ?? [];
    }

    [RelayCommand]
    private void AddCondition()
    {
        RefreshAvailableFields();
        Conditions.Add(new FilterConditionEntry { Field = AvailableFields.FirstOrDefault() ?? string.Empty });
    }

    [RelayCommand]
    private void RemoveCondition(FilterConditionEntry? entry)
    {
        if (entry is not null)
        {
            Conditions.Remove(entry);
        }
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

        var group = new FilterGroup
        {
            Combinator = Combinator,
            Conditions = Conditions
                .Select(c => new FilterCondition { Field = c.Field, Operator = c.Operator, Value = c.Value })
                .ToList(),
        };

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

    /// <summary>Captures the current flat condition list, or <c>null</c> when there's nothing
    /// configured — matches this tab's current single-flat-group scope (no nested groups yet).</summary>
    public FilterGroup? BuildFilterGroup()
    {
        if (Conditions.Count == 0)
        {
            return null;
        }

        return new FilterGroup
        {
            Combinator = Combinator,
            Conditions = Conditions
                .Select(c => new FilterCondition { Field = c.Field, Operator = c.Operator, Value = c.Value })
                .ToList(),
        };
    }

    /// <summary>Rehydrates the Filter tab from a saved project and re-applies it immediately.
    /// Only the top-level conditions load — nested <see cref="FilterGroup.Groups"/> aren't shown
    /// by this version of the tab, which is surfaced as a non-fatal note rather than dropped silently.</summary>
    public void LoadFrom(FilterGroup? group)
    {
        if (group is null)
        {
            return;
        }

        Conditions.Clear();
        foreach (var condition in group.Conditions)
        {
            Conditions.Add(new FilterConditionEntry
            {
                Field = condition.Field,
                Operator = condition.Operator,
                Value = condition.Value,
            });
        }

        Combinator = group.Combinator;

        ApplyFilter();

        if (group.Groups.Count > 0)
        {
            Error = "Nested filter groups from this project aren't shown by this version of the Filter tab — only the top-level conditions were loaded.";
        }
    }
}
