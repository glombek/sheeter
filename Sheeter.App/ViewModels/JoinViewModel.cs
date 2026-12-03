using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Sheeter.App.Models;
using Sheeter.Core.Joining;
using Sheeter.Core.Model;
using Sheeter.Core.Projects;

namespace Sheeter.App.ViewModels;

/// <summary>
/// Phase 3 supports a single pairwise join between two loaded sources (or a straight pass-through
/// when only one source is loaded). Building a tree of chained joins in the UI is deferred —
/// <see cref="JoinNode"/>/<see cref="JoinSource"/> already support nesting whenever that lands.
/// </summary>
public partial class JoinViewModel : ObservableObject
{
    private readonly DataSourcesViewModel _dataSourcesViewModel;

    public ObservableCollection<DataSourceEntry> AvailableSources => _dataSourcesViewModel.Sources;

    /// <summary>Flat column-name lists for the key-field pickers, kept as the same collection
    /// instance for the lifetime of this view model and refreshed in place (<see cref="RefreshLeftColumns"/>/
    /// <see cref="RefreshRightColumns"/>) rather than rebound to a new <c>DataSource.Columns</c>
    /// instance every reload. Binding a ComboBox's ItemsSource straight to <c>LeftSource.DataSource.Columns</c>
    /// used to reset <see cref="LeftKeyField"/>/<see cref="RightKeyField"/> to <c>null</c> every time
    /// that source reloaded (e.g. "Replace..." on the Data Sources tab) — WPF's Selector clears
    /// SelectedValue whenever ItemsSource is swapped for a different collection instance, and that
    /// null flows straight back into this two-way-bound property. Refreshing in place here and
    /// explicitly restoring the field afterward (if the reloaded source still has a column with
    /// that name) fixes that without fighting WPF's binding timing.</summary>
    public ObservableCollection<string> LeftAvailableColumns { get; } = [];
    public ObservableCollection<string> RightAvailableColumns { get; } = [];

    public IReadOnlyList<JoinType> JoinTypes { get; } = Enum.GetValues<JoinType>();
    public IReadOnlyList<DuplicateKeyMode> DuplicateKeyModes { get; } = Enum.GetValues<DuplicateKeyMode>();

    /// <summary>The duplicate-key choices with a readable label and what each one does, so the
    /// one-to-many behaviour is a deliberate choice rather than an unexplained enum name.</summary>
    public IReadOnlyList<DuplicateKeyModeOption> DuplicateKeyModeOptions { get; } =
    [
        new(DuplicateKeyMode.RowMultiplication, "One row per match",
            "If a key appears more than once on the right, the left row is repeated once for each matching right row."),
        new(DuplicateKeyMode.FirstMatch, "First match only",
            "If a key appears more than once on the right, only the first matching right row is used; the others are ignored."),
        new(DuplicateKeyMode.Error, "Stop with an error",
            "If a key appears more than once on the right, the join stops and says how many keys are duplicated."),
    ];

    /// <summary>What the chosen duplicate-key behaviour does, shown under the picker.</summary>
    public string DuplicateKeyModeHelp =>
        DuplicateKeyModeOptions.FirstOrDefault(o => o.Mode == DuplicateKeyMode)?.Help ?? string.Empty;

    [ObservableProperty]
    private DataSourceEntry? _leftSource;

    [ObservableProperty]
    private DataSourceEntry? _rightSource;

    [ObservableProperty]
    private string? _leftKeyField;

    [ObservableProperty]
    private string? _rightKeyField;

