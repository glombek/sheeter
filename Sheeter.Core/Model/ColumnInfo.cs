using System.Diagnostics.CodeAnalysis;

namespace Sheeter.Core.Model;

public sealed class ColumnInfo
{
    public required string Name { get; init; }
    public required ColumnType Type { get; set; }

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
