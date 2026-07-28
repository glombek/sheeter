using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sheeter.App.ViewModels;
using Sheeter.Core.Filtering;

namespace Sheeter.App.Models;

/// <summary>One node in the Filter tab's group tree — a combinator plus its own conditions and
/// nested subgroups, mirroring <see cref="FilterGroup"/>'s already-nestable shape. The root node
/// lives on <see cref="FilterViewModel.RootGroup"/>; every other node has a <see cref="_parent"/>
/// so it can remove itself.</summary>
public partial class FilterGroupViewModel : ObservableObject
{
    private readonly FilterViewModel _owner;
    private readonly FilterGroupViewModel? _parent;

    public ObservableCollection<FilterConditionEntry> Conditions { get; } = [];
    public ObservableCollection<FilterGroupViewModel> Subgroups { get; } = [];

    public IReadOnlyList<FilterOperator> Operators { get; } = Enum.GetValues<FilterOperator>();
    public IReadOnlyList<LogicalOperator> Combinators { get; } = Enum.GetValues<LogicalOperator>();

    /// <summary>Pass-through of <see cref="FilterViewModel.AvailableFields"/> — every node in the
    /// tree shares the same field list, sourced from the upstream join/pass-through result.</summary>
    public IReadOnlyList<string> AvailableFields => _owner.AvailableFields;

    public bool CanRemoveSelf => _parent is not null;

    [ObservableProperty]
    private LogicalOperator _combinator = LogicalOperator.And;

    public FilterGroupViewModel(FilterViewModel owner, FilterGroupViewModel? parent = null)
    {
        _owner = owner;
        _parent = parent;

        // AvailableFields is a pass-through computed property — relay the change so bound
        // ComboBoxes refresh (same pattern as EmailActionViewModel.AvailableFields).
        _owner.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FilterViewModel.AvailableFields))
            {
                OnPropertyChanged(nameof(AvailableFields));
            }
        };
    }

    [RelayCommand]
    private void AddCondition() =>
        Conditions.Add(new FilterConditionEntry { Field = AvailableFields.FirstOrDefault() ?? string.Empty });

    [RelayCommand]
    private void RemoveCondition(FilterConditionEntry? entry)
    {
        if (entry is not null)
        {
            Conditions.Remove(entry);
        }
    }

    [RelayCommand]
    private void AddSubgroup() => Subgroups.Add(new FilterGroupViewModel(_owner, this));

    [RelayCommand(CanExecute = nameof(CanRemoveSelf))]
    private void RemoveSelf() => _parent?.Subgroups.Remove(this);

    /// <summary>Builds a <see cref="FilterGroup"/> from this node and its subgroups recursively,
    /// or <c>null</c> when this node and every subgroup are empty.</summary>
    public FilterGroup? Build()
    {
        var conditions = Conditions
            .Select(c => new FilterCondition { Field = c.Field, Operator = c.Operator, Value = c.Value })
            .ToList();
        var subgroups = Subgroups
            .Select(g => g.Build())
            .Where(g => g is not null)
            .Select(g => g!)
            .ToList();

        if (conditions.Count == 0 && subgroups.Count == 0)
        {
            return null;
        }

        return new FilterGroup { Combinator = Combinator, Conditions = conditions, Groups = subgroups };
    }

    public static FilterGroupViewModel LoadFrom(FilterGroup group, FilterViewModel owner, FilterGroupViewModel? parent = null)
    {
        var viewModel = new FilterGroupViewModel(owner, parent) { Combinator = group.Combinator };

        foreach (var condition in group.Conditions)
        {
            viewModel.Conditions.Add(new FilterConditionEntry
            {
                Field = condition.Field,
                Operator = condition.Operator,
                Value = condition.Value,
            });
        }

        foreach (var subgroup in group.Groups)
        {
            viewModel.Subgroups.Add(LoadFrom(subgroup, owner, viewModel));
        }

        return viewModel;
    }
}
