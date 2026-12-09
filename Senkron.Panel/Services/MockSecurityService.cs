using System.Security.Cryptography;

namespace Senkron.Panel.Services;

// SAHTE sunucu: yalnızca arayüzü denemek içindir.
// Gerçek parola kontrolü Kişi 2'nin sunucusunda yapılacak.
// Gerçek bir parolayı ASLA koda yazma.
public class MockSecurityService : ISecurityService
{
    // Yalnızca deneme için
    private const string TestPassword = "senkron-test";

    // 0/O ve 1/I gibi karışan karakterler çıkarılmış harf ve rakamlar
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public async Task<LoginResult> LoginAsync(string password)
    {
        await Task.Delay(600); // ağ gecikmesini taklit eder

        return password == TestPassword
            ? new LoginResult(true, "")
            : new LoginResult(false, "Parola hatalı.");
    }

    public async Task<PairingCode> CreatePairingCodeAsync()
    {
        await Task.Delay(400);

        // Tahmin edilemesin diye güvenli rastgele sayı üretici kullanılır
        var chars = new char[8];
        for (int i = 0; i < chars.Length; i++)
        {
            chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
        }

        string code = new string(chars, 0, 4) + "-" + new string(chars, 4, 4);

        return new PairingCode(code, DateTime.Now.AddMinutes(10));
    }

    public async Task<bool> RevokeDeviceAsync(string deviceName)
    {
        await Task.Delay(500);
        return true;
    }
}