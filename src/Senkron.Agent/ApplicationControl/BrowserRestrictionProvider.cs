using System.Management;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Microsoft.Extensions.Logging;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.ApplicationControl;

public sealed record ObservedProcess(int Id, int Session, string Name, string Created);

public sealed class BrowserRestrictionProvider(ITrayNotifier tray, ILogger<BrowserRestrictionProvider> logger, IOptions<AgentOptions> options) : IAppRestrictionProvider
{
    // Deliberately limited to the two approved prototype targets.
    private static readonly HashSet<string> Supported = new(StringComparer.OrdinalIgnoreCase) { "chrome.exe", "msedge.exe" };
    private static readonly HashSet<string> ObservedNames = new(StringComparer.OrdinalIgnoreCase) { "chrome.exe", "msedge.exe", "code.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "dotnet.exe", "notepad.exe" };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private HashSet<string> _blocked = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ObservedProcess> _warned = new();
    private int _seconds = 5;
    private readonly AppLockerBackend _appLocker = new(options.Value, logger);
    private bool _strongActive;

    public static string Normalize(string name)
    {
        var value = name.Trim();
        return value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? value : value + ".exe";
    }

    public IReadOnlyList<ObservedProcess> Snapshot()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var sid = options.Value.AppLockerStudentSid;
        if (string.IsNullOrWhiteSpace(sid)) throw new InvalidOperationException("A dedicated student SID must be configured locally.");
        using var query = new ManagementObjectSearcher("SELECT Handle, ProcessId, SessionId, Name, CreationDate FROM Win32_Process WHERE SessionId > 0");
        using var result = query.Get();
        var list = new List<ObservedProcess>();
        foreach (ManagementObject p in result)
        {
            using (p)
            {
                if (p["Name"] is not string name || !ObservedNames.Contains(name)) continue;
                // Projected WQL results can lack a callable instance path. Bind by the
                // real Win32_Process key (Handle), then verify creation time against PID reuse.
                var pid = Convert.ToInt32(p["ProcessId"]);
                var created = Convert.ToString(p["CreationDate"]);
                if (string.IsNullOrEmpty(created)) continue;
                using var instance = new ManagementObject(new ManagementScope(@"\\.\root\cimv2"),
                    new ManagementPath($"Win32_Process.Handle=\"{pid}\""), null);
                try
                {
                    instance.Get();
                    if (!string.Equals(Convert.ToString(instance["CreationDate"]), created, StringComparison.Ordinal)) continue;
                    using var owner = instance.InvokeMethod("GetOwnerSid", (ManagementBaseObject?)null, null);
                    if (owner is null || Convert.ToUInt32(owner["ReturnValue"]) != 0 ||
                        !string.Equals(Convert.ToString(owner["Sid"]), sid, StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new(pid, Convert.ToInt32(p["SessionId"]), name.ToLowerInvariant(), created));
                }
                catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.NotFound) { continue; }
            }
        }
        return list;
    }

