using System.IO;
using System.Text.Json;

namespace Sheeter.App.FileAssociation;

public sealed class AppSettings
{
    /// <summary>Set once the user says "no" to the "associate .shtr files with Sheeter" startup
    /// prompt, so it stops asking on every future launch. There's an explicit Project menu item
    /// to register the association later if they change their mind, independent of this flag.</summary>
    public bool DeclinedFileAssociationPrompt { get; set; }
}

/// <summary>Tiny local settings file at <c>%AppData%\Sheeter\settings.json</c> — currently just
/// the one flag above. Read/write failures degrade to defaults/no-op rather than blocking
/// startup; this is a "best effort, don't nag twice" convenience, not load-bearing state.</summary>
public static class AppSettingsStore
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sheeter", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings));
        }
        catch (IOException)
        {
        }
    }
}
