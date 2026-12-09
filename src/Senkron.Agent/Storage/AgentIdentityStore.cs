using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;

namespace Senkron.Agent.Storage;

public sealed record AgentIdentity
{
    public string DeviceId { get; init; } = string.Empty;
    public string DeviceToken { get; init; } = string.Empty;
    public string ServerUrl { get; init; } = string.Empty;
    public string ServerThumbprintSha256 { get; init; } = string.Empty;
    public DateTimeOffset PairedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public bool IsRevoked { get; init; }

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(DeviceId)
        && !string.IsNullOrWhiteSpace(DeviceToken)
        && !string.IsNullOrWhiteSpace(ServerUrl)
        && !string.IsNullOrWhiteSpace(ServerThumbprintSha256)
        && !IsRevoked;
}

public interface IAgentIdentityStore
{
    Task<AgentIdentity?> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AgentIdentity identity, CancellationToken cancellationToken = default);
    Task MarkRevokedAsync(CancellationToken cancellationToken = default);
    Task ClearAsync(CancellationToken cancellationToken = default);
}

public sealed class FileAgentIdentityStore : IAgentIdentityStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _filePath;
    private readonly ILogger<FileAgentIdentityStore> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public FileAgentIdentityStore(IOptions<AgentOptions> options, ILogger<FileAgentIdentityStore> logger)
        : this(Path.Combine(options.Value.ResolveDataDirectory(), "agent-identity.json"), logger)
    {
    }

    public FileAgentIdentityStore(string filePath, ILogger<FileAgentIdentityStore> logger)
    {
        _filePath = filePath;
        _logger = logger;
    }

    public async Task<AgentIdentity?> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (!File.Exists(_filePath))
                return null;

            var json = await File.ReadAllTextAsync(_filePath, cancellationToken);
            return JsonSerializer.Deserialize<AgentIdentity>(json, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to read agent identity file at {Path}.", _filePath);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveAsync(AgentIdentity identity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(identity);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);

            var tmpPath = _filePath + ".tmp";
            var json = JsonSerializer.Serialize(identity, JsonOptions);
            await File.WriteAllTextAsync(tmpPath, json, cancellationToken);
            File.Move(tmpPath, _filePath, overwrite: true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MarkRevokedAsync(CancellationToken cancellationToken = default)
    {
        var current = await LoadAsync(cancellationToken);
        if (current is null)
            return;

        await SaveAsync(current with { IsRevoked = true }, cancellationToken);
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (File.Exists(_filePath))
                File.Delete(_filePath);
        }
        finally
        {
            _gate.Release();
        }
    }
}
