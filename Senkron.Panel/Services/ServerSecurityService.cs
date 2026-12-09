using Senkron.Server;

namespace Senkron.Panel.Services;

internal sealed class ServerSecurityService(PanelPassword password, DeviceRegistry devices) : ISecurityService
{
    public bool IsPasswordConfigured => password.IsConfigured;

    public Task<LoginResult> LoginAsync(string input) => Task.Run(() =>
    {
        if (!IsPasswordConfigured && input.Length < PanelPassword.MinimumLength)
            return new LoginResult(false, $"İlk kurulum için en az {PanelPassword.MinimumLength} karakter girin.");

        return password.VerifyOrInitialize(input)
            ? new LoginResult(true, "")
            : new LoginResult(false, "Parola geçersiz.");
    });

    public PairingCode CreatePairingCode()
    {
        var (code, expiry) = devices.IssuePairingCode();
        return new PairingCode(code, expiry);
    }

    public bool IsPairingCodeActive(string code) => devices.IsPairingCodeActive(code);
    public void CancelPairingCode() => devices.CancelPairingCode();
    public Task<bool> RevokeDeviceAsync(string deviceId) => Task.Run(() => devices.RevokeDevice(deviceId));
}