    public async Task<(bool AppLockerAvailable, bool WmiAvailable)> CheckAvailabilityAsync(CancellationToken ct = default)
    {
        bool available = false;
        if (_appLocker.IsConfigured)
            available = (await _appLocker.RunAsync("Check", Array.Empty<string>(), ct)).Success;
        try { ct.ThrowIfCancellationRequested(); _ = Snapshot(); return (available, true); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { logger.LogWarning(ex, "WMI unavailable"); return (false, false); }
    }

    public async Task<AppRestrictionResult> ApplyRestrictionsAsync(IReadOnlyList<string> apps, int warningSeconds, CancellationToken ct = default)
    {
        if (apps.Count == 0) return await ClearRestrictionsAsync(ct);
        var requested = apps.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!requested.IsSubsetOf(Supported)) return AppRestrictionResult.Fail("Only chrome.exe and msedge.exe are supported by the prototype.");
        await _gate.WaitAsync(ct);
        try
        {
            string? verification = null;
            string? appLockerFailure = null;
            _blocked.Clear();
            if (_appLocker.HasJournal && !_appLocker.IsConfigured)
            {
                var cleanup = await _appLocker.RunAsync("Clear", Array.Empty<string>(), ct);
                if (!cleanup.Success) return AppRestrictionResult.Fail(cleanup.Message);
            }
            if (_appLocker.IsConfigured)
            {
                var strong = await _appLocker.RunAsync("Apply", requested, ct);
                if (!strong.Success)
                {
                    _strongActive = false;
                    appLockerFailure = strong.Message;
                    _blocked.Clear();
                    if (_appLocker.HasJournal)
                    {
                        var cleanup = await _appLocker.RunAsync("Clear", Array.Empty<string>(), CancellationToken.None);
                        if (!cleanup.Success) return AppRestrictionResult.Fail("AppLocker recovery pending: " + cleanup.Message);
                    }
                    if (!options.Value.AllowWmiFallback)
                        return AppRestrictionResult.Fail("AppLocker unavailable: " + strong.Message);
                    logger.LogWarning("AppLocker unavailable; entering explicitly enabled degraded WMI mode: {Detail}", strong.Message);
                }
                else
                {
                    _strongActive = true;
                    verification = strong.Message;
                }
            }
            else
            {
                _strongActive = false;
                if (!options.Value.AllowWmiFallback) return AppRestrictionResult.Fail("WMI fallback disabled by local administrator.");
            }
            // Include browsers opened while Windows was activating the policy.
            var running = Snapshot().Where(p => requested.Contains(p.Name)).ToList();
            _blocked = requested;
            _seconds = Math.Clamp(warningSeconds, 1, 60);
            _warned.Clear();
            // No force-kill: student can save and close. New starts are watched by the worker.
            foreach (var p in running.GroupBy(p => (p.Session, p.Name)).Select(g => g.First()))
                await WarnAsync(p, ct);
            if (running.Count > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(_seconds + 2), ct);
                if (Snapshot().Any(p => requested.Contains(p.Name)))
                {
                    if (_strongActive)
                    {
                        var undo = await _appLocker.RunAsync("Clear", Array.Empty<string>(), CancellationToken.None);
                        _strongActive = !undo.Success;
                    }
                    _blocked.Clear();
                    return AppRestrictionResult.Fail("Browser still running; close it in the student session and retry. No forced termination. AppLocker rollback pending: " + _strongActive);
                }
            }
            return _strongActive
                ? AppRestrictionResult.Ok(AppRestrictionMode.AppLocker, verification!)
                : new AppRestrictionResult { Success = false, ActiveMode = AppRestrictionMode.WmiProcessMonitor,
                    Message = "WMI fallback active (warning/graceful closure only); launch prevention is not verified." +
                        (appLockerFailure is null ? "" : $" AppLocker: {appLockerFailure}") };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _blocked.Clear();
            if (_appLocker.HasJournal)
            {
                var undo = await _appLocker.RunAsync("Clear", Array.Empty<string>(), CancellationToken.None);
                _strongActive = !undo.Success;
            }
            logger.LogWarning(ex, "Application restriction could not be verified");
            return AppRestrictionResult.Fail("WMI restriction unavailable: " + ex.GetType().Name);
        }
        catch (OperationCanceledException)
        {
            _blocked.Clear();
            if (_appLocker.HasJournal)
            {
                var undo = await _appLocker.RunAsync("Clear", Array.Empty<string>(), CancellationToken.None);
                _strongActive = !undo.Success;
            }
            throw;
        }
        finally { _gate.Release(); }
    }

    public async Task<AppRestrictionResult> ClearRestrictionsAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _blocked.Clear(); _warned.Clear();
            if (_strongActive || _appLocker.HasJournal)
            {
                var undo = await _appLocker.RunAsync("Clear", Array.Empty<string>(), ct);
                if (!undo.Success) return AppRestrictionResult.Fail("AppLocker recovery incomplete: " + undo.Message);
            }
            _strongActive = false;
            return AppRestrictionResult.Ok(AppRestrictionMode.None, "Senkron application restrictions cleared.");
        }
        finally { _gate.Release(); }
    }

    public async Task ObserveAsync(IReadOnlyList<ObservedProcess> snapshot, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _warned.IntersectWith(snapshot);
            foreach (var group in snapshot.Where(p => _blocked.Contains(p.Name)).GroupBy(p => (p.Session, p.Name)))
            {
                if (group.Any(p => _warned.Contains(p))) continue;
                var p = group.First();
                await WarnAsync(p, ct);
                foreach (var item in group) _warned.Add(item);
            }
        }
        finally { _gate.Release(); }
    }

    private Task WarnAsync(ObservedProcess p, CancellationToken ct) => tray.NotifyAsync(new TrayNotification
    {
        Severity = TrayNotificationSeverity.Warning,
        Title = "SENKRON – Uygulama kısıtlaması",
        Message = $"{p.Name} bu oturumda kısıtlı. Çalışmanı kaydet ve tarayıcıyı kapat.",
        CountdownSeconds = _seconds,
        CloseApplication = p.Name,
        CloseProcessId = p.Id
    }, ct);
}
