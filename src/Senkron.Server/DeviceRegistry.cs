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

public sealed class DeviceRegistry(ServerStore store, TimeProvider clock)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Registration> _devices = store.ReadDevices().ToDictionary(
        device => device.DeviceId,
        device => new Registration(device.DeviceId, device.MachineName, device.TokenHash, device.PairedAtUtc),
        StringComparer.Ordinal);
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

            var deviceId = Guid.NewGuid().ToString("N");
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var device = new StoredDevice(deviceId, name, HashToken(token), clock.GetUtcNow());
            store.AddDevice(device);
            _devices.Add(deviceId, new Registration(deviceId, name, device.TokenHash, device.PairedAtUtc));
            _pairingCode = null;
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

    internal bool IsRegistered(string deviceId)
    {
        lock (_gate)
            return _devices.ContainsKey(deviceId);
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

    public IReadOnlyList<ActivityEvent> GetRecentEvents(string deviceId, int limit = 100) => store.ReadEvents(deviceId, limit);

    internal bool TryRecordEvents(string connectionId, IReadOnlyList<ActivityEvent> events)
    {
        lock (_gate)
        {
            if (!_connections.TryGetValue(connectionId, out var deviceId)
                || events.Any(evt => evt is null || evt.DeviceId != deviceId || evt.EventId == Guid.Empty))
                return false;

            if (events.Count > 0)
                store.SaveEvents(deviceId, events, clock.GetUtcNow());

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
