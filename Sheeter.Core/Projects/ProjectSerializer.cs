using System.Text.Json;
using System.Text.Json.Serialization;
using Sheeter.Core.Actions;

namespace Sheeter.Core.Projects;

/// <summary>Reads/writes a <see cref="SheeterProject"/> to the <c>.shtr</c> format (plain JSON text
/// under a custom extension — see <c>Sheeter.App.FileAssociation.FileAssociationService</c> for why).</summary>
public static class ProjectSerializer
{
    public static string Serialize(SheeterProject project, ActionRegistry registry)
    {
        try
        {
            return JsonSerializer.Serialize(project, CreateOptions(registry));
        }
        catch (Exception ex) when (ex is NotSupportedException or JsonException)
        {
            throw new ProjectException($"Failed to serialize project: {ex.Message}", ex);
        }
    }

    public static SheeterProject Deserialize(string json, ActionRegistry registry)
    {
        try
        {
            return JsonSerializer.Deserialize<SheeterProject>(json, CreateOptions(registry))
                ?? throw new ProjectException("Project file did not deserialize to a valid project.");
        }
        catch (JsonException ex)
        {
            throw new ProjectException($"Failed to parse project file: {ex.Message}", ex);
        }
    }

    private static JsonSerializerOptions CreateOptions(ActionRegistry registry)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.Converters.Add(new ActionEntryJsonConverter(registry));
        return options;
    }
}
