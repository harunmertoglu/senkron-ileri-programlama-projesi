using System.Net.Http.Json;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Senkron.Agent.Security;
using Senkron.Agent.Storage;
using Senkron.Shared.Contracts;
using Senkron.Shared.Models;

namespace Senkron.Agent.Services;

public sealed class PairingClient
{
    private readonly IAgentIdentityStore _identityStore;
    private readonly ILogger<PairingClient> _logger;

    public PairingClient(IAgentIdentityStore identityStore, ILogger<PairingClient> logger)
    {
        _identityStore = identityStore;
        _logger = logger;
    }

    public async Task<(bool Success, string Message, AgentIdentity? Identity)> PairAsync(
        string serverUrl,
        string pairingCode,
        string? expectedThumbprintSha256 = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serverUrl) || !Uri.TryCreate(serverUrl, UriKind.Absolute, out var parsedUri))
            return (false, "Invalid server URL. Example: https://192.168.1.10:5443", null);

        if (!string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return (false, "Server URL must use HTTPS (TLS is required).", null);

        if (string.IsNullOrWhiteSpace(pairingCode))
            return (false, "Pairing code cannot be empty.", null);

        using var handler = TlsCertificatePinning.CreatePairingHttpMessageHandler(
            expectedThumbprintSha256,
            out var getObservedThumbprint);

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri(serverUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(15)
        };

        var request = new PairingRequest
        {
            PairingCode = pairingCode.Trim(),
            MachineName = Environment.MachineName,
            OsVersion = Environment.OSVersion.VersionString,
            AgentVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "1.0.0"
        };

        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                SenkronRoutes.PairEndpoint.TrimStart('/'),
                request,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                PairingResponse? errorPayload = null;
                try
                {
                    errorPayload = await response.Content.ReadFromJsonAsync<PairingResponse>(cancellationToken: cancellationToken);
                }
                catch
                {
                    // Server may return an empty 401/403 body without JSON.
                }

                var err = errorPayload?.ErrorMessage ?? (response.StatusCode == System.Net.HttpStatusCode.Unauthorized
                    ? "HTTP 401 (Geçersiz veya süresi dolmuş eşleştirme kodu — Panelden yeni kod üretip tekrar deneyin)"
                    : $"HTTP {(int)response.StatusCode}");
                return (false, $"Pairing rejected by server: {err}", null);
            }

            var payload = await response.Content.ReadFromJsonAsync<PairingResponse>(cancellationToken: cancellationToken);
            if (payload is null || !payload.Success)
            {
                var err = payload?.ErrorMessage ?? $"HTTP {(int)response.StatusCode}";
                return (false, $"Pairing rejected by server: {err}", null);
            }

            var observedThumbprint = getObservedThumbprint();
            if (!TlsCertificatePinning.IsValidSha256Thumbprint(observedThumbprint))
                return (false, "Server did not present a valid TLS certificate for pinning.", null);

            if (!string.IsNullOrWhiteSpace(payload.ServerThumbprintSha256))
            {
                var reported = TlsCertificatePinning.NormalizeThumbprint(payload.ServerThumbprintSha256);
                if (!string.Equals(reported, observedThumbprint, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "TLS thumbprint mismatch between handshake certificate and server payload.", null);
                }
            }

            if (string.IsNullOrWhiteSpace(payload.DeviceId) || string.IsNullOrWhiteSpace(payload.DeviceToken))
                return (false, "Server response did not include DeviceId and DeviceToken.", null);

            var identity = new AgentIdentity
            {
                DeviceId = payload.DeviceId,
                DeviceToken = payload.DeviceToken,
                ServerUrl = serverUrl.TrimEnd('/'),
                ServerThumbprintSha256 = observedThumbprint!,
                PairedAtUtc = DateTimeOffset.UtcNow,
                IsRevoked = false
            };

            await _identityStore.SaveAsync(identity, cancellationToken);
            _logger.LogInformation(
                "Paired device {DeviceId} with server {ServerUrl}. Pinned cert SHA-256: {Thumbprint}",
                identity.DeviceId,
                identity.ServerUrl,
                identity.ServerThumbprintSha256);

            return (true, $"Paired successfully as {identity.DeviceId}.", identity);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Pairing request failed for {ServerUrl}.", serverUrl);
            return (false, $"Pairing failed: {ex.Message}", null);
        }
    }
}
