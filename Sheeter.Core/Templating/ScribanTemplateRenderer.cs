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
            root.SetValue(NormalizeIdentifier(key), value, true);
            return;
        }

        var groupName = NormalizeIdentifier(key[..dotIndex]);
        var memberName = NormalizeIdentifier(key[(dotIndex + 1)..]);

        if (!groups.TryGetValue(groupName, out var group))
        {
            group = new ScriptObject();
            groups[groupName] = group;
            root.SetValue(groupName, group, true);
        }

        group.SetValue(memberName, value, true);
    }

    /// <summary>
    /// How a template refers to a field: the same normalization <see cref="Render"/> applies
    /// when it exposes the field, so <c>"Customers.First Name"</c> becomes
    /// <c>Customers.First_Name</c>. Use this wherever a field name is written into a template
    /// for the user (e.g. an "insert field" button) so the inserted reference actually resolves.
    /// </summary>
    public static string ToTemplateReference(string fieldName)
    {
        var dotIndex = fieldName.IndexOf('.');
        return dotIndex < 0
            ? NormalizeIdentifier(fieldName)
            : $"{NormalizeIdentifier(fieldName[..dotIndex])}.{NormalizeIdentifier(fieldName[(dotIndex + 1)..])}";
    }

    /// <summary>
    /// Column names come from spreadsheet headers and can contain spaces or other characters
    /// that aren't valid in a bare Scriban reference (<c>{{ Customer Name }}</c> fails to parse).
    /// Non-identifier characters are replaced with underscores so every field is reachable as a
    /// plain <c>{{ Field_Name }}</c> without requiring indexer syntax.
    /// </summary>
    private static string NormalizeIdentifier(string name)
    {
        var chars = new char[name.Length];
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            chars[i] = char.IsLetterOrDigit(c) || c == '_' ? c : '_';
        }

        var normalized = new string(chars);
        return normalized.Length > 0 && char.IsDigit(normalized[0]) ? "_" + normalized : normalized;
    }
}
