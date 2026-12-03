using CommunityToolkit.Mvvm.ComponentModel;
using Sheeter.Core.Model;

namespace Sheeter.App.Models;

/// <summary>One column on the Data Sources tab's "Column types" list: its inferred type, and the
/// type the user wants it treated as.</summary>
public partial class ColumnTypeEntry : ObservableObject
{
    private readonly Action<ColumnTypeEntry> _onTypeChanged;

    public ColumnTypeEntry(string name, ColumnType inferredType, ColumnType type, bool hasMixedValues, Action<ColumnTypeEntry> onTypeChanged)
    {
        Name = name;
        InferredType = inferredType;
        _type = type;
        HasMixedValues = hasMixedValues;
        _onTypeChanged = onTypeChanged;
    }

    private static readonly IReadOnlyList<ColumnType> Types = Enum.GetValues<ColumnType>();

    /// <summary>The type picker's choices (an instance property, so a plain binding path finds it).</summary>
    public IReadOnlyList<ColumnType> AllTypes => Types;

    public string Name { get; }

    public ColumnType InferredType { get; }

    /// <summary>Mixed values (e.g. numbers and "n/a") make inference fall back to text, so these
    /// are the columns worth checking.</summary>
    public bool HasMixedValues { get; }

    public string? MixedValuesNote => HasMixedValues
        ? "This column has more than one kind of value (e.g. numbers and text), so it was read as text. Check its type."
        : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverridden))]
    private ColumnType _type;

    public bool IsOverridden => Type != InferredType;

    partial void OnTypeChanged(ColumnType value) => _onTypeChanged(this);
}
