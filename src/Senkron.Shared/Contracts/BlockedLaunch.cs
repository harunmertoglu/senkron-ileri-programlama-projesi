namespace Senkron.Shared.Contracts;

/// <summary>
/// Command line contract between the agent's launch blocking (IFEO "Debugger") and Senkron.Tray.
/// Windows starts: Senkron.Tray.exe --blocked "&lt;original exe path&gt;" [original arguments].
/// </summary>
public static class BlockedLaunch
{
    public const string Argument = "--blocked";

    public static bool TryParse(IReadOnlyList<string> args, out string? applicationName)
    {
        applicationName = null;
        if (args.Count == 0 || !string.Equals(args[0], Argument, StringComparison.OrdinalIgnoreCase))
            return false;

        if (args.Count > 1 && !string.IsNullOrWhiteSpace(args[1]))
            applicationName = Path.GetFileName(args[1].Trim('"'));
        return true;
    }
}
