using System.Text.Json.Serialization;

namespace Sheeter.Core.Actions.Export;

/// <summary>
/// One column in a spreadsheet export, in output order. Either a merged field taken verbatim
/// (<see cref="Template"/> null, <see cref="Name"/> naming the merged column) or a calculated
/// column whose value is a Scriban template rendered per row (<see cref="Template"/> set, with
/// <see cref="Name"/> supplying only the header text). Keeping both kinds in one ordered list is
/// what lets a calculated column sit anywhere among the source columns rather than being bolted
/// on at the end.
/// </summary>
public sealed class ExportColumn
{
    /// <summary>Header text. For a source column this is also the merged field name to read.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Scriban template rendered per row, against the same field variables the email
    /// templates get (so <c>{{ Source.Field }}</c> works on joined columns). Null for a plain
    /// source column.</summary>
    public string? Template { get; init; }

    /// <summary>Write a calculated column's rendered text as text, without trying to recognise it
    /// as a number/date/bool. Matters for values like <c>007</c> or <c>1-2</c> that Excel would
    /// otherwise mangle into a number or a date. Ignored for source columns, whose values are
    /// already typed.</summary>
    public bool KeepAsText { get; init; }

    [JsonIgnore]
    public bool IsCalculated => Template is not null;

    public static ExportColumn Source(string name) => new() { Name = name };

    public static ExportColumn Calculated(string name, string template, bool keepAsText = false) =>
        new() { Name = name, Template = template, KeepAsText = keepAsText };
}
