using ClosedXML.Excel;
using Sheeter.Core.Model;
using Sheeter.Core.Templating;

namespace Sheeter.Core.Actions.Export;

/// <summary>
/// Writes the merged+filtered <see cref="MergeResult"/> to a new <c>.xlsx</c> via ClosedXML.
/// A <see cref="ActionScope.Batch"/> action — it runs once against the whole result set rather
/// than per row — but a single unwritable row is still recorded as a failure and skipped rather
/// than aborting the export.
/// </summary>
public sealed class SpreadsheetExportAction : IMergeAction
{
    public const string RegisteredTypeId = "export.xlsx";

    /// <summary>Excel rejects these characters in a sheet name outright, and caps it at 31 characters.</summary>
    private static readonly char[] InvalidSheetNameChars = { '[', ']', '*', '?', '/', '\\', ':' };

    /// <summary>Column auto-sizing scans cell contents, so cap how many rows it looks at — a
    /// 100k-row export shouldn't pay a second pass over every cell just for column widths.</summary>
    private const int AutoSizeSampleRows = 200;

    private readonly SpreadsheetExportActionConfig _config;

    public SpreadsheetExportAction(SpreadsheetExportActionConfig config)
    {
        _config = config;
    }

    public string TypeId => RegisteredTypeId;
    public ActionScope Scope => ActionScope.Batch;

    /// <summary>The merged fields this export reads verbatim. Calculated columns reference fields
    /// from inside a Scriban template, which isn't statically inspected, so they contribute
    /// nothing here.</summary>
    public IReadOnlyList<string> GetReferencedFields() =>
        _config.Columns.Where(c => !c.IsCalculated).Select(c => c.Name).ToList();

    public Task<ActionRunResult> RunAsync(MergeResult rows, ActionRunContext ctx, CancellationToken ct)
    {
        var failures = new List<ActionRowFailure>();

        if (string.IsNullOrWhiteSpace(_config.OutputFilePath))
        {
            return Task.FromResult(Failed(failures, "No output file path is configured for the spreadsheet export."));
        }

        // Render the filename template before doing any work, so a bad template fails the run
        // immediately rather than after building a whole workbook that can't be saved anywhere.
        string outputPath;
        try
        {
            outputPath = ResolveOutputPath(rows, ctx);
        }
        catch (TemplateException ex)
        {
            return Task.FromResult(Failed(failures, $"Output file name template failed: {ex.Message}"));
        }

        var columns = ResolveColumns(rows, failures);
        if (columns.Count == 0)
        {
            return Task.FromResult(Failed(failures, "No columns to export."));
        }

        // A calculated column that doesn't even parse would otherwise fail identically on every
        // single row — report it once, up front, instead of N times in the run summary.
        var templateErrors = ValidateCalculatedColumns(columns);
        if (templateErrors.Count > 0)
        {
            return Task.FromResult(Failed(failures, string.Join(" ", templateErrors)));
        }

        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add(SanitizeSheetName(_config.SheetName));

        var outputRow = 1;
        if (_config.IncludeHeaderRow)
        {
            for (var c = 0; c < columns.Count; c++)
            {
                // Written as a literal string: merged column names are qualified as
                // "Source.Column" and may start with characters Excel would otherwise read as
                // the beginning of a formula.
                worksheet.Cell(outputRow, c + 1).SetValue(columns[c].Header);
            }

            worksheet.Row(outputRow).Style.Font.Bold = true;
            worksheet.SheetView.FreezeRows(1);
            outputRow++;
        }

        var succeeded = 0;
        for (var i = 0; i < rows.Rows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = rows.Rows[i];

            try
            {
                // Materialize the whole row before writing any of it, so a calculated column that
                // throws halfway along can't leave a half-filled row behind in the sheet.
                var values = new object?[columns.Count];
                for (var c = 0; c < columns.Count; c++)
                {
                    values[c] = ResolveValue(columns[c], row, ctx);
                }

                for (var c = 0; c < columns.Count; c++)
                {
                    WriteCell(worksheet.Cell(outputRow, c + 1), values[c]);
                }

                outputRow++;
                succeeded++;
            }
            catch (Exception ex)
            {
                // outputRow deliberately stays put, so a skipped row doesn't punch a blank gap
                // into the exported sheet.
                failures.Add(new ActionRowFailure { RowIndex = i, Message = ex.Message });
            }
        }

        try
        {
            AutoSizeColumns(worksheet, outputRow - 1);

            var directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            workbook.SaveAs(outputPath);
        }
        catch (Exception ex)
        {
            // Nothing reached disk, so no row actually succeeded however many rendered cleanly.
            return Task.FromResult(Failed(failures, $"Failed to write the spreadsheet: {ex.Message}"));
        }

        return Task.FromResult(new ActionRunResult
        {
            ActionTypeId = TypeId,
            SucceededCount = succeeded,
            Failures = failures,
        });
    }

