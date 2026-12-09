using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sheeter.Core.Actions;
using Sheeter.Core.Actions.Email;
using Sheeter.Core.Actions.Export;

namespace Sheeter.App.ViewModels;

/// <summary>Owns the Actions tab's add/remove/configure list of <see cref="IActionEditorViewModel"/>
/// instances, replacing the single fixed <see cref="EmailActionViewModel"/> tab from Phases 3/4
/// (see PLAN.md Phase 5, "WPF: Actions tab (add/remove/configure)"). <see cref="_editorFactories"/>
/// maps an <see cref="ActionRegistry"/> <c>typeId</c> to a UI-only editor-VM factory — a new
/// built-in action type (Webhook/Export in Phases 6/7) plugs in by adding one more entry here,
/// no other change to this class or <c>MainWindow.xaml</c> is needed.</summary>
/// <summary>One entry in the Actions tab's "Add action" type picker — pairs the raw
/// <see cref="ActionEntry.TypeId"/> discriminator with a human-friendly label to show instead.</summary>
public sealed record ActionTypeOption(string TypeId, string DisplayName);

/// <summary>One line of the "Run All Actions" summary — what an action did, in list order.</summary>
public sealed record ActionRunSummary(string DisplayName, string Outcome, bool HasFailures);

public partial class ActionsViewModel : ObservableObject
{
    private readonly JoinViewModel _joinViewModel;
    private readonly FilterViewModel _filterViewModel;
    private readonly ActionRegistry _actionRegistry;
    private readonly Dictionary<string, Func<IActionEditorViewModel>> _editorFactories;

    public ObservableCollection<IActionEditorViewModel> Items { get; } = [];

    /// <summary>Per-action results of the last "Run All Actions" pass, in list order.</summary>
    public ObservableCollection<ActionRunSummary> RunSummaries { get; } = [];

