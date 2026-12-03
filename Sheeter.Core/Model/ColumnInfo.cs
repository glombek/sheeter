using System.Diagnostics.CodeAnalysis;

namespace Sheeter.Core.Model;

public sealed class ColumnInfo
{
    public required string Name { get; init; }
    public required ColumnType Type { get; set; }

    /// <summary>True when the column holds more than one kind of value (e.g. numbers and text),
    /// so its inferred type fell back to <see cref="ColumnType.String"/> and is worth checking.</summary>
    public bool HasMixedValues { get; init; }

    public ColumnInfo()
    {
    }

    [SetsRequiredMembers]
    public ColumnInfo(string name, ColumnType type)
    {
        Name = name;
        Type = type;
    }
}
