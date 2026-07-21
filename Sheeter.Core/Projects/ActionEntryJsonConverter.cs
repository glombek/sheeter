using System.Text.Json;
using System.Text.Json.Serialization;
using Sheeter.Core.Actions;

namespace Sheeter.Core.Projects;

/// <summary>
/// Serializes an <see cref="ActionEntry"/> as <c>{ "typeId": "...", "config": { ... } }</c>,
/// resolving <c>config</c>'s CLR type from an <see cref="ActionRegistry"/> rather than from
/// compile-time attributes, so action types added later don't require changes here.
/// </summary>
public sealed class ActionEntryJsonConverter : JsonConverter<ActionEntry>
{
    private readonly ActionRegistry _registry;

    public ActionEntryJsonConverter(ActionRegistry registry)
    {
        _registry = registry;
    }

    public override ActionEntry Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var doc = JsonDocument.ParseValue(ref reader);
        var root = doc.RootElement;

        if (!root.TryGetProperty("typeId", out var typeIdElement) || typeIdElement.GetString() is not { Length: > 0 } typeId)
        {
            throw new JsonException("Action entry is missing a required non-empty 'typeId'.");
        }

        if (!_registry.TryGet(typeId, out var registration) || registration is null)
        {
            throw new JsonException($"No action type registered for typeId '{typeId}'.");
        }

        if (!root.TryGetProperty("config", out var configElement))
        {
            throw new JsonException($"Action entry for typeId '{typeId}' is missing a required 'config'.");
        }

        var config = configElement.Deserialize(registration.ConfigType, options) as ActionConfig
            ?? throw new JsonException($"Failed to deserialize config for action typeId '{typeId}'.");

        return new ActionEntry { TypeId = typeId, Config = config };
    }

    public override void Write(Utf8JsonWriter writer, ActionEntry value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("typeId", value.TypeId);
        writer.WritePropertyName("config");
        JsonSerializer.Serialize(writer, value.Config, value.Config.GetType(), options);
        writer.WriteEndObject();
    }
}
