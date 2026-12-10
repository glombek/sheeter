using CommunityToolkit.Mvvm.ComponentModel;
using Sheeter.Core.Model;

namespace Sheeter.App.Models;

/// <summary>One column's type picker in the Data Sources preview's header: its inferred type, and
/// the type the user wants it treated as.</summary>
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
        Options = Enum.GetValues<ColumnType>()
            .Select(t => new ColumnTypeOption(t, LabelFor(t, inferredType, hasMixedValues), t == inferredType))
            .ToList();
    }

    /// <summary>Warning sign shown on the inferred type of a column with mixed values.</summary>
    public const string WarningSign = "\u26A0";

    /// <summary>The type picker's choices, in <see cref="ColumnType"/> order, e.g. "Number",
    /// "String (inferred)", or "⚠ String (inferred)" when the column has mixed values.</summary>
    public IReadOnlyList<ColumnTypeOption> Options { get; }

    private static string LabelFor(ColumnType type, ColumnType inferredType, bool hasMixedValues)
    {
        if (type != inferredType)
        {
            return type.ToString();
        }

        return hasMixedValues ? $"{WarningSign} {type} (inferred)" : $"{type} (inferred)";
    }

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
    [NotifyPropertyChangedFor(nameof(SelectedOption))]
    private ColumnType _type;

    /// <summary>The option for the chosen <see cref="Type"/>, which the picker shows as its value,
    /// or null if <see cref="Type"/> isn't one of the defined types.</summary>
    public ColumnTypeOption? SelectedOption
    {
        get => Options.FirstOrDefault(o => o.Type == Type);
        set
        {
            if (value is not null)
            {
                Type = value.Type;
            }
        }
    }

    public bool IsOverridden => Type != InferredType;

    partial void OnTypeChanged(ColumnType value) => _onTypeChanged(this);
}
