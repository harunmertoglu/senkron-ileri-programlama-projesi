using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;
using Senkron.Agent.ApplicationControl;
using Senkron.Agent.Firewall;
using Senkron.Agent.Services;
using Senkron.Agent.Storage;
using Senkron.Agent.Workers;
using Senkron.Shared.Contracts;

var cliArgs = args;

// CLI commands: --pair, --recover, --status, --test-firewall, --help
if (cliArgs.Length > 0 && cliArgs[0].StartsWith("--", StringComparison.Ordinal))
{
    var exitCode = await RunCliCommandAsync(cliArgs);
    return exitCode;
}

var builder = Host.CreateApplicationBuilder(cliArgs);

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "SenkronAgent";
});

ConfigureAgentServices(builder.Services, builder.Configuration);
builder.Services.AddHostedService<SessionDeadlineWorker>();
builder.Services.AddHostedService<BrowserActivityWorker>();
builder.Services.AddHostedService<AgentConnectionWorker>();

var host = builder.Build();
await host.RunAsync();
return 0;

static void ConfigureAgentServices(IServiceCollection services, IConfiguration configuration)
{
    services.Configure<AgentOptions>(configuration.GetSection(AgentOptions.SectionName));
    services.AddSingleton(TimeProvider.System);
    services.AddSingleton<IAgentIdentityStore, FileAgentIdentityStore>();
    services.AddSingleton<IAgentStateStore, FileAgentStateStore>();
    services.AddSingleton<PairingClient>();
    services.AddSingleton<ServerAddressChanger>();
    services.AddSingleton<IManagementConnectivityProbe, HttpManagementConnectivityProbe>();

    // Kişi 4 providers: IFEO launch blocking + WMI safety net, student notifications and durable event queue
    services.AddSingleton<IIfeoRegistry>(_ => OperatingSystem.IsWindows()
        ? WindowsIfeoRegistry.ForLocalMachine()
        : new UnsupportedIfeoRegistry());
    services.AddSingleton(sp => new LaunchBlocker(
        sp.GetRequiredService<IIfeoRegistry>(),
        sp.GetRequiredService<IOptions<AgentOptions>>().Value.ResolveBlockedAppNotifierCommand()));
    services.AddSingleton<IProcessSnapshotSource, WmiProcessSnapshotSource>();
    services.AddSingleton<IAppRestrictionProvider, BrowserRestrictionProvider>();
    services.AddSingleton<ITrayNotifier, PipeTrayNotifier>();
    services.AddSingleton<IEventCollector, SqliteEventCollector>();

    // Kişi 3 Windows Defender Firewall provider (falls back to Simulated on non-Windows or when configured)
    services.AddSingleton<IFirewallComAdapter, WindowsComFirewallAdapter>();
    services.AddSingleton<INetworkPolicyProvider>(sp =>
    {
        var opts = sp.GetRequiredService<IOptions<AgentOptions>>().Value;
        if (!OperatingSystem.IsWindows() || opts.UseSimulatedFirewall)
        {
            return new SimulatedNetworkPolicyProvider(sp.GetRequiredService<ILogger<SimulatedNetworkPolicyProvider>>());
        }

        return new WindowsFirewallNetworkPolicyProvider(
            sp.GetRequiredService<IFirewallComAdapter>(),
            sp.GetRequiredService<IOptions<AgentOptions>>(),
            sp.GetRequiredService<ILogger<WindowsFirewallNetworkPolicyProvider>>());
    });

    services.AddSingleton<PolicyOrchestrator>();
}

