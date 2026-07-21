namespace Sheeter.Core.Templating;

/// <summary>
/// Turns a template string and a set of row/field values into rendered text. Shared by every
/// action that needs templated output (email subject/body, webhook JSON payload, export
/// filename patterns) rather than owned by any single action type.
/// </summary>
public interface ITemplateRenderer
{
    /// <exception cref="TemplateException">The template failed to parse or render.</exception>
    string Render(string template, IReadOnlyDictionary<string, object?> variables);
}