    public IReadOnlyList<ActionTypeOption> AvailableActionTypes { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveActionUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveActionDownCommand))]
    private IActionEditorViewModel? _selectedAction;

    [ObservableProperty]
    private string? _selectedActionTypeIdToAdd;

    [ObservableProperty]
    private string? _error;

    /// <summary>Headline result of the last "Run All Actions" pass (or the reason it couldn't
    /// start). <see cref="RunSummaries"/> carries the per-action detail.</summary>
    [ObservableProperty]
    private string _runAllSummary = string.Empty;

    /// <summary>True while "Run All Actions" is working through the list; the list can't be
    /// reordered meanwhile.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveActionUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveActionDownCommand))]
    private bool _isRunningAll;

    public ActionsViewModel(JoinViewModel joinViewModel, FilterViewModel filterViewModel, ActionRegistry actionRegistry)
    {
        _joinViewModel = joinViewModel;
        _filterViewModel = filterViewModel;
        _actionRegistry = actionRegistry;

        // Adding, removing or moving an action changes whether the selection can move.
        Items.CollectionChanged += (_, _) =>
        {
            MoveActionUpCommand.NotifyCanExecuteChanged();
            MoveActionDownCommand.NotifyCanExecuteChanged();
        };

        _editorFactories = new Dictionary<string, Func<IActionEditorViewModel>>
        {
            [EmailMergeAction.RegisteredTypeId] = () => new EmailActionViewModel(_filterViewModel, _actionRegistry),
            [SpreadsheetExportAction.RegisteredTypeId] = () =>
                new SpreadsheetExportActionViewModel(_filterViewModel, _actionRegistry),
        };

        AvailableActionTypes =
        [
            new ActionTypeOption(EmailMergeAction.RegisteredTypeId, "Email"),
            new ActionTypeOption(SpreadsheetExportAction.RegisteredTypeId, "Spreadsheet Export"),
        ];
        _selectedActionTypeIdToAdd = AvailableActionTypes.FirstOrDefault()?.TypeId;
    }

    [RelayCommand]
    private void AddAction()
    {
        if (SelectedActionTypeIdToAdd is null || !_editorFactories.TryGetValue(SelectedActionTypeIdToAdd, out var factory))
        {
            return;
        }

        var editor = factory();
        Items.Add(editor);
        SelectedAction = editor;
    }

    [RelayCommand]
    private void RemoveAction(IActionEditorViewModel? action)
    {
        action ??= SelectedAction;
        if (action is null)
        {
            return;
        }

        Items.Remove(action);
        if (ReferenceEquals(SelectedAction, action))
        {
            SelectedAction = Items.FirstOrDefault();
        }
    }

    /// <summary>Moves the selected action one place earlier. List order is the order "Run All
    /// Actions" runs them in, and the order they're saved in.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveActionUp))]
    private void MoveActionUp() => MoveSelectedAction(-1);

    private bool CanMoveActionUp() => !IsRunningAll && SelectedAction is not null && Items.IndexOf(SelectedAction) > 0;

    [RelayCommand(CanExecute = nameof(CanMoveActionDown))]
    private void MoveActionDown() => MoveSelectedAction(1);

    private bool CanMoveActionDown() =>
        !IsRunningAll && SelectedAction is not null && Items.IndexOf(SelectedAction) is var index && index >= 0 && index < Items.Count - 1;

    private void MoveSelectedAction(int offset)
    {
        var index = SelectedAction is null ? -1 : Items.IndexOf(SelectedAction);
        var target = index + offset;
        if (index < 0 || target < 0 || target >= Items.Count)
        {
            return;
        }

        Items.Move(index, target);
    }

    /// <summary>Runs the whole pipeline in one pass — join, filter, then every configured action
    /// in list order — which is PLAN.md's "Generate runs all configured actions against the
    /// current MergeResult in one pass, with a per-action summary".
    ///
    /// The join and filter stages are driven through the very same commands their own tabs use,
    /// so this can't diverge from what those tabs do; the join stage is skipped when there's
    /// nothing to join (see <see cref="JoinViewModel.RequiresJoin"/>). A failing stage stops the
    /// run — there'd be no rows to act on — but a failing *action* doesn't: each is reported in
    /// <see cref="RunSummaries"/> and the rest still run, the same rule that governs a failing
    /// row within one action.</summary>
    [RelayCommand]
    private async Task RunAll()
    {
        Error = null;
        RunAllSummary = string.Empty;
        RunSummaries.Clear();

        if (Items.Count == 0)
        {
            Error = "Add at least one action to run.";
            return;
        }

        if (_joinViewModel.RequiresJoin)
        {
            _joinViewModel.PreviewJoinCommand.Execute(null);
            if (_joinViewModel.Error is not null)
            {
                Error = $"Join failed: {_joinViewModel.Error}";
                return;
            }
        }

        // Applying a filter is optional: with nothing configured this returns every upstream row,
        // so a single-spreadsheet project can run its actions without visiting the Filter tab.
        var rows = _filterViewModel.GetRowsForActions();
        if (rows is null)
        {
            Error = _filterViewModel.Error is not null
                ? $"Filter failed: {_filterViewModel.Error}"
                : "There are no rows to run actions against — load a spreadsheet first.";
            return;
        }

        IsRunningAll = true;
        try
        {
            // A snapshot, so the list changing while an action is awaited (e.g. one being
            // removed) can't break the loop; the run covers the actions as they were at the start.
            var toRun = Items.ToList();
            var failedActions = 0;
            foreach (var item in toRun)
            {
                var result = await item.RunAsync(rows, CancellationToken.None);
                var outcome = $"{result.SucceededCount} succeeded, {result.Failures.Count} failed";
                if (result.HasFailures)
                {
                    failedActions++;
                    outcome += $" — {result.Failures[0].Message}";
                }

                RunSummaries.Add(new ActionRunSummary(item.DisplayName, outcome, result.HasFailures));
            }

            RunAllSummary = $"Ran {toRun.Count} action(s) over {rows.Rows.Count} row(s)"
                + (failedActions > 0 ? $" — {failedActions} reported failures" : ".");
        }
        finally
        {
            IsRunningAll = false;
        }
    }

    /// <summary>Captures every configured action as one <see cref="ActionEntry"/> each, in list
    /// order — an empty list (no actions added) round-trips fine, matching
    /// <see cref="Sheeter.Core.Projects.SheeterProject.Actions"/>'s already-a-list shape.</summary>
    public IReadOnlyList<ActionEntry> BuildActionEntries() => Items.Select(i => i.BuildEntry()).ToList();

    /// <summary>Rehydrates the Actions tab from a saved project's entries, in order. An entry
    /// whose <c>typeId</c> isn't registered with an editor (e.g. saved by a newer app version)
    /// is skipped rather than throwing, and surfaced as a non-fatal <see cref="Error"/> note —
    /// consistent with how <c>FilterViewModel</c>/<c>JoinViewModel</c> degrade on other
    /// unsupported saved-project shapes.</summary>
    public void LoadFrom(IReadOnlyList<ActionEntry> entries)
    {
        Items.Clear();
        Error = null;

        var unsupportedTypeIds = new List<string>();

        foreach (var entry in entries)
        {
            if (!_editorFactories.TryGetValue(entry.TypeId, out var factory))
            {
                unsupportedTypeIds.Add(entry.TypeId);
                continue;
            }

            var editor = factory();
            editor.LoadFrom(entry);
            Items.Add(editor);
        }

        SelectedAction = Items.FirstOrDefault();

        if (unsupportedTypeIds.Count > 0)
        {
            Error = $"Skipped action(s) with an unsupported type in this project: {string.Join(", ", unsupportedTypeIds)}";
        }
    }
}
