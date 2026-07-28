using System.Collections.ObjectModel;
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

    public IReadOnlyList<JoinType> JoinTypes { get; } = Enum.GetValues<JoinType>();
    public IReadOnlyList<DuplicateKeyMode> DuplicateKeyModes { get; } = Enum.GetValues<DuplicateKeyMode>();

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
    private DuplicateKeyMode _duplicateKeyMode = DuplicateKeyMode.RowMultiplication;

    [ObservableProperty]
    private JoinStats? _stats;

    [ObservableProperty]
    private DataTable? _previewTable;

    [ObservableProperty]
    private string? _error;

    public MergeResult? Result { get; private set; }

    public JoinViewModel(DataSourcesViewModel dataSourcesViewModel)
    {
        _dataSourcesViewModel = dataSourcesViewModel;
    }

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

    [RelayCommand]
    private void PreviewJoin()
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

        LeftSource = AvailableSources.FirstOrDefault(s => s.DataSource?.Name == left.SourceName);
        RightSource = AvailableSources.FirstOrDefault(s => s.DataSource?.Name == right.SourceName);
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
