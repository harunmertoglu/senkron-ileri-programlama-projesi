using System.Diagnostics;
using System.Management;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.ApplicationControl;

public sealed record ObservedProcess(int Id, int Session, string Name, string Created);

public sealed class BrowserRestrictionProvider(ITrayNotifier tray, ILogger<BrowserRestrictionProvider> logger, IOptions<AgentOptions> options) : IAppRestrictionProvider
{
    private static readonly HashSet<string> AppLockerSupported = new(StringComparer.OrdinalIgnoreCase) { "chrome.exe", "msedge.exe" };
    private static readonly HashSet<string> Supported = new(StringComparer.OrdinalIgnoreCase) { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe" };
    private static readonly HashSet<string> ObservedNames = new(StringComparer.OrdinalIgnoreCase)
        { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "code.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "dotnet.exe", "notepad.exe" };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private HashSet<string> _blocked = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _lastNotifyByApp = new(StringComparer.OrdinalIgnoreCase);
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
        using var query = new ManagementObjectSearcher("SELECT ProcessId, SessionId, Name, CreationDate FROM Win32_Process WHERE SessionId > 0");
        using var result = query.Get();
        var list = new List<ObservedProcess>();
        foreach (ManagementObject p in result)
        {
            using (p)
            {
                if (p["Name"] is not string name || !ObservedNames.Contains(name)) continue;
                // A process can exit between the query and the ownership call.
                ManagementBaseObject? owner;
                try { owner = p.InvokeMethod("GetOwnerSid", null, null); }
                catch (ManagementException ex) when (ex.ErrorCode == ManagementStatus.NotFound) { continue; }
                using var owned = owner;
                if (owner is null || Convert.ToUInt32(owner["ReturnValue"]) != 0 ||
                    !string.Equals(Convert.ToString(owner["Sid"]), sid, StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new(Convert.ToInt32(p["ProcessId"]), Convert.ToInt32(p["SessionId"]), name.ToLowerInvariant(), Convert.ToString(p["CreationDate"]) ?? ""));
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
        if (!requested.IsSubsetOf(Supported))
            return AppRestrictionResult.Fail("Desteklenen kısıtlı tarayıcılar: chrome.exe, msedge.exe, firefox.exe, brave.exe, opera.exe.");

        await _gate.WaitAsync(ct);
        try
        {
            var running = Snapshot().Where(p => requested.Contains(p.Name)).ToList();
            _blocked.Clear();
            _lastNotifyByApp.Clear();

            if (_appLocker.HasJournal && !_appLocker.IsConfigured)
            {
                var cleanup = await _appLocker.RunAsync("Clear", Array.Empty<string>(), ct);
                if (!cleanup.Success) return AppRestrictionResult.Fail(cleanup.Message);
            }

            if (_appLocker.IsConfigured && requested.IsSubsetOf(AppLockerSupported))
            {
                var strong = await _appLocker.RunAsync("Apply", requested, ct);
                if (!strong.Success)
                {
                    _strongActive = false;
                    if (_appLocker.HasJournal)
                    {
                        var cleanup = await _appLocker.RunAsync("Clear", Array.Empty<string>(), CancellationToken.None);
                        if (!cleanup.Success) return AppRestrictionResult.Fail("AppLocker recovery pending: " + cleanup.Message);
                    }
                    if (!options.Value.AllowWmiFallback)
                        return AppRestrictionResult.Fail("AppLocker unavailable: " + strong.Message);
                    logger.LogWarning("AppLocker unavailable; entering active WMI process enforcement: {Detail}", strong.Message);
                }
                else
                {
                    _strongActive = true;
                }
            }
            else
            {
                _strongActive = false;
                if (!options.Value.AllowWmiFallback) return AppRestrictionResult.Fail("WMI fallback disabled by local administrator.");
            }

            _blocked = requested;
            _seconds = Math.Clamp(warningSeconds, 1, 15);

            // If restricted browsers are already open, warn the student briefly, then close them safely.
            if (running.Count > 0)
            {
                foreach (var p in running.GroupBy(p => (p.Session, p.Name)).Select(g => g.First()))
                    await NotifyInitialCloseWarningAsync(p, ct);

                await Task.Delay(TimeSpan.FromSeconds(_seconds), ct);

                var remaining = Snapshot().Where(p => _blocked.Contains(p.Name)).ToList();
                if (remaining.Count > 0)
                {
                    TerminateProcesses(remaining);
                    await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
                }
            }

            var stillRunning = Snapshot().Where(p => _blocked.Contains(p.Name)).ToList();
            if (stillRunning.Count > 0)
            {
                return new AppRestrictionResult
                {
                    Success = false,
                    ActiveMode = _strongActive ? AppRestrictionMode.AppLocker : AppRestrictionMode.WmiProcessMonitor,
                    Message = $"Kısıtlı tarayıcı kapatılamadı ({string.Join(", ", stillRunning.Select(x => x.Name).Distinct())})."
                };
            }

            return _strongActive
                ? AppRestrictionResult.Ok(AppRestrictionMode.AppLocker, "AppLocker policy read-back verified; restricted browsers closed.")
                : AppRestrictionResult.Ok(AppRestrictionMode.WmiProcessMonitor, $"Aktif WMI tarayıcı engellemesi devrede ({string.Join(", ", _blocked)}).");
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
            _blocked.Clear();
            _lastNotifyByApp.Clear();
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
            if (_blocked.Count == 0) return;

            var matches = snapshot.Where(p => _blocked.Contains(p.Name)).ToList();
            if (matches.Count == 0) return;

            // Actively terminate newly launched restricted browsers belonging to the student SID.
            TerminateProcesses(matches);

            var now = DateTimeOffset.UtcNow;
            foreach (var appName in matches.Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (_lastNotifyByApp.TryGetValue(appName, out var last) && now - last < TimeSpan.FromSeconds(3))
                    continue;

                _lastNotifyByApp[appName] = now;
                await tray.NotifyAsync(new TrayNotification
                {
                    Severity = TrayNotificationSeverity.Critical,
                    Title = "SENKRON – Uygulama engellendi",
                    Message = $"{appName} bu oturumda kısıtlı olduğu için kapatıldı.",
                    CloseApplication = appName
                }, ct);
            }
        }
        finally { _gate.Release(); }
    }

    private void TerminateProcesses(IEnumerable<ObservedProcess> matches)
    {
        foreach (var item in matches)
        {
            // Extra safety guard: never terminate anything outside the explicitly supported browser set.
            if (!Supported.Contains(item.Name))
                continue;

            try
            {
                using var proc = Process.GetProcessById(item.Id);
                if (proc.HasExited) continue;

                // Confirm process name still matches before terminating (prevents PID reuse race).
                var actualName = Normalize(proc.ProcessName);
                if (!string.Equals(actualName, item.Name, StringComparison.OrdinalIgnoreCase))
                    continue;

                proc.Kill(entireProcessTree: false);
                logger.LogInformation("Blocked restricted browser process {Name} (PID={Pid}, Session={Session}).", item.Name, item.Id, item.Session);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Process already exited or inaccessible.
            }
        }
    }

    private Task NotifyInitialCloseWarningAsync(ObservedProcess p, CancellationToken ct) => tray.NotifyAsync(new TrayNotification
    {
        Severity = TrayNotificationSeverity.Warning,
        Title = "SENKRON – Tarayıcı kapatılacak",
        Message = $"{p.Name} bu oturumda kısıtlı! {_seconds} saniye içinde otomatik kapatılacak — çalışmanı kaydet.",
        CountdownSeconds = _seconds,
        CloseApplication = p.Name,
        CloseProcessId = p.Id
    }, ct);
}
