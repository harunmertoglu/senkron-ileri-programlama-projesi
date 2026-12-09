namespace Senkron.Panel.Services;

// Giriş denemesinin sonucu
public record LoginResult(bool Success, string Message);

// Üretilen eşleştirme kodu ve son geçerlilik zamanı
public record PairingCode(string Code, DateTime ExpiresAt);

// SÖZLEŞME: panelin güvenlik işlerinde sunucudan beklediği şeyler.
// Gerçek uygulamayı Kişi 2'nin sunucusu yazacak.
public interface ISecurityService
{
    Task<LoginResult> LoginAsync(string password);

    Task<PairingCode> CreatePairingCodeAsync();

    Task<bool> RevokeDeviceAsync(string deviceName);
}