    /// <summary>One output column resolved against the live schema: either a merged field to read
    /// by <paramref name="SourceField"/>, or a calculated column to render per row.</summary>
    private sealed record ResolvedColumn(string Header, string? SourceField, ExportColumn? Calculated);

    /// <summary>Configured columns in their configured order, or the whole merged schema when
    /// none are configured. A configured source column that's no longer in the schema (e.g. the
    /// join changed since the project was saved) is surfaced as a batch-level failure and
    /// skipped, never silently dropped. Calculated columns need no schema entry — whatever fields
    /// their template references are resolved per row by the template renderer.</summary>
    private IReadOnlyList<ResolvedColumn> ResolveColumns(MergeResult rows, List<ActionRowFailure> failures)
    {
        if (_config.Columns.Count == 0)
        {
            return rows.Columns.Select(c => new ResolvedColumn(c.Name, c.Name, null)).ToList();
        }

        var byName = rows.Columns.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        var resolved = new List<ResolvedColumn>(_config.Columns.Count);

        foreach (var column in _config.Columns)
        {
            if (column.IsCalculated)
            {
                resolved.Add(new ResolvedColumn(column.Name, null, column));
            }
            else if (byName.TryGetValue(column.Name, out var schemaColumn))
            {
                resolved.Add(new ResolvedColumn(schemaColumn.Name, schemaColumn.Name, null));
            }
            else
            {
                failures.Add(new ActionRowFailure
                {
                    RowIndex = null,
                    Message = $"Column '{column.Name}' is not in the current merged schema and was skipped.",
                });
            }
        }

        return resolved;
    }

    /// <summary>Reports every calculated column whose template can't even be parsed, so the run
    /// fails once up front rather than once per row.</summary>
    private static IReadOnlyList<string> ValidateCalculatedColumns(IReadOnlyList<ResolvedColumn> columns)
    {
        var errors = new List<string>();

        foreach (var column in columns)
        {
            if (column.Calculated is null)
            {
                continue;
            }

            var validation = TemplateValidator.Validate(column.Calculated.Template!);
            if (!validation.IsValid)
            {
                errors.Add(
                    $"Calculated column '{column.Header}' has an invalid template: {string.Join("; ", validation.Errors)}");
            }
        }

        return errors;
    }

    /// <summary>The value to write for one column of one row: the merged field verbatim, or the
    /// calculated column's rendered template. A rendered value is text by definition, so unless
    /// the column opts out it's run back through <see cref="TextValueParser"/> — otherwise
    /// <c>{{ Qty * Price }}</c> would land in the sheet as a string Excel can't sum.</summary>
    private static object? ResolveValue(ResolvedColumn column, MergedRow row, ActionRunContext ctx)
    {
        if (column.Calculated is null)
        {
            return row[column.SourceField!];
        }

        var rendered = ctx.TemplateRenderer.Render(column.Calculated.Template!, row.Fields);
        return column.Calculated.KeepAsText ? rendered : TextValueParser.Parse(rendered);
    }

    /// <summary>Renders <see cref="SpreadsheetExportActionConfig.OutputFilePath"/> as a Scriban
    /// template and anchors the result to the run context's output directory if it's relative.</summary>
    /// <exception cref="TemplateException">The filename template failed to parse or render.</exception>
    private string ResolveOutputPath(MergeResult rows, ActionRunContext ctx)
    {
        var path = RenderOutputPath(_config.OutputFilePath, rows, ctx.TemplateRenderer);
        return Path.IsPathRooted(path) ? path : Path.Combine(ctx.OutputDirectory, path);
    }

