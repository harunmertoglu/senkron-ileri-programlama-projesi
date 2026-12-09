using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Senkron.Agent.Security;

/// <summary>
/// Enforces strict SHA-256 certificate thumbprint pinning for TLS communication
/// between Senkron.Agent and the management server.
/// </summary>
public static class TlsCertificatePinning
{
    public static string NormalizeThumbprint(string? thumbprint)
    {
        if (string.IsNullOrWhiteSpace(thumbprint))
            return string.Empty;

        var chars = thumbprint
            .Where(c => !char.IsWhiteSpace(c) && c != ':' && c != '-')
            .Select(char.ToUpperInvariant)
            .ToArray();

        return new string(chars);
    }

    public static bool IsValidSha256Thumbprint(string? thumbprint)
    {
        var normalized = NormalizeThumbprint(thumbprint);
        if (normalized.Length != 64)
            return false;

        foreach (var c in normalized)
        {
            var isHex = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F');
            if (!isHex)
                return false;
        }

        return true;
    }

    public static string ComputeSha256Thumbprint(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return certificate.GetCertHashString(HashAlgorithmName.SHA256).ToUpperInvariant();
    }

    public static bool ValidatePinnedCertificate(X509Certificate2? certificate, string expectedSha256Thumbprint)
    {
        if (certificate is null)
            return false;

        var expectedNormalized = NormalizeThumbprint(expectedSha256Thumbprint);
        if (!IsValidSha256Thumbprint(expectedNormalized))
            return false;

        var actualBytes = certificate.GetCertHash(HashAlgorithmName.SHA256);
        var expectedBytes = Convert.FromHexString(expectedNormalized);

        return CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }

    public static HttpClientHandler CreatePinnedHttpMessageHandler(string expectedSha256Thumbprint)
    {
        if (!IsValidSha256Thumbprint(expectedSha256Thumbprint))
            throw new ArgumentException("Invalid SHA-256 certificate thumbprint.", nameof(expectedSha256Thumbprint));

        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, _) =>
                cert is not null && ValidatePinnedCertificate(cert, expectedSha256Thumbprint)
        };

        return handler;
    }

    /// <summary>
    /// Creates an HTTP handler for the one-time pairing step.
    /// Captures the server certificate's SHA-256 thumbprint; if expectedThumbprint is supplied,
    /// rejects any mismatch immediately before sending the pairing code.
    /// </summary>
    public static HttpClientHandler CreatePairingHttpMessageHandler(
        string? expectedSha256Thumbprint,
        out Func<string?> getObservedThumbprint)
    {
        string? observed = null;
        getObservedThumbprint = () => observed;

        var hasExpected = !string.IsNullOrWhiteSpace(expectedSha256Thumbprint);
        if (hasExpected && !IsValidSha256Thumbprint(expectedSha256Thumbprint))
            throw new ArgumentException("Invalid expected SHA-256 certificate thumbprint.", nameof(expectedSha256Thumbprint));

        return new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, cert, _, sslErrors) =>
            {
                if (cert is null)
                    return false;

                observed = ComputeSha256Thumbprint(cert);

                if (hasExpected)
                    return ValidatePinnedCertificate(cert, expectedSha256Thumbprint!);

                // During first-time TOFU pairing on a local LAN with a self-signed cert,
                // accept only if a certificate was presented so we can pin its thumbprint.
                return sslErrors == SslPolicyErrors.None
                    || sslErrors == SslPolicyErrors.RemoteCertificateChainErrors
                    || sslErrors == SslPolicyErrors.RemoteCertificateNameMismatch
                    || sslErrors == (SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch);
            }
        };
    }
}
