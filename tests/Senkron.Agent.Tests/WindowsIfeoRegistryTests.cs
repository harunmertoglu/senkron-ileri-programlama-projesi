using System.Runtime.Versioning;
using Microsoft.Win32;
using Senkron.Agent.ApplicationControl;

namespace Senkron.Agent.Tests;

/// <summary>
/// Exercises the real registry adapter under a throwaway HKCU key instead of the
/// machine-wide HKLM Image File Execution Options key.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsIfeoRegistryTests : IDisposable
{
    private readonly string _basePath = @"Software\SenkronTests\IFEO-" + Guid.NewGuid().ToString("N");
    private readonly WindowsIfeoRegistry _registry;

    public WindowsIfeoRegistryTests()
    {
        Registry.CurrentUser.CreateSubKey(_basePath)!.Dispose();
        _registry = new WindowsIfeoRegistry(RegistryHive.CurrentUser, _basePath, [RegistryView.Default]);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_basePath, throwOnMissingSubKey: false);
        using var parent = Registry.CurrentUser.OpenSubKey(@"Software\SenkronTests");
        if (parent is { SubKeyCount: 0, ValueCount: 0 })
            Registry.CurrentUser.DeleteSubKey(@"Software\SenkronTests", throwOnMissingSubKey: false);
    }

    [Fact]
    public void BlockThenUnblock_RemovesKeySenkronCreated()
    {
        if (!OperatingSystem.IsWindows()) return;

        _registry.Block("chrome.exe", "notifier --blocked");
        Assert.Equal(new IfeoEntry("notifier --blocked", OwnedBySenkron: true), _registry.Read("chrome.exe"));
        Assert.Equal(["chrome.exe"], _registry.ListOwned());

        _registry.Unblock("chrome.exe");

        Assert.Null(_registry.Read("chrome.exe"));
        using var key = Registry.CurrentUser.OpenSubKey(_basePath + @"\chrome.exe");
        Assert.Null(key);
    }

    [Fact]
    public void Unblock_KeepsPreExistingKeyAndItsOtherValues()
    {
        if (!OperatingSystem.IsWindows()) return;
        using (var existing = Registry.CurrentUser.CreateSubKey(_basePath + @"\msedge.exe"))
            existing.SetValue("MitigationOptions", 42, RegistryValueKind.DWord);

        _registry.Block("msedge.exe", "notifier --blocked");
        _registry.Unblock("msedge.exe");

        using var key = Registry.CurrentUser.OpenSubKey(_basePath + @"\msedge.exe");
        Assert.NotNull(key);
        Assert.Equal(42, key.GetValue("MitigationOptions"));
        Assert.Null(key.GetValue("Debugger"));
        Assert.Empty(_registry.ListOwned());
    }

    [Fact]
    public void ForeignDebugger_IsReportedAsNotOwned_AndUnblockLeavesIt()
    {
        if (!OperatingSystem.IsWindows()) return;
        using (var foreign = Registry.CurrentUser.CreateSubKey(_basePath + @"\firefox.exe"))
            foreign.SetValue("Debugger", "vsjitdebugger.exe");

        Assert.Equal(new IfeoEntry("vsjitdebugger.exe", OwnedBySenkron: false), _registry.Read("firefox.exe"));

        _registry.Unblock("firefox.exe");

        Assert.Equal("vsjitdebugger.exe", _registry.Read("firefox.exe")?.Debugger);
    }

    [Fact]
    public void IsAvailable_TrueForWritableBaseKey()
    {
        if (!OperatingSystem.IsWindows()) return;

        Assert.True(_registry.IsAvailable(out var detail), detail);
    }
}
