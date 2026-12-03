using System.Reflection;

namespace Sheeter.App;

/// <summary>The version this build of the app reports — set at build time from the release tag
/// (see <c>Directory.Build.props</c>), or "0.0.0-dev" for a local build.</summary>
public static class AppVersion
{
    public const string DevVersion = "0.0.0-dev";

    public static string Current { get; } = Format(
        typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    public static bool IsDevBuild => Current.EndsWith("-dev", StringComparison.OrdinalIgnoreCase);

    /// <summary>The informational version without any "+build metadata" suffix.</summary>
    public static string Format(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return DevVersion;
        }

        var plus = informationalVersion.IndexOf('+');
        return plus >= 0 ? informationalVersion[..plus] : informationalVersion;
    }
}
