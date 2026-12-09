using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sheeter.Core.Model;
using Sheeter.Core.Templating;

namespace Sheeter.Core.Actions.Webhook;

/// <summary>
/// Builds the JSON a <see cref="WebhookMergeAction"/> sends, without sending anything — shared by
/// the action and the editor's preview so the preview shows exactly what would go over the wire.
/// </summary>
public static class WebhookPayloadBuilder
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>One row's body as a JSON node: the rendered <see cref="WebhookActionConfig.BodyTemplate"/>,
    /// or the row's fields when the template is empty.</summary>
    /// <exception cref="TemplateException">The template failed to render.</exception>
    /// <exception cref="ActionException">The rendered body isn't valid JSON.</exception>
    public static JsonNode? BuildRow(WebhookActionConfig config, MergedRow row, ITemplateRenderer renderer)
    {
        if (string.IsNullOrWhiteSpace(config.BodyTemplate))
        {
            // Serialized from the dictionary rather than through Scriban, so merged names keep
            // their literal "." ("Orders.Status") instead of being read as nested members.
            var fields = new JsonObject();
            foreach (var (name, value) in row.Fields)
            {
                fields[name] = JsonSerializer.SerializeToNode(value);
            }

            return fields;
        }

        var rendered = renderer.Render(config.BodyTemplate, row.Fields);
        try
        {
            return JsonNode.Parse(rendered);
        }
        catch (JsonException ex)
        {
            throw new ActionException($"The body template didn't produce valid JSON: {ex.Message}");
        }
    }

    /// <summary>The batch body: every row's JSON in an array, optionally wrapped in an object.</summary>
    public static JsonNode BuildBatch(WebhookActionConfig config, IEnumerable<JsonNode?> rows)
    {
        var array = new JsonArray(rows.Select(r => r?.DeepClone()).ToArray());
        return string.IsNullOrWhiteSpace(config.BatchWrapperProperty)
            ? array
            : new JsonObject { [config.BatchWrapperProperty.Trim()] = array };
    }

    public static string ToJson(JsonNode? node, bool indented = false) =>
        node?.ToJsonString(indented ? Indented : null) ?? "null";
}
