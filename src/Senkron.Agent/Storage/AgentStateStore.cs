using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Shared.Models;

namespace Senkron.Agent.Storage;

public sealed record PersistedAgentState
{
    public PolicyState EffectivePolicy { get; init; } = PolicyState.Normal();

    /// <summary>
    /// Device id the version counters below belong to. Policy versions are numbered per
    /// management server, so pairing with a different server must restart the numbering.
    /// </summary>
    public string? PairedDeviceId { get; init; }

    public int LastOrderedPolicyVersion { get; init; }
    public bool HasUnverifiedRestrictions { get; init; }
    public DateTimeOffset LastUpdatedUtc { get; init; } = DateTimeOffset.UtcNow;
    public List<string> ClosedSessionIds { get; init; } = new();
    public List<Guid> ProcessedCommandIds { get; init; } = new();
}

public interface IAgentStateStore
{
    Task<PersistedAgentState> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(PersistedAgentState state, CancellationToken cancellationToken = default);
}

public sealed class FileAgentStateStore : IAgentStateStore
{
    private const int MaxClosedSessions = 100;
    private const int MaxProcessedCommands = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;
    private readonly ILogger<FileAgentStateStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public FileAgentStateStore(IOptions<AgentOptions> options, ILogger<FileAgentStateStore> logger)
        : this(Path.Combine(options.Value.ResolveDataDirectory(), "agent-state.json"), logger)
    {
    }

    public FileAgentStateStore(string filePath, ILogger<FileAgentStateStore> logger)
    {
        _filePath = filePath;
        _logger = logger;
    }

    public async Task<PersistedAgentState> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_filePath))
                return new PersistedAgentState();

            var json = await File.ReadAllTextAsync(_filePath, cancellationToken);
            var parsed = JsonSerializer.Deserialize<PersistedAgentState>(json, JsonOptions);
            return parsed ?? new PersistedAgentState();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Agent state file at {Path} is unreadable. Backing up and starting with clean state.", _filePath);
            TryBackupCorruptFile();
            return new PersistedAgentState();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(PersistedAgentState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var trimmed = state with
            {
                ClosedSessionIds = state.ClosedSessionIds.TakeLast(MaxClosedSessions).ToList(),
                ProcessedCommandIds = state.ProcessedCommandIds.TakeLast(MaxProcessedCommands).ToList()
            };

            var tmpPath = _filePath + ".tmp";
            var json = JsonSerializer.Serialize(trimmed, JsonOptions);
            await File.WriteAllTextAsync(tmpPath, json, cancellationToken);
            File.Move(tmpPath, _filePath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var backupPath = $"{_filePath}.corrupt.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}";
                File.Move(_filePath, backupPath, overwrite: true);
            }
        }
        catch
        {
            // Ignore secondary backup errors.
        }
    }
}
