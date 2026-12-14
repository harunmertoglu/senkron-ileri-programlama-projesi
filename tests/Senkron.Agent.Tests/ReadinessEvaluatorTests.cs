using Senkron.Shared.Contracts;
using Senkron.Shared.Models;

namespace Senkron.Agent.Tests;

public sealed class ReadinessEvaluatorTests
{
    private static DeviceHeartbeat Heartbeat(
        int protocol = SenkronProtocol.Version,
        bool admin = true,
        bool firewall = true,
        bool launchBlocking = true,
        string? warning = null) => new()
    {
        ProtocolVersion = protocol,
        AgentBuild = "1.0.0+abcdef1234567",
        Readiness = new DeviceReadiness
        {
            IsRunningAsAdministrator = admin,
            FirewallApiAvailable = firewall,
            LaunchBlockingAvailable = launchBlocking,
            WmiAvailable = true,
            ReadinessWarning = warning
        }
    };

    [Fact]
    public void Offline_OrNoHeartbeat_HasNoReadiness()
    {
        Assert.Null(ReadinessEvaluator.Evaluate(Heartbeat(), isOnline: false));
        Assert.Null(ReadinessEvaluator.Evaluate(null, isOnline: true));
    }

    [Fact]
    public void AllChecksPass_IsReady()
    {
        var summary = ReadinessEvaluator.Evaluate(Heartbeat(), isOnline: true)!;

        Assert.True(summary.IsReady);
        Assert.Equal("Hazır", summary.Label);
    }

    [Fact]
    public void AgentFromBeforeProtocolVersioning_AsksToUpdateStudent()
    {
        // Agents built before this change send no protocol version (0).
        var summary = ReadinessEvaluator.Evaluate(Heartbeat(protocol: 0), isOnline: true)!;

        Assert.False(summary.IsReady);
        Assert.Equal("Agent eski", summary.Label);
        Assert.Contains("ogrenci-guncelle", summary.Detail);
    }

    [Fact]
    public void AgentNewerThanPanel_AsksToUpdateTeacherPanel()
    {
        var summary = ReadinessEvaluator.Evaluate(Heartbeat(protocol: SenkronProtocol.Version + 1), isOnline: true)!;

        Assert.False(summary.IsReady);
        Assert.Equal("Panel eski", summary.Label);
        Assert.Contains("ogretmen-baslat", summary.Detail);
    }

    [Fact]
    public void FailedCheck_IsNamed_WithAgentDetail()
    {
        var summary = ReadinessEvaluator.Evaluate(
            Heartbeat(launchBlocking: false, warning: "Another program already controls the launch of chrome.exe."),
            isOnline: true)!;

        Assert.False(summary.IsReady);
        Assert.Equal("Hazır değil", summary.Label);
        Assert.Contains("Açılış engelleme", summary.Detail);
        Assert.Contains("chrome.exe", summary.Detail);
        Assert.DoesNotContain("Yönetici yetkisi yok", summary.Detail);
    }
}
