using Sheeter.Core.Model;

namespace Sheeter.App.Models;

/// <summary>One choice in a column's type picker in the Data Sources preview's header, with the
/// text it's shown as: the inferred type is labelled "(inferred)", and marked "⚠" when the column
/// has mixed values.</summary>
public sealed record ColumnTypeOption(ColumnType Type, string DisplayText, bool IsInferred);
