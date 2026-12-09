namespace Senkron.Panel.Services;

public record LoginResult(bool Success, string Message);

public record PairingCode(string Code, DateTimeOffset ExpiresAtUtc);

public interface ISecurityService
{
    bool IsPasswordConfigured { get; }
    Task<LoginResult> LoginAsync(string password);
    PairingCode CreatePairingCode();
    bool IsPairingCodeActive(string code);
    void CancelPairingCode();
    Task<bool> RevokeDeviceAsync(string deviceId);
}
