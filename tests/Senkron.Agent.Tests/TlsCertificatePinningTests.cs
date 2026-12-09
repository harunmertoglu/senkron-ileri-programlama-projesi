using Senkron.Agent.Security;
using Senkron.MockServer;

namespace Senkron.Agent.Tests;

public sealed class TlsCertificatePinningTests
{
    [Fact]
    public void ValidatePinnedCertificate_MatchesNormalizedThumbprint()
    {
        using var cert = SelfSignedCertFactory.CreateDevelopmentCertificate("Test-Server");
        var raw = TlsCertificatePinning.ComputeSha256Thumbprint(cert);

        // Insert colons and lowercase to ensure normalization works
        var formatted = string.Join(":", Enumerable.Range(0, raw.Length / 2).Select(i => raw.Substring(i * 2, 2))).ToLowerInvariant();

        Assert.True(TlsCertificatePinning.IsValidSha256Thumbprint(formatted));
        Assert.True(TlsCertificatePinning.ValidatePinnedCertificate(cert, formatted));
    }

    [Fact]
    public void ValidatePinnedCertificate_RejectsDifferentCertificate()
    {
        using var certA = SelfSignedCertFactory.CreateDevelopmentCertificate("Server-A");
        using var certB = SelfSignedCertFactory.CreateDevelopmentCertificate("Server-B");
        var thumbA = TlsCertificatePinning.ComputeSha256Thumbprint(certA);

        Assert.False(TlsCertificatePinning.ValidatePinnedCertificate(certB, thumbA));
    }

    [Fact]
    public void ValidatePinnedCertificate_RejectsNullOrMalformedThumbprint()
    {
        using var cert = SelfSignedCertFactory.CreateDevelopmentCertificate();
        Assert.False(TlsCertificatePinning.ValidatePinnedCertificate(null, new string('A', 64)));
        Assert.False(TlsCertificatePinning.ValidatePinnedCertificate(cert, "not-a-valid-sha256"));
        Assert.False(TlsCertificatePinning.IsValidSha256Thumbprint("1234"));
    }
}
