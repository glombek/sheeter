using Scriban;

namespace Sheeter.Core.Templating;

public sealed record TemplateValidationResult(bool IsValid, IReadOnlyList<string> Errors);

/// <summary>Parses a template without rendering it, for surfacing syntax errors as the user types.</summary>
public static class TemplateValidator
{
    public static TemplateValidationResult Validate(string template)
    {
        var parsed = Template.Parse(template);
        return parsed.HasErrors
            ? new TemplateValidationResult(false, parsed.Messages.Select(m => m.ToString()).ToList())
            : new TemplateValidationResult(true, []);
    }
}
