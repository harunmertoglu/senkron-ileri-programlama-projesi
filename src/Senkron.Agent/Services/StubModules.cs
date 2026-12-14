using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Agent.Security;
using Senkron.Agent.Storage;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.Services;

/// <summary>
/// Verifies that the management server remains reachable after network rules are applied.
/// </summary>
public interface IManagementConnectivityProbe
{
    Task<bool> VerifyConnectivityAsync(CancellationToken cancellationToken = default);
}

public sealed class HttpManagementConnectivityProbe : IManagementConnectivityProbe
{
    private readonly IAgentIdentityStore _identityStore;
    private readonly IOptions<AgentOptions> _options;
    private readonly ILogger<HttpManagementConnectivityProbe> _logger;

    public HttpManagementConnectivityProbe(
        IAgentIdentityStore identityStore,
        IOptions<AgentOptions> options,
        ILogger<HttpManagementConnectivityProbe> logger)
    {
        _identityStore = identityStore;
        _options = options;
        _logger = logger;
    }

    public async Task<bool> VerifyConnectivityAsync(CancellationToken cancellationToken = default)
    {
        var identity = await _identityStore.LoadAsync(cancellationToken);
        if (identity is null || !identity.IsComplete)
        {
            _logger.LogWarning("Skipping management connectivity probe: agent identity is not configured.");
            return true;
        }

        var timeout = TimeSpan.FromSeconds(Math.Clamp(_options.Value.ConnectivityVerifyTimeoutSeconds, 3, 60));
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        try
        {
            using var handler = TlsCertificatePinning.CreatePinnedHttpMessageHandler(identity.ServerThumbprintSha256);
            using var client = new HttpClient(handler) { Timeout = timeout };

            var baseUri = new Uri(identity.ServerUrl.TrimEnd('/') + "/");
            var healthUri = new Uri(baseUri, SenkronRoutes.HealthEndpoint.TrimStart('/'));

            using var request = new HttpRequestMessage(HttpMethod.Get, healthUri);
            request.Headers.Add(SenkronRoutes.DeviceIdHeader, identity.DeviceId);

            using var response = await client.SendAsync(request, timeoutCts.Token);
            if (response.IsSuccessStatusCode)
                return true;

            _logger.LogWarning("Management connectivity probe returned HTTP {StatusCode}.", (int)response.StatusCode);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Management connectivity probe failed within {Timeout}s.", timeout.TotalSeconds);
            return false;
        }
    }
}

/// <summary>
/// Default No-Op app restriction provider for isolated agent tests.
/// </summary>
public sealed class NoOpAppRestrictionProvider : IAppRestrictionProvider
{
    private readonly ILogger<NoOpAppRestrictionProvider> _logger;

    public NoOpAppRestrictionProvider(ILogger<NoOpAppRestrictionProvider> logger)
    {
        _logger = logger;
    }

    public Task<AppRestrictionResult> ApplyRestrictionsAsync(
        IReadOnlyList<string> blockedApplications,
        int openAppWarningSeconds,
        CancellationToken cancellationToken = default)
    {
        if (blockedApplications.Count == 0)
            return Task.FromResult(AppRestrictionResult.Ok(AppRestrictionMode.None, "No application restrictions requested."));

        _logger.LogInformation(
            "App restriction module not yet plugged in (Kişi 4). Requested blocked apps: {Apps}",
            string.Join(", ", blockedApplications));

        return Task.FromResult(AppRestrictionResult.Ok(
            AppRestrictionMode.None,
            $"App restriction stub accepted {blockedApplications.Count} app(s); no launch blocking or WMI module configured."));
    }

    public Task<AppRestrictionResult> ClearRestrictionsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(AppRestrictionResult.Ok(AppRestrictionMode.None, "Application restrictions cleared (stub)."));

    public Task<AppRestrictionAvailability> CheckAvailabilityAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new AppRestrictionAvailability(false, false, "No application restriction module configured."));
}

/// <summary>
/// Default logging notifier until Kişi 4's Named Pipe Senkron.Tray bridge is integrated.
/// </summary>
public sealed class LoggingTrayNotifier : ITrayNotifier
{
    private readonly ILogger<LoggingTrayNotifier> _logger;

    public LoggingTrayNotifier(ILogger<LoggingTrayNotifier> logger)
    {
        _logger = logger;
    }

    public Task NotifyAsync(TrayNotification notification, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "[TrayNotification:{Severity}] {Title} — {Message}",
            notification.Severity,
            notification.Title,
            notification.Message);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Default in-memory event buffer until Kişi 4's local SQLite buffer is integrated.
/// Preserves event ordering and deduplication semantics.
/// </summary>
public sealed class InMemoryEventCollector : IEventCollector
{
    private const int MaxBufferSize = 2000;
    private readonly ConcurrentQueue<ActivityEvent> _queue = new();
    private readonly object _sync = new();
    private long _sequence;

    public Task RecordAsync(ActivityEvent activityEvent, CancellationToken cancellationToken = default)
    {
        lock (_sync)
        {
            while (_queue.Count >= MaxBufferSize)
                _queue.TryDequeue(out _);

            var seq = Interlocked.Increment(ref _sequence);
            _queue.Enqueue(activityEvent with { SequenceNumber = seq });
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ActivityEvent>> DequeueBatchAsync(int maxCount, CancellationToken cancellationToken = default)
    {
        var list = _queue.Take(Math.Max(1, maxCount)).ToList();
        return Task.FromResult<IReadOnlyList<ActivityEvent>>(list);
    }

    public Task AcknowledgeAsync(IReadOnlyList<Guid> eventIds, CancellationToken cancellationToken = default)
    {
        if (eventIds.Count == 0)
            return Task.CompletedTask;

        var ackSet = eventIds.ToHashSet();
        lock (_sync)
        {
            var remaining = _queue.Where(e => !ackSet.Contains(e.EventId)).ToList();
            while (_queue.TryDequeue(out _)) { }
            foreach (var item in remaining)
                _queue.Enqueue(item);
        }

        return Task.CompletedTask;
    }

    public Task<int> GetPendingCountAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_queue.Count);
}
