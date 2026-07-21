using Markdig;

namespace Sheeter.Core.Templating;

/// <summary>
/// Converts Markdown to HTML after Scriban has already substituted its variables — lets an
/// action's body template be authored in Markdown while the actual output (e.g. an email's
/// HtmlBody) stays HTML either way.
/// </summary>
public static class MarkdownRenderer
{
    public static string ToHtml(string markdown) => Markdown.ToHtml(markdown);
}
