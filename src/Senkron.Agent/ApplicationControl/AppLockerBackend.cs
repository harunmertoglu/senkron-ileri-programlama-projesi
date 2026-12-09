using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Senkron.Agent.Configuration;

namespace Senkron.Agent.ApplicationControl;

internal sealed class AppLockerBackend(AgentOptions options, ILogger logger)
{
    private string DirectoryPath => options.ResolveDataDirectory();
    public bool HasJournal => File.Exists(Path.Combine(DirectoryPath, "applocker-journal.json"));
    public bool IsConfigured => OperatingSystem.IsWindows() && options.EnableAppLocker && !string.IsNullOrWhiteSpace(options.AppLockerStudentSid);

    public async Task<(bool Success, string Message)> RunAsync(string action, IEnumerable<string> apps, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return (false, "Windows required.");
        if (action is not ("Apply" or "Clear" or "Check")) return (false, "Unknown action.");
        if (!Environment.IsPrivilegedProcess) return (false, "Administrator/service required.");
        var script = Path.Combine(AppContext.BaseDirectory, "ApplicationControl", "Manage-AppLocker.ps1");
        if (!File.Exists(script)) return (false, "AppLocker script missing.");
        var values = apps.ToArray();
        if (values.Any(a => a.ToLowerInvariant() is not ("chrome.exe" or "msedge.exe"))) return (false, "Unsupported application.");
        var shell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        var info = new ProcessStartInfo(shell) { UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-File", script, "-Action", action,
            "-DataDirectory", DirectoryPath, "-StudentSid", options.AppLockerStudentSid ?? "unset",
            "-Browsers", values.Length == 0 ? "none" : string.Join(",", values) })
            info.ArgumentList.Add(arg);
        try
        {
            ct.ThrowIfCancellationRequested();
            using var p = Process.Start(info)!;
            var output = p.StandardOutput.ReadToEndAsync();
            var errors = p.StandardError.ReadToEndAsync();
            // Do not interrupt a local policy write halfway; serialize it to completion.
            await p.WaitForExitAsync();
            var message = ((await output) + " " + (await errors)).Trim();
            return (p.ExitCode == 0, message.Length > 1000 ? message[..1000] : message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "AppLocker invocation failed");
            return (false, ex.GetType().Name);
        }
    }
}
