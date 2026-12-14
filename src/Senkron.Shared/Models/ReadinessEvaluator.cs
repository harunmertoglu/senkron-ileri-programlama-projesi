using Senkron.Shared.Contracts;

namespace Senkron.Shared.Models;

/// <param name="IsReady">Device can enforce an exam policy.</param>
/// <param name="Label">Short text for the panel's readiness column.</param>
/// <param name="Detail">What is wrong and what to do (panel tooltip).</param>
public sealed record ReadinessSummary(bool IsReady, string Label, string Detail);

/// <summary>
/// Turns an agent heartbeat into the panel's readiness text. Version mismatches are reported
/// first, because an outdated agent or panel cannot report readiness the other side understands.
/// </summary>
public static class ReadinessEvaluator
{
    public static ReadinessSummary? Evaluate(DeviceHeartbeat? heartbeat, bool isOnline)
    {
        if (!isOnline || heartbeat is null)
            return null;

        var build = string.IsNullOrWhiteSpace(heartbeat.AgentBuild) ? "bilinmiyor" : heartbeat.AgentBuild;

        if (heartbeat.ProtocolVersion < SenkronProtocol.Version)
            return new(false, "Agent eski",
                $"Öğrenci Agent'ı eski sürüm (protokol {heartbeat.ProtocolVersion}, panel {SenkronProtocol.Version}). "
                + @"Öğrenci laptopunda: git pull, ardından .\ogrenci-guncelle");

        if (heartbeat.ProtocolVersion > SenkronProtocol.Version)
            return new(false, "Panel eski",
                $"Panel, öğrenci Agent'ından eski (protokol {SenkronProtocol.Version}, Agent {heartbeat.ProtocolVersion}). "
                + @"Öğretmen laptopunda: git pull, ardından .\ogretmen-baslat");

        var readiness = heartbeat.Readiness;
        var problems = new List<string>();
        if (!readiness.IsRunningAsAdministrator)
            problems.Add("Yönetici yetkisi yok: Agent hizmeti yönetici olarak çalışmıyor.");
        if (!readiness.FirewallApiAvailable)
            problems.Add("Güvenlik duvarı: Windows Firewall API'sine erişilemiyor.");
        if (!readiness.LaunchBlockingAvailable)
            problems.Add("Açılış engelleme: kısıtlı uygulamaların açılışı engellenemiyor.");

        if (problems.Count == 0)
        {
            var wmi = readiness.WmiAvailable ? "açık" : "kapalı";
            return new(true, "Hazır", $"Yönetici, güvenlik duvarı ve açılış engelleme hazır. WMI güvenlik ağı: {wmi}. Agent: {build}");
        }

        if (!string.IsNullOrWhiteSpace(readiness.ReadinessWarning))
            problems.Add("Agent ayrıntısı: " + readiness.ReadinessWarning);
        problems.Add("Agent: " + build);
        return new(false, "Hazır değil", string.Join(Environment.NewLine, problems));
    }
}
