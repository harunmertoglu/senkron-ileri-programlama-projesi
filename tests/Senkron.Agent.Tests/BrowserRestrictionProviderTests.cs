using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Senkron.Agent.ApplicationControl;
using Senkron.Agent.Configuration;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Agent.Tests;

public sealed class BrowserRestrictionProviderTests
{
    private const string Notifier = "\"Senkron.Tray.exe\" --blocked";
    private readonly FakeIfeoRegistry _registry = new();
    private readonly AgentOptions _options = new() { AllowWmiFallback = true };

    private BrowserRestrictionProvider CreateProvider() => new(
        new NullTray(),
        NullLogger<BrowserRestrictionProvider>.Instance,
        Options.Create(_options),
        new LaunchBlocker(_registry, Notifier),
        new EmptyProcessSnapshot());

    [Fact]
    public async Task Apply_BlocksBrowserLaunches_AndReportsLaunchBlockingMode()
    {
        var result = await CreateProvider().ApplyRestrictionsAsync(["chrome.exe", "msedge"], 5);

        Assert.True(result.Success, result.Message);
        Assert.Equal(AppRestrictionMode.LaunchBlocking, result.ActiveMode);
        Assert.Equal(["chrome.exe", "msedge.exe"], _registry.ListOwned().Order());
    }

    [Fact]
    public async Task Apply_FallsBackToWmi_WhenLaunchBlockingUnavailable()
    {
        _registry.Available = false;

        var result = await CreateProvider().ApplyRestrictionsAsync(["chrome.exe"], 5);

        Assert.True(result.Success, result.Message);
        Assert.Equal(AppRestrictionMode.WmiProcessMonitor, result.ActiveMode);
    }

    [Fact]
    public async Task Apply_Fails_WhenLaunchBlockingUnavailable_AndWmiFallbackDisabled()
    {
        _registry.Available = false;
        _options.AllowWmiFallback = false;

        var result = await CreateProvider().ApplyRestrictionsAsync(["chrome.exe"], 5);

        Assert.False(result.Success);
    }

    [Fact]
    public async Task Apply_RejectsUnsupportedApplication_WithoutTouchingRegistry()
    {
        var result = await CreateProvider().ApplyRestrictionsAsync(["explorer.exe"], 5);

        Assert.False(result.Success);
        Assert.Empty(_registry.ListOwned());
    }

    [Fact]
    public async Task Clear_RemovesLaunchBlocks_EvenAfterAgentRestart()
    {
        await CreateProvider().ApplyRestrictionsAsync(["chrome.exe", "msedge.exe"], 5);

        var result = await CreateProvider().ClearRestrictionsAsync();

        Assert.True(result.Success, result.Message);
        Assert.Empty(_registry.ListOwned());
    }

    [Fact]
    public async Task CheckAvailability_ReportsLaunchBlockingAndWmi()
    {
        var (launchBlocking, wmi) = await CreateProvider().CheckAvailabilityAsync();

        Assert.True(launchBlocking);
        Assert.True(wmi);
    }

    private sealed class EmptyProcessSnapshot : IProcessSnapshotSource
    {
        public IReadOnlyList<ObservedProcess> Take() => [];
    }

    private sealed class NullTray : ITrayNotifier
    {
        public Task NotifyAsync(TrayNotification notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
