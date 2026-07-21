namespace Sheeter.Core.Actions.Email;

/// <summary>How <see cref="EmailActionConfig.BodyTemplate"/> is authored, before Scriban rendering.
/// Either way, the final message body sent to MimeKit is HTML.</summary>
public enum EmailBodyFormat
{
    Html,
    Markdown,
}
