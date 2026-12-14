using Microsoft.Extensions.Logging;
using Senkron.Agent.Security;
using Senkron.Agent.Storage;
using Senkron.Shared.Contracts;

namespace Senkron.Agent.Services;

public sealed record ServerAddressChangeResult(bool Success, string Message, bool Changed = false);

/// <summary>
/// Moves an already paired agent to the teacher panel's new address (e.g. the hotspot gave the
/// teacher laptop another IP). The pairing and the pinned certificate stay; the new address is
/// saved only after the server there proves it holds that same pinned certificate.
/// </summary>
public sealed class ServerAddressChanger(IAgentIdentityStore identityStore, ILogger<ServerAddressChanger> logger)
{
    public const int DefaultPort = 5443;
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Accepts "192.168.1.30", "192.168.1.30:6000" or "https://192.168.1.30:5443"; null if invalid.</summary>
    public static string? Normalize(string? input)
    {
        var text = input?.Trim() ?? string.Empty;
        if (text.Length == 0)
            return null;
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "https://" + text;

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.AbsolutePath != "/"
            || !string.IsNullOrEmpty(uri.Query)
            || uri.HostNameType is UriHostNameType.Unknown or UriHostNameType.Basic)
            return null;

        var port = uri.IsDefaultPort && !text.Contains($":{uri.Port}", StringComparison.Ordinal) ? DefaultPort : uri.Port;
        return $"https://{uri.Host}:{port}";
    }

    public async Task<ServerAddressChangeResult> ChangeAsync(string newAddress, CancellationToken cancellationToken = default)
    {
        var serverUrl = Normalize(newAddress);
        if (serverUrl is null)
            return new(false, $"Gecersiz adres: '{newAddress}'. Ornek: 192.168.1.30 veya https://192.168.1.30:5443");

        var identity = await identityStore.LoadAsync(cancellationToken);
        if (identity is null || !identity.IsComplete)
            return new(false, "Bu bilgisayar eslestirilmemis; once ogrenci-katil ile eslestirin.");

        if (string.Equals(identity.ServerUrl.TrimEnd('/'), serverUrl, StringComparison.OrdinalIgnoreCase))
            return new(true, $"Adres zaten {serverUrl}; degisiklik gerekmedi.", Changed: false);

        try
        {
            using var handler = TlsCertificatePinning.CreatePinnedHttpMessageHandler(identity.ServerThumbprintSha256);
            using var client = new HttpClient(handler) { Timeout = ProbeTimeout };
            using var response = await client.GetAsync(
                new Uri(new Uri(serverUrl + "/"), SenkronRoutes.HealthEndpoint.TrimStart('/')), cancellationToken);
            if (!response.IsSuccessStatusCode)
                return new(false, $"{serverUrl} yanit verdi ama Senkron paneli degil (HTTP {(int)response.StatusCode}). Adres degistirilmedi.");
        }
        catch (HttpRequestException ex) when (ex.InnerException is System.Security.Authentication.AuthenticationException)
        {
            return new(false, $"{serverUrl} adresindeki sunucunun sertifikasi eslestirilen ogretmen panelininki degil. Adres degistirilmedi.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new(false, $"{serverUrl} adresine ulasilamadi ({ex.Message}). Ogretmen paneli acik mi, IP dogru mu? Adres degistirilmedi.");
        }

        var oldUrl = identity.ServerUrl;
        await identityStore.SaveAsync(identity with { ServerUrl = serverUrl }, cancellationToken);
        logger.LogInformation("Management server address changed from {OldUrl} to {NewUrl} (pinned certificate verified).",
            oldUrl, serverUrl);
        return new(true, $"Sunucu adresi {oldUrl} -> {serverUrl} olarak degistirildi; eslestirme ve sertifika korundu.", Changed: true);
    }
}
