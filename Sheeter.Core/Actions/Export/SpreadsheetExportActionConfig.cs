namespace Sheeter.Core.Actions.Export;

/// <summary>
/// Persisted settings for <see cref="SpreadsheetExportAction"/>: which merged columns to write,
/// in which order, and where to write them. Every member is optional with a default so a saved
/// project written before any one of them existed still deserializes.
/// </summary>
public sealed class SpreadsheetExportActionConfig : ActionConfig
{
    /// <summary>Destination <c>.xlsx</c> path, as a Scriban template rendered once per run (the
    /// same renderer the email subject/body templates use — see <c>ITemplateRenderer</c>). This
    /// is a batch action, so there's no row to render against; the available variables are the
    /// export-scope ones listed in <see cref="SpreadsheetExportAction.BuildFileNameVariables"/>
    /// plus Scriban's own built-ins, e.g.
    /// <c>merged-{{ Today | date.to_string '%Y-%m-%d' }}.xlsx</c>. A plain path with no
    /// <c>{{ }}</c> in it renders to itself, so pre-templating configs keep working unchanged.
    /// A relative path is resolved against <see cref="ActionRunContext.OutputDirectory"/>.</summary>
    public string OutputFilePath { get; init; } = string.Empty;

    /// <summary>Worksheet name to write into. Sanitized to Excel's rules at write time.</summary>
    public string SheetName { get; init; } = "Sheet1";

    /// <summary>Columns to export, in output order — each either a merged field or a Scriban
    /// calculated column (see <see cref="ExportColumn"/>). Empty means "every column in the
    /// <c>MergeResult</c>, in its own order", which is also what a project saved before column
    /// selection existed deserializes to.</summary>
    public IReadOnlyList<ExportColumn> Columns { get; init; } = [];

    /// <summary>Whether to write the column names as a first row.</summary>
    public bool IncludeHeaderRow { get; init; } = true;
}
