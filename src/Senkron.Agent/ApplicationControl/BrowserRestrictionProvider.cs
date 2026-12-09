using System.Management;
using Microsoft.Extensions.Logging;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.ApplicationControl;

public sealed record ObservedProcess(int Id, int Session, string Name, string Created);

public sealed class BrowserRestrictionProvider(ITrayNotifier tray, ILogger<BrowserRestrictionProvider> logger) : IAppRestrictionProvider
{
    // Deliberately limited to the two approved prototype targets.
    private static readonly HashSet<string> Supported = new(StringComparer.OrdinalIgnoreCase) { "chrome.exe", "msedge.exe" };
    private readonly SemaphoreSlim _gate = new(1, 1);
    private HashSet<string> _blocked = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ObservedProcess> _warned = new();
    private int _seconds = 5;

    public static string Normalize(string name)
    {
        var value = name.Trim();
        return value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? value : value + ".exe";
    }

    public static IReadOnlyList<ObservedProcess> Snapshot()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var query = new ManagementObjectSearcher("SELECT ProcessId, SessionId, Name, CreationDate FROM Win32_Process WHERE SessionId > 0");
        using var result = query.Get();
        var list = new List<ObservedProcess>();
        foreach (ManagementObject p in result)
        {
            using (p)
            {
                if (p["Name"] is string name)
                    list.Add(new(Convert.ToInt32(p["ProcessId"]), Convert.ToInt32(p["SessionId"]), name.ToLowerInvariant(), Convert.ToString(p["CreationDate"]) ?? ""));
            }
        }
        return list;
    }

    public Task<(bool AppLockerAvailable, bool WmiAvailable)> CheckAvailabilityAsync(CancellationToken ct = default)
    {
        try { ct.ThrowIfCancellationRequested(); _ = Snapshot(); return Task.FromResult((false, true)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { logger.LogWarning(ex, "WMI unavailable"); return Task.FromResult((false, false)); }
    }

    public async Task<AppRestrictionResult> ApplyRestrictionsAsync(IReadOnlyList<string> apps, int warningSeconds, CancellationToken ct = default)
    {
        if (apps.Count == 0) return await ClearRestrictionsAsync(ct);
        var requested = apps.Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!requested.IsSubsetOf(Supported)) return AppRestrictionResult.Fail("Only chrome.exe and msedge.exe are supported by the prototype.");
        await _gate.WaitAsync(ct);
        try
        {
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
                    _blocked.Clear();
                    return AppRestrictionResult.Fail("Browser still running; close it in the student session and retry. No forced termination.");
                }
            }
            return AppRestrictionResult.Ok(AppRestrictionMode.WmiProcessMonitor,
                "WMI fallback active: observes browser starts and requests graceful closure, not OS-level launch blocking.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _blocked.Clear();
            logger.LogWarning(ex, "Application restriction could not be verified");
            return AppRestrictionResult.Fail("WMI restriction unavailable: " + ex.GetType().Name);
        }
        finally { _gate.Release(); }
    }

    public async Task<AppRestrictionResult> ClearRestrictionsAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try { _blocked.Clear(); _warned.Clear(); return AppRestrictionResult.Ok(AppRestrictionMode.None, "WMI restrictions cleared."); }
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
