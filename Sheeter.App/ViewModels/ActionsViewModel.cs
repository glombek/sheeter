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

public partial class ActionsViewModel : ObservableObject
{
    private readonly FilterViewModel _filterViewModel;
    private readonly ActionRegistry _actionRegistry;
    private readonly Dictionary<string, Func<IActionEditorViewModel>> _editorFactories;

    public ObservableCollection<IActionEditorViewModel> Items { get; } = [];

    public IReadOnlyList<ActionTypeOption> AvailableActionTypes { get; }

    [ObservableProperty]
    private IActionEditorViewModel? _selectedAction;

    [ObservableProperty]
    private string? _selectedActionTypeIdToAdd;

    [ObservableProperty]
    private string? _error;

    public ActionsViewModel(FilterViewModel filterViewModel, ActionRegistry actionRegistry)
    {
        _filterViewModel = filterViewModel;
        _actionRegistry = actionRegistry;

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
