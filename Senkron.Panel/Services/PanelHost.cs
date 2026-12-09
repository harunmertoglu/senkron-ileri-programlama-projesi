using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Senkron.Server;

namespace Senkron.Panel.Services;

internal sealed class PanelHost(WebApplication app, X509Certificate2 certificate, string serverUrl) : IAsyncDisposable
{
    public IServiceProvider Services => app.Services;
    public string ServerUrl { get; } = serverUrl;
    public string CertificateFingerprint => certificate.GetCertHashString(HashAlgorithmName.SHA256);

    public static async Task<PanelHost> StartAsync()
    {
        const int port = 5443;
        var bind = Environment.GetEnvironmentVariable("SENKRON_BIND_ADDRESS");
        var address = IPAddress.Loopback;
        if (!string.IsNullOrWhiteSpace(bind)
            && (!IPAddress.TryParse(bind, out address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)))
            throw new InvalidOperationException("SENKRON_BIND_ADDRESS öğretmen bilgisayarının bir yerel IP adresi olmalı.");

        var certificate = LoadCertificate(address);
        WebApplication? app = null;
        try
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
            builder.WebHost.ConfigureKestrel(options => options.Listen(address, port, listener =>
            {
                listener.Protocols = HttpProtocols.Http1AndHttp2;
                listener.UseHttps(certificate);
            }));
            builder.Services.AddSenkronServer();
            app = builder.Build();
            app.MapSenkronServer();
            _ = app.Services.GetRequiredService<DeviceRegistry>();
            await app.StartAsync().ConfigureAwait(false);

            var url = new UriBuilder(Uri.UriSchemeHttps, address.ToString(), port).Uri.GetLeftPart(UriPartial.Authority);
            return new PanelHost(app, certificate, url);
        }
        catch
        {
            if (app is not null)
                await app.DisposeAsync().ConfigureAwait(false);
            certificate.Dispose();
            throw;
        }
    }

    private static X509Certificate2 LoadCertificate(IPAddress address)
    {
        const string subject = "CN=Senkron Management TLS";
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);

        var matches = store.Certificates.Find(X509FindType.FindBySubjectDistinguishedName, subject, validOnly: false);
        var now = DateTime.Now;
        var certificate = matches.Cast<X509Certificate2>()
            .Where(cert => cert.HasPrivateKey && cert.NotBefore <= now && now < cert.NotAfter)
            .OrderByDescending(cert => cert.NotAfter).FirstOrDefault();

        foreach (var other in matches)
        {
            if (!ReferenceEquals(other, certificate))
                other.Dispose();
        }
        if (certificate is not null)
            return certificate;

        using var key = RSA.Create(2048);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, critical: false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(address);
        san.AddDnsName("localhost");
        request.CertificateExtensions.Add(san.Build());

        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(2));
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var pfx = generated.Export(X509ContentType.Pfx, password);
        try
        {
            var imported = X509CertificateLoader.LoadPkcs12(pfx, password,
                X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet);
            try
            {
                store.Add(imported);
                return imported;
            }
            catch
            {
                imported.Dispose();
                throw;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pfx);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await app.StopAsync(timeout.Token).ConfigureAwait(false);
            }
            finally
            {
                await app.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            certificate.Dispose();
        }
    }
}
