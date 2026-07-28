using Sheeter.Core.Actions;

namespace Sheeter.App.ViewModels;

/// <summary>What the Actions tab needs from any per-action-type editor view model (currently only
/// <see cref="EmailActionViewModel"/>) to list, add, remove, save, and load it generically —
/// new action types (Webhook/Export, Phases 6/7) plug into the tab by implementing this rather
/// than the tab being rewritten per type.</summary>
public interface IActionEditorViewModel
{
    /// <summary>Shown in the Actions tab's list of configured actions.</summary>
    string DisplayName { get; }

    /// <summary>Captures this editor's current state as one <see cref="ActionEntry"/> for saving
    /// into a project.</summary>
    ActionEntry BuildEntry();

    /// <summary>Rehydrates this editor's state from a saved project's entry — the caller has
    /// already matched the entry to this editor by <see cref="ActionEntry.TypeId"/>.</summary>
    void LoadFrom(ActionEntry entry);
}
