using System.Diagnostics;

namespace Senkron.Agent.ApplicationControl;

/// <summary>
/// Identifies an observed application by its image name or, for a renamed copy
/// (abc.exe copied from chrome.exe), by the original file name embedded in its version resource.
/// </summary>
public static class ExecutableIdentity
{
    public static string? Resolve(string imageName, string? executablePath, IReadOnlySet<string> observed, Func<string, string?> originalFileNameOf)
    {
        if (observed.Contains(imageName))
            return imageName.ToLowerInvariant();

        if (string.IsNullOrWhiteSpace(executablePath))
            return null;

        var original = originalFileNameOf(executablePath)?.Trim();
        if (string.IsNullOrEmpty(original))
            return null;

        if (original.EndsWith(".mui", StringComparison.OrdinalIgnoreCase))
            original = original[..^4];

        return observed.Contains(original) ? original.ToLowerInvariant() : null;
    }

    public static string? ReadOriginalFileName(string path)
    {
        try
        {
            var original = FileVersionInfo.GetVersionInfo(path).OriginalFilename;
            return string.IsNullOrWhiteSpace(original) ? null : Path.GetFileName(original.Trim());
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
