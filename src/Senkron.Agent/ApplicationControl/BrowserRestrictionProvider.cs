using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.ApplicationControl;

/// <summary>
/// Restricts selected browsers in two layers:
/// 1. Launch blocking (IFEO): Windows starts the Senkron notifier instead of the browser.
/// 2. WMI safety net: restricted browsers already open (or started anyway) are warned and closed.
/// </summary>
public sealed class BrowserRestrictionProvider(
    ITrayNotifier tray,
    ILogger<BrowserRestrictionProvider> logger,
    IOptions<AgentOptions> options,
    LaunchBlocker launchBlocker,
    IProcessSnapshotSource processes) : IAppRestrictionProvider
{
    public static readonly IReadOnlyCollection<string> Supported = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe" };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private HashSet<string> _blocked = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _lastNotifyByApp = new(StringComparer.OrdinalIgnoreCase);
    private int _seconds = 5;

    public static string Normalize(string name)
    {
        var value = name.Trim();
        return value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? value : value + ".exe";
    }

    public IReadOnlyList<ObservedProcess> Snapshot() => processes.Take();

    public Task<AppRestrictionAvailability> CheckAvailabilityAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        bool launchBlocking;
        string detail;
        try { (launchBlocking, detail) = launchBlocker.CheckAvailability(Supported); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { (launchBlocking, detail) = (false, "Launch blocking check failed: " + ex.GetType().Name); }
        if (!launchBlocking)
            logger.LogDebug("Launch blocking unavailable: {Detail}", detail);

        try
        {
            _ = Snapshot();
            return Task.FromResult(new AppRestrictionAvailability(launchBlocking, true, detail));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "WMI unavailable");
            return Task.FromResult(new AppRestrictionAvailability(launchBlocking, false, $"{detail} WMI unavailable: {ex.Message}"));
        }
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

            var launch = launchBlocker.Block(requested);
            var launchBlocked = launch.Success;
            if (!launchBlocked)
            {
                if (!options.Value.AllowWmiFallback)
                    return AppRestrictionResult.Fail("Launch blocking unavailable: " + launch.Message);
                logger.LogWarning("Launch blocking unavailable; closing restricted browsers after start (WMI): {Detail}", launch.Message);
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

            var mode = launchBlocked ? AppRestrictionMode.LaunchBlocking : AppRestrictionMode.WmiProcessMonitor;
            var stillRunning = Snapshot().Where(p => _blocked.Contains(p.Name)).ToList();
            if (stillRunning.Count > 0)
            {
                return new AppRestrictionResult
                {
                    Success = false,
                    ActiveMode = mode,
                    Message = $"Kısıtlı tarayıcı kapatılamadı ({string.Join(", ", stillRunning.Select(x => x.Name).Distinct())})."
                };
            }

            return launchBlocked
                ? AppRestrictionResult.Ok(mode, $"Açılış engellendi ({string.Join(", ", _blocked)}); açık tarayıcılar kapatıldı.")
                : AppRestrictionResult.Ok(mode, $"Aktif WMI tarayıcı engellemesi devrede ({string.Join(", ", _blocked)}).");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _blocked.Clear();
            var undo = TryUnblock();
            logger.LogWarning(ex, "Application restriction could not be verified");
            return AppRestrictionResult.Fail("Application restriction unavailable: " + ex.GetType().Name
                + (undo.Success ? "" : "; " + undo.Message));
        }
        catch (OperationCanceledException)
        {
            _blocked.Clear();
            TryUnblock();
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
            var undo = TryUnblock();
            return undo.Success
                ? AppRestrictionResult.Ok(AppRestrictionMode.None, "Senkron application restrictions cleared.")
                : AppRestrictionResult.Fail("Launch block removal incomplete: " + undo.Message);
        }
        finally { _gate.Release(); }
    }

    private LaunchBlockResult TryUnblock()
    {
        try { return launchBlocker.Unblock(); }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Launch block removal failed");
            return new LaunchBlockResult(false, ex.GetType().Name);
        }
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
                if (!string.Equals(actualName, item.ImageName ?? item.Name, StringComparison.OrdinalIgnoreCase))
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
