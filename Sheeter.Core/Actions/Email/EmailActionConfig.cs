namespace Sheeter.Core.Actions.Email;

/// <summary>
/// Persisted settings for <see cref="EmailMergeAction"/>. Subject/body are Scriban templates
/// rendered per row against the merged field values; <see cref="ToField"/> names the merged
/// column that holds each row's recipient address.
/// </summary>
public sealed class EmailActionConfig : ActionConfig
{
    public required string SubjectTemplate { get; init; }
    public required string BodyTemplate { get; init; }
    public required string ToField { get; init; }
    public required string FromAddress { get; init; }
    public string? FromName { get; init; }
    public required string OutputDirectory { get; init; }
}