static async Task<int> RunCliCommandAsync(string[] cliArgs)
{
    var cmd = cliArgs[0].ToLowerInvariant();
    if (cmd is "--help" or "-h")
    {
        PrintHelp();
        return 0;
    }

    var builder = Host.CreateApplicationBuilder();
    builder.Logging.SetMinimumLevel(LogLevel.Information);
    ConfigureAgentServices(builder.Services, builder.Configuration);

    var dataDir = GetArg(cliArgs, "--data-dir");
    if (!string.IsNullOrWhiteSpace(dataDir))
    {
        builder.Services.PostConfigure<AgentOptions>(o => o.DataDirectory = dataDir);
    }

    using var host = builder.Build();
    var sp = host.Services;

    switch (cmd)
    {
        case "--pair":
        {
            var server = GetArg(cliArgs, "--server");
            var code = GetArg(cliArgs, "--code");
            var thumbprint = GetArg(cliArgs, "--thumbprint");

            if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(code))
            {
                Console.Error.WriteLine("Usage: Senkron.Agent --pair --server https://<ip>:<port> --code <CODE> [--thumbprint <SHA256>]");
                return 2;
            }

            var pairing = sp.GetRequiredService<PairingClient>();
            var (ok, message, identity) = await pairing.PairAsync(server, code, thumbprint);
            Console.WriteLine(message);
            if (ok && identity is not null)
            {
                Console.WriteLine($"DeviceId   : {identity.DeviceId}");
                Console.WriteLine($"ServerUrl  : {identity.ServerUrl}");
                Console.WriteLine($"PinnedCert : {identity.ServerThumbprintSha256}");
                return 0;
            }

            return 1;
        }

        case "--set-server":
        {
            var address = GetArg(cliArgs, "--set-server");
            if (string.IsNullOrWhiteSpace(address))
            {
                Console.Error.WriteLine("Usage: Senkron.Agent --set-server <ip | https://ip:port>");
                return 2;
            }

            var result = await sp.GetRequiredService<ServerAddressChanger>().ChangeAsync(address);
            Console.WriteLine(result.Message);
            // 0 = changed, 3 = already at that address (nothing to restart), 1 = refused.
            return !result.Success ? 1 : result.Changed ? 0 : 3;
        }

        case "--recover":
        {
            Console.WriteLine("Running local administrator recovery (no server required)...");
            var orchestrator = sp.GetRequiredService<PolicyOrchestrator>();
            var result = await orchestrator.LocalAdminRecoverAsync();
            Console.WriteLine($"Recovery status : {result.Status}");
            Console.WriteLine($"Network         : {result.NetworkMessage}");
            Console.WriteLine($"Applications    : {result.AppRestrictionMessage}");
            return result.NetworkApplied ? 0 : 1;
        }

        case "--status":
        {
            var identityStore = sp.GetRequiredService<IAgentIdentityStore>();
            var orchestrator = sp.GetRequiredService<PolicyOrchestrator>();
            var identity = await identityStore.LoadAsync();
            var hb = await orchestrator.BuildHeartbeatAsync();

            Console.WriteLine("=== Senkron.Agent Status ===");
            Console.WriteLine($"OS              : {Environment.OSVersion}");
            Console.WriteLine($"Paired          : {(identity?.IsComplete == true ? "Yes" : "No")}");
            if (identity is not null)
            {
                Console.WriteLine($"DeviceId        : {identity.DeviceId}");
                Console.WriteLine($"ServerUrl       : {identity.ServerUrl}");
                Console.WriteLine($"Revoked         : {identity.IsRevoked}");
            }
            Console.WriteLine($"Agent Build     : {hb.AgentBuild} (protocol {hb.ProtocolVersion})");
            Console.WriteLine($"Admin Privilege : {hb.Readiness.IsRunningAsAdministrator}");
            Console.WriteLine($"Firewall Ready  : {hb.Readiness.FirewallApiAvailable}");
            Console.WriteLine($"Launch Blocking : {hb.Readiness.LaunchBlockingAvailable}");
            Console.WriteLine($"WMI Safety Net  : {hb.Readiness.WmiAvailable}");
            Console.WriteLine($"READY FOR EXAM  : {hb.Readiness.IsReadyForExam}");
            Console.WriteLine($"Current Mode    : {hb.CurrentPolicy.ModeName} (v{hb.CurrentPolicy.PolicyVersion})");
            Console.WriteLine($"InternetAllowed : {hb.CurrentPolicy.InternetAllowed}");
            Console.WriteLine($"ExpiresAtUtc    : {hb.CurrentPolicy.ExpiresAtUtc?.ToString("O") ?? "None"}");
            Console.WriteLine($"UnverifiedState : {hb.HasUnverifiedRestrictions}");
            if (!string.IsNullOrWhiteSpace(hb.Readiness.ReadinessWarning))
                Console.WriteLine($"Warning         : {hb.Readiness.ReadinessWarning}");
            return 0;
        }

        case "--test-firewall":
        {
            var serverIp = GetArg(cliArgs, "--server-ip");
            var portStr = GetArg(cliArgs, "--port") ?? "5443";
            var durationStr = GetArg(cliArgs, "--duration") ?? "30";

            if (string.IsNullOrWhiteSpace(serverIp) || !int.TryParse(portStr, out var port) || !int.TryParse(durationStr, out var durationSec))
            {
                Console.Error.WriteLine("Usage: Senkron.Agent --test-firewall --server-ip <ip> [--port 5443] [--duration 30]");
                return 2;
            }

            var fw = sp.GetRequiredService<INetworkPolicyProvider>();
            var (avail, detail) = await fw.CheckAvailabilityAsync();
            Console.WriteLine($"Firewall provider check: available={avail} ({detail})");
            if (!avail)
                return 1;

            var opts = new NetworkRestrictionOptions
            {
                ManagementServerAddresses = serverIp.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                ManagementServerPort = port,
                AllowDns = true,
                AllowDhcp = true
            };

            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cts.Cancel();
            };

            Console.WriteLine($"Applying internet restriction (allowing {serverIp}:{port} + DNS/DHCP)...");
            var applyRes = await fw.RestrictToManagementOnlyAsync(opts);
            Console.WriteLine($"Apply result: success={applyRes.Success}, verified={applyRes.Verified} — {applyRes.Message}");
            if (!applyRes.Success)
                return 1;

            try
            {
                Console.WriteLine($"Restriction ACTIVE for {durationSec}s. Test browsing / ping / management connection now (Ctrl+C to revert early)...");
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(durationSec, 1, 600)), cts.Token);
            }
            catch (OperationCanceledException)
            {
                Console.WriteLine("Interrupted — reverting immediately...");
            }
            finally
            {
                var revertRes = await fw.RestoreNormalAsync();
                Console.WriteLine($"Revert result: success={revertRes.Success}, verified={revertRes.Verified} — {revertRes.Message}");
            }

            return 0;
        }

        default:
            Console.Error.WriteLine($"Unknown option: {cliArgs[0]}");
            PrintHelp();
            return 2;
    }
}

