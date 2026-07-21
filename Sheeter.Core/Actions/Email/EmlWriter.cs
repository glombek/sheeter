using MimeKit;

namespace Sheeter.Core.Actions.Email;

/// <summary>Writes a rendered <see cref="MimeMessage"/> to a <c>.eml</c> file for manual review — no sending.</summary>
public static class EmlWriter
{
    public static string Write(MimeMessage message, string outputDirectory, string fileNameWithoutExtension)
    {
        Directory.CreateDirectory(outputDirectory);
        var path = Path.Combine(outputDirectory, SanitizeFileName(fileNameWithoutExtension) + ".eml");
        message.WriteTo(path);
        return path;
    }

    private static string SanitizeFileName(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        var sanitized = new string(name.Select(c => invalidChars.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "row" : sanitized;
    }
}
