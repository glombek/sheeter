using Sheeter.Core.Actions;
using Sheeter.Core.Model;

namespace Sheeter.App.ViewModels;

/// <summary>What the Actions tab needs from any per-action-type editor view model
/// (<see cref="EmailActionViewModel"/>, <see cref="SpreadsheetExportActionViewModel"/>) to list,
/// add, remove, save, load and run it generically — new action types (Webhook, Phase 6) plug into
/// the tab by implementing this rather than the tab being rewritten per type.</summary>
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

    /// <summary>Runs this action against the given rows, updating the editor's own summary/error
    /// display as a side effect. The editor owns this rather than the tab because only it knows
    /// how to validate its own config and build its own <see cref="ActionRunContext"/>.
    ///
    /// A config that fails validation comes back as an <see cref="ActionRunResult"/> carrying a
    /// batch-level failure, never as an exception — one misconfigured action must not abort a
    /// "Run All Actions" pass over the others, exactly as one bad row doesn't abort a batch.</summary>
    Task<ActionRunResult> RunAsync(MergeResult rows, CancellationToken ct);
}
