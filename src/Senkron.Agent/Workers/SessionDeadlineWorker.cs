using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Agent.Services;

namespace Senkron.Agent.Workers;

/// <summary>
/// Enforces persisted policies on startup (reboot resilience) and checks session deadlines
/// periodically so expired sessions automatically revert to Normal mode even while offline.
/// </summary>
public sealed class SessionDeadlineWorker : BackgroundService
{
    private readonly PolicyOrchestrator _orchestrator;
    private readonly IOptions<AgentOptions> _options;
    private readonly ILogger<SessionDeadlineWorker> _logger;

    public SessionDeadlineWorker(
        PolicyOrchestrator orchestrator,
        IOptions<AgentOptions> options,
        ILogger<SessionDeadlineWorker> logger)
    {
        _orchestrator = orchestrator;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await _orchestrator.InitializeOnStartupAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during startup policy initialization.");
        }

        var interval = TimeSpan.FromSeconds(Math.Clamp(_options.Value.DeadlineCheckIntervalSeconds, 1, 60));
        using var timer = new PeriodicTimer(interval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _orchestrator.CheckDeadlineAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while checking active policy deadline.");
            }
        }
    }
}
