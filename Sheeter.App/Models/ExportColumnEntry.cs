using CommunityToolkit.Mvvm.ComponentModel;
using Sheeter.Core.Actions.Export;
using Sheeter.Core.Templating;

namespace Sheeter.App.Models;

/// <summary>One row of the Spreadsheet Export editor's column list — either a merged field or a
/// Scriban calculated column, mirroring <see cref="ExportColumn"/> one-to-one. Which kind it is
/// is fixed when it's created (a source column can't become a formula, or its name would stop
/// resolving to a field), so <see cref="IsCalculated"/> needs no change notification. The list's
/// own order is the export order, so this carries no index of its own.</summary>
public partial class ExportColumnEntry : ObservableObject
{
    /// <summary>True for a Scriban formula column, false for a merged field taken verbatim.</summary>
    public bool IsCalculated { get; }

    /// <summary>Convenience inverse of <see cref="IsCalculated"/>, so the view can bind
    /// "read-only unless this is a formula" without needing a negating converter.</summary>
    public bool IsSourceColumn => !IsCalculated;

    /// <summary>Header text. For a source column this is also the merged field name to read, and
    /// so isn't editable in the UI.</summary>
    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Scriban template for a calculated column; empty for a source column.</summary>
    [ObservableProperty]
    private string _template;

    [ObservableProperty]
    private bool _keepAsText;

    /// <summary>Syntax error in <see cref="Template"/>, refreshed as it's typed, or null when it
    /// parses. Surfaced in the grid so a broken formula is caught before a run rather than as a
    /// batch failure afterwards.</summary>
    [ObservableProperty]
    private string? _templateError;

    private ExportColumnEntry(bool isCalculated, string name, bool isSelected, string template, bool keepAsText)
    {
        IsCalculated = isCalculated;
        _name = name;
        _isSelected = isSelected;
        _template = template;
        _keepAsText = keepAsText;

        if (isCalculated)
        {
            ValidateTemplate(template);
        }
    }

    public static ExportColumnEntry ForSource(string name, bool isSelected) =>
        new(isCalculated: false, name, isSelected, template: string.Empty, keepAsText: false);

    public static ExportColumnEntry ForCalculated(string name, string template, bool keepAsText, bool isSelected = true) =>
        new(isCalculated: true, name, isSelected, template, keepAsText);

    public static ExportColumnEntry FromConfig(ExportColumn column, bool isSelected) =>
        column.IsCalculated
            ? ForCalculated(column.Name, column.Template!, column.KeepAsText, isSelected)
            : ForSource(column.Name, isSelected);

    public ExportColumn ToConfigColumn() =>
        IsCalculated ? ExportColumn.Calculated(Name, Template, KeepAsText) : ExportColumn.Source(Name);

    partial void OnTemplateChanged(string value)
    {
        if (IsCalculated)
        {
            ValidateTemplate(value);
        }
    }

    private void ValidateTemplate(string template)
    {
        var validation = TemplateValidator.Validate(template);
        TemplateError = validation.IsValid ? null : string.Join("; ", validation.Errors);
    }
}