    [ObservableProperty]
    private JoinType _joinType = JoinType.Inner;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DuplicateKeyModeHelp))]
    private DuplicateKeyMode _duplicateKeyMode = DuplicateKeyMode.RowMultiplication;

    [ObservableProperty]
    private JoinStats? _stats;

    [ObservableProperty]
    private DataTable? _previewTable;

    [ObservableProperty]
    private string? _error;

    public MergeResult? Result { get; private set; }

    /// <summary>Raised whenever what <see cref="GetEffectiveMergeResult"/> would return may have
    /// changed — a join run, or an upstream source reload. <c>FilterViewModel</c> chains off this
    /// rather than off <c>DataSourcesViewModel.SourceDataChanged</c> directly, so the stages
    /// always re-run in pipeline order (join first, then filter) instead of in whatever order two
    /// handlers on the same event happened to be subscribed.</summary>
    public event EventHandler? ResultChanged;

    public JoinViewModel(DataSourcesViewModel dataSourcesViewModel)
    {
        _dataSourcesViewModel = dataSourcesViewModel;
        _dataSourcesViewModel.SourceDataChanged += OnSourceDataChanged;
        RefreshRequiresJoin();
    }

    /// <summary>Keeps the join from silently showing a result computed from data that's no longer
    /// loaded (e.g. after "Replace…" on the Data Sources tab). An already-run, still-configured
    /// join re-runs against the new data; one that can no longer run has its stale result dropped
    /// and says so. Either way the downstream filter is told, via <see cref="ResultChanged"/>.</summary>
    private void OnSourceDataChanged(object? sender, EventArgs e)
    {
        RefreshRequiresJoin();

        // Both sides must still be rows in the current list: after a project is opened (or a
        // source removed) Left/RightSource can still reference a discarded entry that's holding
        // the *previous* project's loaded data, and re-running against that would be worse than
        // not re-running at all.
        var sourcesStillListed = LeftSource is not null && RightSource is not null
            && AvailableSources.Contains(LeftSource) && AvailableSources.Contains(RightSource);

        if (RequiresJoin && sourcesStillListed && BuildDefinition() is not null && Result is not null)
        {
            PreviewJoin(); // raises ResultChanged itself
            return;
        }

        if (Result is not null)
        {
            // The join can't be re-run, so its previous result no longer reflects what's loaded —
            // clear it rather than leaving a stale preview on the tab. That's worth saying out
            // loud only while a join is still needed at all: dropping to a single source makes
            // the join moot (the pass-through takes over), it doesn't make it misconfigured.
            Result = null;
            Stats = null;
            PreviewTable = null;

            if (RequiresJoin)
            {
                Error = "The data sources changed — re-select the join key fields and preview the join again.";
            }
        }

        ResultChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnLeftSourceChanged(DataSourceEntry? oldValue, DataSourceEntry? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnLeftSourceEntryPropertyChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnLeftSourceEntryPropertyChanged;
        }

        RefreshLeftColumns();
    }

    partial void OnRightSourceChanged(DataSourceEntry? oldValue, DataSourceEntry? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnRightSourceEntryPropertyChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnRightSourceEntryPropertyChanged;
        }

        RefreshRightColumns();
    }

    private void OnLeftSourceEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DataSourceEntry.DataSource))
        {
            RefreshLeftColumns();
        }
    }

    private void OnRightSourceEntryPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DataSourceEntry.DataSource))
        {
            RefreshRightColumns();
        }
    }

    private void RefreshLeftColumns()
    {
        var preserved = LeftKeyField;
        LeftAvailableColumns.Clear();
        foreach (var column in LeftSource?.DataSource?.Columns ?? [])
        {
            LeftAvailableColumns.Add(column.Name);
        }

        LeftKeyField = preserved is not null && LeftAvailableColumns.Contains(preserved) ? preserved : null;
    }

    private void RefreshRightColumns()
    {
        var preserved = RightKeyField;
        RightAvailableColumns.Clear();
        foreach (var column in RightSource?.DataSource?.Columns ?? [])
        {
            RightAvailableColumns.Add(column.Name);
        }

        RightKeyField = preserved is not null && RightAvailableColumns.Contains(preserved) ? preserved : null;
    }

    /// <summary>True when more than one source is loaded, so a join has to actually be run before
    /// the Filter stage has anything to work on — the single-source case passes straight through
    /// (see <see cref="GetEffectiveMergeResult"/>). Gates the Preview Join command and the whole
    /// Join tab's editor, and tells "Run All Actions" whether to run the join stage at all rather
    /// than firing it at one source and reporting a spurious "select two data sources" error.
    ///
    /// Backed by a field rather than computed on the fly because it gates a command's
    /// <c>CanExecute</c> and the tab's enabled state, and <see cref="AvailableSources"/> is a
    /// collection whose count changes raise nothing on this view model.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(JoinUnavailableMessage))]
    [NotifyCanExecuteChangedFor(nameof(PreviewJoinCommand))]
    private bool _requiresJoin;

    /// <summary>Why the join editor is disabled, or null when a join is actually available.
    /// Shown in place of the editor so a single-spreadsheet project is told it can skip straight
    /// on rather than left wondering why Preview Join does nothing.</summary>
    public string? JoinUnavailableMessage
    {
        get
        {
            if (RequiresJoin)
            {
                return null;
            }

            return LoadedSourceCount == 0
                ? "No spreadsheets are loaded yet — add one on the Data Sources tab."
                : "Only one spreadsheet is loaded, so there's nothing to join. Its rows pass "
                  + "straight through to the Filter and Actions tabs — add a second spreadsheet "
                  + "if you want to join.";
        }
    }

    private int LoadedSourceCount => AvailableSources.Count(s => s.DataSource is not null);

    private void RefreshRequiresJoin() => RequiresJoin = LoadedSourceCount > 1;

    /// <summary>The <see cref="MergeResult"/> the Filter tab should operate on: the last computed
    /// join result, or a direct pass-through of the single loaded source when there's only one.</summary>
    public MergeResult? GetEffectiveMergeResult()
    {
        var loaded = AvailableSources.Where(s => s.DataSource is not null).ToList();
        if (loaded.Count == 1)
        {
            var dataSource = loaded[0].DataSource!;
            return new MergeResult(dataSource.Columns, dataSource.Rows.Select(r => new MergedRow(r)).ToList());
        }

        return Result;
    }

    [RelayCommand(CanExecute = nameof(RequiresJoin))]
    private void PreviewJoin()
    {
        ExecuteJoin();
        ResultChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ExecuteJoin()
    {
        Error = null;
        Result = null;
        Stats = null;
        PreviewTable = null;

        if (LeftSource?.DataSource is null || RightSource?.DataSource is null)
        {
            Error = "Select two loaded data sources to join.";
            return;
        }

        if (string.IsNullOrWhiteSpace(LeftKeyField) || string.IsNullOrWhiteSpace(RightKeyField))
        {
            Error = "Select a join key field on both sides.";
            return;
        }

        var node = new JoinNode
        {
            Left = JoinSource.From(LeftSource.DataSource),
            Right = JoinSource.From(RightSource.DataSource),
            LeftKeyField = $"{LeftSource.DataSource.Name}.{LeftKeyField}",
            RightKeyField = $"{RightSource.DataSource.Name}.{RightKeyField}",
            JoinType = JoinType,
            DuplicateKeyMode = DuplicateKeyMode,
        };

        try
        {
            var execution = JoinEngine.Execute(node);
            Result = execution.Result;
            Stats = execution.Stats;
            PreviewTable = DataTableConverter.Build(
                execution.Result.Columns,
                execution.Result.Rows.Count,
                (i, field) => execution.Result.Rows[i][field]);
        }
        catch (JoinException ex)
        {
            Error = ex.Message;
        }
    }

    /// <summary>Captures the current pairwise join configuration, or <c>null</c> when there's
    /// nothing to save (fewer than two sources selected — the single-source passthrough case).</summary>
    public JoinNodeDefinition? BuildDefinition()
    {
        if (LeftSource?.DataSource is null || RightSource?.DataSource is null
            || string.IsNullOrWhiteSpace(LeftKeyField) || string.IsNullOrWhiteSpace(RightKeyField))
        {
            return null;
        }

        return new JoinNodeDefinition
        {
            Left = new DataSourceRefJoinSourceDefinition { SourceName = LeftSource.DataSource.Name },
            Right = new DataSourceRefJoinSourceDefinition { SourceName = RightSource.DataSource.Name },
            LeftKeyField = $"{LeftSource.DataSource.Name}.{LeftKeyField}",
            RightKeyField = $"{RightSource.DataSource.Name}.{RightKeyField}",
            JoinType = JoinType,
            DuplicateKeyMode = DuplicateKeyMode,
        };
    }

    /// <summary>Rehydrates the Join tab from a saved project and immediately re-runs the join so
    /// downstream tabs (Filter) see the result without a manual "Preview" click.</summary>
    public void LoadFrom(JoinNodeDefinition? definition)
    {
        if (definition is null)
        {
            return;
        }

        if (definition.Left is not DataSourceRefJoinSourceDefinition left
            || definition.Right is not DataSourceRefJoinSourceDefinition right)
        {
            Error = "Nested joins aren't supported by this version of the Join tab yet — only the top-level pairwise join can be loaded.";
            return;
        }

        LeftSource = AvailableSources.FirstOrDefault(s => s.Name == left.SourceName);
        RightSource = AvailableSources.FirstOrDefault(s => s.Name == right.SourceName);
        LeftKeyField = StripSourcePrefix(definition.LeftKeyField, left.SourceName);
        RightKeyField = StripSourcePrefix(definition.RightKeyField, right.SourceName);
        JoinType = definition.JoinType;
        DuplicateKeyMode = definition.DuplicateKeyMode;

        PreviewJoin();
    }

    private static string StripSourcePrefix(string qualifiedField, string sourceName)
    {
        var prefix = $"{sourceName}.";
        return qualifiedField.StartsWith(prefix, StringComparison.Ordinal)
            ? qualifiedField[prefix.Length..]
            : qualifiedField;
    }
}

/// <summary>One choice in the Join tab's duplicate-key picker.</summary>
public sealed record DuplicateKeyModeOption(DuplicateKeyMode Mode, string Label, string Help);
