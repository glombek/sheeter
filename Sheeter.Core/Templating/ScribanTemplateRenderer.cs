using Scriban;
using Scriban.Runtime;

namespace Sheeter.Core.Templating;

/// <summary>
/// Renders Scriban templates against row data. Templates are user-authored, saved to disk, and
/// reused across projects, so only the supplied scalar field values are exposed to the template
/// (via a plain <see cref="ScriptObject"/>) — no arbitrary .NET objects are imported, which keeps
/// Scriban's default sandboxing (no reflection into arbitrary member/method access) intact.
/// </summary>
public sealed class ScribanTemplateRenderer : ITemplateRenderer
{
    public string Render(string template, IReadOnlyDictionary<string, object?> variables)
    {
        var parsed = Template.Parse(template);
        if (parsed.HasErrors)
        {
            throw new TemplateException(
                $"Template failed to parse: {string.Join("; ", parsed.Messages.Select(m => m.ToString()))}");
        }

        var scriptObject = new ScriptObject();
        foreach (var (key, value) in variables)
        {
            scriptObject.SetValue(key, value, true);
        }

        var context = new TemplateContext { MemberRenamer = member => member.Name };
        context.PushGlobal(scriptObject);

        try
        {
            return parsed.Render(context);
        }
        catch (Exception ex) when (ex is not TemplateException)
        {
            throw new TemplateException($"Template failed to render: {ex.Message}");
        }
    }
}