static string? GetArg(string[] cliArgs, string flag)
{
    for (var i = 0; i < cliArgs.Length - 1; i++)
    {
        if (string.Equals(cliArgs[i], flag, StringComparison.OrdinalIgnoreCase))
            return cliArgs[i + 1];
    }

    return null;
}

static void PrintHelp()
{
    Console.WriteLine("""
        Senkron.Agent — Öğrenci Bilgisayarı Yönetim Hizmeti (Kişi 3)

        Kullanım:
          Senkron.Agent                                                   Hizmet / konsol modunda çalıştırır
          Senkron.Agent --pair --server <https://ip:port> --code <KOD>    Tek kullanımlık kod ile eşleştirir ve TLS sertifikasını pinler
          Senkron.Agent --set-server <ip | https://ip:port>               Öğretmenin IP'si değiştiyse eşleştirmeyi koruyarak yeni adrese taşır (sertifika doğrulanır)
          Senkron.Agent --status                                          Cihaz kimliği, hazırlık ve aktif politika durumunu gösterir
          Senkron.Agent --recover                                         Sunucuya ihtiyaç duymadan tüm Senkron kısıtlamalarını geri alır
          Senkron.Agent --test-firewall --server-ip <ip> [--port 5443] [--duration 30]
                                                                          Bağımsız Windows Defender Firewall kısıtlama ve geri alma testi yapar
        """);
}
