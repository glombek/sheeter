using Microsoft.Win32;

namespace Sheeter.App.FileAssociation;

/// <summary>Associates the <c>.shtr</c> project extension with this app in the current user's
/// registry hive (<c>HKCU\Software\Classes</c>) — no admin rights needed, but it only takes
/// effect for the user account it's run under. Registers the currently-running executable, so
/// this only produces a correct association when run as the built/installed <c>Sheeter.App.exe</c>,
/// not via <c>dotnet run</c> (which would associate <c>dotnet.exe</c> instead).</summary>
public static class FileAssociationService
{
    private const string Extension = ".shtr";
    private const string ProgId = "Sheeter.Project";

    /// <summary>True if <c>.shtr</c> is already mapped to this exact executable.</summary>
    public static bool IsAssociatedWithThisApp()
    {
        var exePath = Environment.ProcessPath;
        if (exePath is null)
        {
            return false;
        }

        using var extensionKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{Extension}");
        if (extensionKey?.GetValue(null) is not string progId || string.IsNullOrEmpty(progId))
        {
            return false;
        }

        using var commandKey = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{progId}\shell\open\command");
        return commandKey?.GetValue(null) is string command
            && command.Contains(exePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Writes the <c>.shtr → ProgId → shell\open\command "&lt;this exe&gt;" "%1"</c> chain.</summary>
    public static void Register()
    {
        var exePath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Could not determine the running executable's path.");

        using (var extensionKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Extension}"))
        {
            extensionKey.SetValue(null, ProgId);
        }

        using (var progIdKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}"))
        {
            progIdKey.SetValue(null, "Sheeter Project");
        }

        // Without an explicit DefaultIcon, Explorer shows a generic file icon for .shtr rather
        // than falling back to the exe's own icon — "0" is the first (and only) icon resource
        // embedded via <ApplicationIcon> in Sheeter.App.csproj.
        using (var iconKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}\DefaultIcon"))
        {
            iconKey.SetValue(null, $"{exePath},0");
        }

        using var commandKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{ProgId}\shell\open\command");
        commandKey.SetValue(null, $"\"{exePath}\" \"%1\"");
    }
}
