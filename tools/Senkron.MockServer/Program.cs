using System.Net;
using Microsoft.AspNetCore.SignalR;
using Senkron.MockServer;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

var port = 5443;
for (var i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--port" && int.TryParse(args[i + 1], out var parsed))
        port = parsed;
}

var app = MockServerAppBuilder.Build(args, port, IPAddress.Any);
var state = app.Services.GetRequiredService<MockServerState>();
var hub = app.Services.GetRequiredService<IHubContext<MockSenkronHub, ISenkronClient>>();

var initialCode = state.GeneratePairingCode();

await app.StartAsync();

Console.WriteLine("============================================================");
Console.WriteLine("  Senkron.MockServer (Kişi 3 Bağımsız Test Sunucusu)");
Console.WriteLine("============================================================");
Console.WriteLine($"  Listen Port       : https://0.0.0.0:{port}");
Console.WriteLine($"  TLS SHA-256       : {state.ServerThumbprintSha256}");
Console.WriteLine($"  Initial Pair Code : {initialCode}");
Console.WriteLine("============================================================");
Console.WriteLine("Komutlar: pair | list | restrict <deviceId|all> [dakika] | normal <deviceId|all> | revoke <deviceId> | events | quit");

var policyVersion = 0;
var activeSessionId = $"session-{DateTimeOffset.UtcNow:yyyyMMdd-HHmm}";

while (true)
{
    Console.Write("mock> ");
    var line = Console.ReadLine();
    if (line is null)
    {
        await app.WaitForShutdownAsync();
        break;
    }

    var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (parts.Length == 0) continue;

    var cmd = parts[0].ToLowerInvariant();
    if (cmd is "quit" or "exit")
    {
        await app.StopAsync();
        break;
    }

    switch (cmd)
    {
        case "pair":
            Console.WriteLine($"Yeni tek kullanımlık eşleştirme kodu (10 dk): {state.GeneratePairingCode()}");
            break;

        case "list":
            if (state.Devices.IsEmpty)
            {
                Console.WriteLine("Kayıtlı cihaz yok.");
            }
            else
            {
                foreach (var d in state.Devices.Values)
                {
                    var online = d.ConnectionId is not null ? "ONLINE" : "OFFLINE";
                    var mode = d.LastHeartbeat?.CurrentPolicy.ModeName ?? "?";
                    var net = d.LastHeartbeat?.CurrentPolicy.InternetAllowed.ToString() ?? "?";
                    Console.WriteLine($"  - {d.DeviceId} [{online}] mode={mode} internet={net} revoked={d.IsRevoked}");
                }
            }
            break;

        case "restrict":
        {
            if (parts.Length < 2)
            {
                Console.WriteLine("Kullanım: restrict <deviceId|all> [dakika]");
                break;
            }

            var target = parts[1];
            var minutes = parts.Length >= 3 && int.TryParse(parts[2], out var m) ? m : 15;
            policyVersion++;
            var targets = ResolveTargets(state, target);

            foreach (var d in targets)
            {
                var policyCmd = new PolicyCommand
                {
                    TargetDeviceId = d.DeviceId,
                    SessionId = activeSessionId,
                    PolicyVersion = policyVersion,
                    CommandValidUntilUtc = DateTimeOffset.UtcNow.AddMinutes(5),
                    DesiredPolicy = new PolicyState
                    {
                        ModeName = "Sınav",
                        ModeType = PolicyModeType.Exam,
                        InternetAllowed = false,
                        BlockedApplications = ["chrome.exe", "msedge.exe"],
                        PolicyVersion = policyVersion,
                        SessionId = activeSessionId,
                        ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(minutes)
                    }
                };

                state.DesiredPolicyByDevice[d.DeviceId] = policyCmd;
                if (d.ConnectionId is not null)
                {
                    await hub.Clients.Client(d.ConnectionId).ApplyPolicyAsync(policyCmd);
                    Console.WriteLine($"Gönderildi -> {d.DeviceId} (cmd={policyCmd.CommandId}, süre={minutes}dk)");
                }
                else
                {
                    Console.WriteLine($"Çevrimdışı (yeniden bağlanınca senkronize olacak) -> {d.DeviceId}");
                }
            }
            break;
        }

        case "normal":
        {
            if (parts.Length < 2)
            {
                Console.WriteLine("Kullanım: normal <deviceId|all>");
                break;
            }

            var target = parts[1];
            var targets = ResolveTargets(state, target);
            foreach (var d in targets)
            {
                state.DesiredPolicyByDevice.TryRemove(d.DeviceId, out _);
                if (d.ConnectionId is not null)
                {
                    var cmdId = Guid.NewGuid();
                    await hub.Clients.Client(d.ConnectionId).RevertToNormalAsync(cmdId, activeSessionId);
                    Console.WriteLine($"Normal mod gönderildi -> {d.DeviceId} (cmd={cmdId})");
                }
            }
            activeSessionId = $"session-{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}";
            break;
        }

        case "revoke":
        {
            if (parts.Length < 2 || !state.Devices.TryGetValue(parts[1], out var dev))
            {
                Console.WriteLine("Cihaz bulunamadı.");
                break;
            }

            state.Devices[dev.DeviceId] = dev with { IsRevoked = true };
            if (dev.ConnectionId is not null)
                await hub.Clients.Client(dev.ConnectionId).RevokeDeviceAsync("Revoked from MockServer console.");
            Console.WriteLine($"Yetki iptal edildi: {dev.DeviceId}");
            break;
        }

        case "events":
            foreach (var ev in state.ReceivedEvents.TakeLast(20))
                Console.WriteLine($"  [{ev.OccurredAtUtc:HH:mm:ss}] {ev.DeviceId} | {ev.EventType} | {ev.Summary}");
            break;

        default:
            Console.WriteLine("Komutlar: pair | list | restrict <deviceId|all> [dakika] | normal <deviceId|all> | revoke <deviceId> | events | quit");
            break;
    }
}

static List<RegisteredDevice> ResolveTargets(MockServerState state, string target) =>
    string.Equals(target, "all", StringComparison.OrdinalIgnoreCase)
        ? state.Devices.Values.Where(d => !d.IsRevoked).ToList()
        : state.Devices.TryGetValue(target, out var single) ? [single] : [];