    /// <summary>Renders an output-path template into a concrete path: the file-name segment is
    /// sanitized (a rendered timestamp can easily contain a <c>:</c>) and given an <c>.xlsx</c>
    /// extension when it lacks one. Public so the config UI can show the user exactly the name
    /// their template will produce, without duplicating any of these rules.</summary>
    /// <exception cref="TemplateException">The template failed to parse, render, or produced no name.</exception>
    public static string RenderOutputPath(string template, MergeResult rows, ITemplateRenderer renderer)
    {
        var rendered = renderer.Render(template, BuildFileNameVariables(rows)).Trim();
        if (string.IsNullOrWhiteSpace(rendered))
        {
            throw new TemplateException("The output file name template rendered to an empty path.");
        }

        var directory = Path.GetDirectoryName(rendered);
        var fileName = EnsureXlsxExtension(SanitizeFileName(Path.GetFileName(rendered)));

        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }

    /// <summary>Variables the output-file-name template is rendered against. A batch action has
    /// no single row to draw from, so these are export-scope values rather than merged fields —
    /// e.g. <c>{{ Today | date.to_string '%Y-%m-%d' }}</c> to date-stamp a filename. Scriban's
    /// own built-ins (including <c>date.now</c>) remain available on top of these.</summary>
    public static IReadOnlyDictionary<string, object?> BuildFileNameVariables(MergeResult rows)
    {
        var now = DateTime.Now;
        return new Dictionary<string, object?>
        {
            ["Now"] = now,
            ["Today"] = now.Date,
            ["RowCount"] = rows.Rows.Count,
        };
    }

    private static string SanitizeFileName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(name.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(sanitized) ? "export" : sanitized;
    }

    /// <summary>Tests for the literal extension rather than "has any extension" on purpose: a
    /// template like <c>merged-{{ Today | date.to_string '%Y.%m.%d' }}</c> renders dots into the
    /// name, and <c>Path.GetExtension</c> would happily call <c>.18</c> the extension.</summary>
    private static string EnsureXlsxExtension(string fileName) =>
        fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
        || fileName.EndsWith(".xlsm", StringComparison.OrdinalIgnoreCase)
            ? fileName
            : fileName + ".xlsx";

    /// <summary>Writes a merged field value as a typed Excel cell — numbers, dates and booleans
    /// stay typed rather than being flattened to text — giving dates an explicit format so they
    /// don't land in the sheet as raw serial numbers.</summary>
    private static void WriteCell(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null:
                cell.Clear(XLClearOptions.Contents);
                break;
            case string s:
                cell.SetValue(s);
                break;
            case bool b:
                cell.SetValue(b);
                break;
            case DateTime dt:
                cell.SetValue(dt);
                cell.Style.DateFormat.Format = dt.TimeOfDay == TimeSpan.Zero ? "yyyy-mm-dd" : "yyyy-mm-dd hh:mm:ss";
                break;
            case TimeSpan ts:
                cell.SetValue(ts);
                break;
            case sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal:
                cell.SetValue(Convert.ToDouble(value));
                break;
            default:
                cell.SetValue(value.ToString());
                break;
        }
    }

    private static void AutoSizeColumns(IXLWorksheet worksheet, int lastRow)
    {
        if (lastRow < 1)
        {
            return;
        }

        worksheet.Columns().AdjustToContents(1, Math.Min(lastRow, AutoSizeSampleRows));
    }

    private static string SanitizeSheetName(string name)
    {
        var sanitized = new string((name ?? string.Empty)
                .Select(c => InvalidSheetNameChars.Contains(c) ? '_' : c)
                .ToArray())
            .Trim();

        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return "Sheet1";
        }

        return sanitized.Length > 31 ? sanitized[..31] : sanitized;
    }

    private ActionRunResult Failed(List<ActionRowFailure> failures, string message)
    {
        failures.Add(new ActionRowFailure { RowIndex = null, Message = message });
        return new ActionRunResult
        {
            ActionTypeId = TypeId,
            SucceededCount = 0,
            Failures = failures,
        };
    }
}
