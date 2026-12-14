using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Senkron.Agent.Services;
using Senkron.Agent.Storage;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.ApplicationControl;

public sealed class BrowserActivityWorker(
    IAppRestrictionProvider provider,
    IEventCollector events,
    ITrayNotifier tray,
    PolicyOrchestrator policy,
    IAgentIdentityStore identity,
    ILogger<BrowserActivityWorker> logger) : BackgroundService
{
    private static readonly HashSet<string> Tracked = new(StringComparer.OrdinalIgnoreCase)
        { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "code.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "dotnet.exe", "notepad.exe" };

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return;

        var syncTask = RunTrayStatusSyncLoopAsync(ct);
        var monitorTask = RunProcessMonitorLoopAsync(ct);
        await Task.WhenAll(syncTask, monitorTask);
    }

    private async Task RunProcessMonitorLoopAsync(CancellationToken ct)
    {
        if (provider is not BrowserRestrictionProvider browser) return;
        HashSet<ObservedProcess>? previous = null;
        string? session = null;
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                var current = policy.CurrentPolicy;
                // Record & enforce only during managed, identified sessions; never normal personal activity.
                if (current.SessionId is null || current.ModeType == PolicyModeType.Normal)
                {
                    previous = null;
                    session = null;
                    continue;
                }

                var snapshot = browser.Snapshot();
                await browser.ObserveAsync(snapshot, ct);

                var selected = snapshot.Where(p => Tracked.Contains(p.Name)).ToHashSet();
                var device = await identity.LoadAsync(ct);
                if (previous is not null && session == current.SessionId && device is { IsComplete: true })
                {
                    foreach (var p in selected.Except(previous))
                        await Record(p, ActivityEventType.AppStarted, device.DeviceId, session, ct);
                    foreach (var p in previous.Except(selected))
                        await Record(p, ActivityEventType.AppStopped, device.DeviceId, session, ct);
                }
                previous = selected;
                session = current.SessionId;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Application observation interrupted");
                try
                {
                    var device = await identity.LoadAsync(ct);
                    if (device is { IsComplete: true } && policy.CurrentPolicy.SessionId is { } id)
                        await events.RecordAsync(new ActivityEvent { DeviceId = device.DeviceId, SessionId = id, EventType = ActivityEventType.WatcherError, Summary = "WMI observation interrupted." }, ct);
                }
                catch (Exception recordError) when (recordError is not OperationCanceledException)
                {
                    logger.LogWarning(recordError, "Could not record observer error");
                }
                previous = null;
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
            }
        }
    }

    private async Task RunTrayStatusSyncLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                var current = policy.CurrentPolicy;
                await tray.NotifyAsync(new TrayNotification
                {
                    IsStatusSync = true,
                    Severity = current.HasAnyRestriction ? TrayNotificationSeverity.Warning : TrayNotificationSeverity.Info,
                    ModeName = current.ModeName,
                    InternetAllowed = current.InternetAllowed,
                    ExpiresAtUtc = current.ExpiresAtUtc,
                    BlockedApplications = current.BlockedApplications
                }, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "Tray status sync skipped.");
            }
        }
    }

    private Task Record(ObservedProcess p, ActivityEventType type, string device, string? session, CancellationToken ct)
        => events.RecordAsync(new ActivityEvent
        {
            DeviceId = device, SessionId = session, EventType = type,
            ApplicationName = p.Name,
            Summary = p.ImageName is null ? $"{p.Name}: {type}" : $"{p.Name} (yeniden adlandırılmış: {p.ImageName}): {type}"
        }, ct);
}
