using System.Security.Cryptography;
using System.Text;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Server;

public sealed record DeviceSnapshot(
    string DeviceId,
    string MachineName,
    DeviceConnectionStatus ConnectionStatus,
    DateTimeOffset LastSeenUtc,
    DeviceHeartbeat? LastHeartbeat);

public sealed class DeviceRegistry(TimeProvider clock)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Registration> _devices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _connections = new(StringComparer.Ordinal);
    private string? _pairingCode;
    private DateTimeOffset _pairingExpiresAt;

    public string GeneratePairingCode()
    {
        lock (_gate)
        {
            // The panel displays only one active code at a time.
            _pairingCode = Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
            _pairingExpiresAt = clock.GetUtcNow().AddMinutes(10);
            return _pairingCode;
        }
    }

    public IReadOnlyList<DeviceSnapshot> GetDevices()
    {
        lock (_gate)
        {
            return _devices.Values.Select(device => new DeviceSnapshot(
                device.DeviceId,
                device.MachineName,
                device.ConnectionId is null ? DeviceConnectionStatus.Offline : DeviceConnectionStatus.Online,
                device.LastSeenUtc,
                device.LastHeartbeat)).ToArray();
        }
    }

    internal PairingResponse? TryPair(PairingRequest request)
    {
        var name = request.MachineName?.Trim();
        var code = request.PairingCode?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 128 || name.Any(char.IsControl) || code?.Length != 12)
            return null;

        lock (_gate)
        {
            if (_pairingExpiresAt <= clock.GetUtcNow() || !string.Equals(_pairingCode, code, StringComparison.OrdinalIgnoreCase))
                return null;

            _pairingCode = null;
            var deviceId = Guid.NewGuid().ToString("N");
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _devices.Add(deviceId, new Registration(deviceId, name, HashToken(token), clock.GetUtcNow()));
            return new PairingResponse { Success = true, DeviceId = deviceId, DeviceToken = token };
        }
    }

    internal bool Connect(string deviceId, string token, string connectionId)
    {
        lock (_gate)
        {
            if (token.Length != 64 || !_devices.TryGetValue(deviceId, out var device)
                || !CryptographicOperations.FixedTimeEquals(device.TokenHash, HashToken(token)))
                return false;

            if (device.ConnectionId is { } oldConnection)
                _connections.Remove(oldConnection);

            device.ConnectionId = connectionId;
            device.LastSeenUtc = clock.GetUtcNow();
            _connections[connectionId] = deviceId;
            return true;
        }
    }

    internal void Disconnect(string connectionId)
    {
        lock (_gate)
        {
            if (!_connections.Remove(connectionId, out var deviceId))
                return;

            var device = _devices[deviceId];
            device.ConnectionId = null;
            device.LastSeenUtc = clock.GetUtcNow();
        }
    }

    internal string? GetConnectionId(string deviceId)
    {
        lock (_gate)
            return _devices.GetValueOrDefault(deviceId)?.ConnectionId;
    }

    internal bool IsCurrentConnection(string connectionId, string deviceId)
    {
        lock (_gate)
            return _connections.TryGetValue(connectionId, out var registeredId) && registeredId == deviceId;
    }

    internal bool RecordHeartbeat(string connectionId, DeviceHeartbeat heartbeat)
    {
        lock (_gate)
        {
            if (!_connections.TryGetValue(connectionId, out var deviceId) || deviceId != heartbeat.DeviceId)
                return false;

            var device = _devices[deviceId];
            device.LastSeenUtc = clock.GetUtcNow();
            device.LastHeartbeat = heartbeat;
            return true;
        }
    }

    private static byte[] HashToken(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private sealed class Registration(string deviceId, string machineName, byte[] tokenHash, DateTimeOffset pairedAtUtc)
    {
        public string DeviceId { get; } = deviceId;
        public string MachineName { get; } = machineName;
        public byte[] TokenHash { get; } = tokenHash;
        public string? ConnectionId { get; set; }
        public DateTimeOffset LastSeenUtc { get; set; } = pairedAtUtc;
        public DeviceHeartbeat? LastHeartbeat { get; set; }
    }
}
