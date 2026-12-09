using System.Security.Cryptography;

namespace Senkron.Server;

public sealed class PanelPassword(ServerStore store)
{
    public const int MinimumLength = 12;
    private const int Iterations = 600_000;
    private const int HashLength = 32;

    public bool IsConfigured => store.ReadPanelPassword() is not null;

    public bool VerifyOrInitialize(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length > 256)
            return false;

        var credential = store.ReadPanelPassword();
        if (credential is null)
        {
            if (password.Length < MinimumLength)
                return false;

            var salt = RandomNumberGenerator.GetBytes(16);
            var hash = DeriveKey(password, salt, Iterations);
            if (store.TrySetPanelPassword(new(salt, hash, Iterations)))
                return true;

            // Another panel process may have initialized the same database first.
            credential = store.ReadPanelPassword();
        }

        return credential is not null && CryptographicOperations.FixedTimeEquals(
            credential.Hash, DeriveKey(password, credential.Salt, credential.Iterations));
    }

    private static byte[] DeriveKey(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashLength);
}
