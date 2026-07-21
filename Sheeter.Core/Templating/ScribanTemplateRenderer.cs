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
        var groups = new Dictionary<string, ScriptObject>();
        foreach (var (key, value) in variables)
        {
            SetVariable(scriptObject, groups, key, value);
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

    /// <summary>
    /// Merged join columns are keyed as a single literal "SourceName.ColumnName" string (see
    /// JoinEngine), but Scriban parses a dot in <c>{{ SourceName.ColumnName }}</c> as nested
    /// member access, not a literal name. Splitting on the first dot and exposing each source as
    /// its own nested object lets templates reference merged fields exactly as they're shown in
    /// the UI's field pickers, instead of erroring on a nonexistent "SourceName" variable.
    /// </summary>
    private static void SetVariable(
        ScriptObject root, Dictionary<string, ScriptObject> groups, string key, object? value)
    {
        var dotIndex = key.IndexOf('.');
        if (dotIndex < 0)
        {
            root.SetValue(key, value, true);
            return;
        }

        var groupName = key[..dotIndex];
        var memberName = key[(dotIndex + 1)..];

        if (!groups.TryGetValue(groupName, out var group))
        {
            group = new ScriptObject();
            groups[groupName] = group;
            root.SetValue(groupName, group, true);
        }

        group.SetValue(memberName, value, true);
    }
}
