using Senkron.Agent.ApplicationControl;

namespace Senkron.Agent.Tests;

public sealed class LaunchBlockerTests
{
    private const string Notifier = "\"C:\\Program Files\\Senkron\\Tray\\Senkron.Tray.exe\" --blocked";
    private readonly FakeIfeoRegistry _registry = new();

    private LaunchBlocker CreateBlocker() => new(_registry, Notifier);

    [Fact]
    public void Block_RedirectsEachExecutableToNotifier()
    {
        var result = CreateBlocker().Block(["chrome.exe", "msedge.exe"]);

        Assert.True(result.Success, result.Message);
        Assert.Equal(new IfeoEntry(Notifier, OwnedBySenkron: true), _registry.Read("chrome.exe"));
        Assert.Equal(new IfeoEntry(Notifier, OwnedBySenkron: true), _registry.Read("msedge.exe"));
    }

    [Fact]
    public void Block_RefusesExecutableWithForeignDebugger_AndChangesNothing()
    {
        _registry.SetForeign("firefox.exe", "vsjitdebugger.exe");

        var result = CreateBlocker().Block(["chrome.exe", "firefox.exe"]);

        Assert.False(result.Success);
        Assert.Contains("firefox.exe", result.Message);
        Assert.Null(_registry.Read("chrome.exe"));
        Assert.Equal(new IfeoEntry("vsjitdebugger.exe", OwnedBySenkron: false), _registry.Read("firefox.exe"));
    }

    [Fact]
    public void Block_WithNewList_RemovesExecutablesNoLongerRestricted()
    {
        var blocker = CreateBlocker();
        blocker.Block(["chrome.exe", "msedge.exe"]);

        var result = blocker.Block(["chrome.exe"]);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(_registry.Read("chrome.exe"));
        Assert.Null(_registry.Read("msedge.exe"));
    }

    [Fact]
    public void Block_FailsAndRollsBack_WhenRegistryWriteDoesNotStick()
    {
        _registry.IgnoreDebuggerWrites = true;

        var result = CreateBlocker().Block(["chrome.exe"]);

        Assert.False(result.Success);
        Assert.Empty(_registry.ListOwned());
    }

    [Fact]
    public void Block_RollsBackEarlierEntries_WhenARegistryWriteThrows()
    {
        _registry.ThrowOnBlockFor = "msedge.exe";

        var result = CreateBlocker().Block(["chrome.exe", "msedge.exe"]);

        Assert.False(result.Success);
        Assert.Contains("UnauthorizedAccessException", result.Message);
        Assert.Empty(_registry.ListOwned());
    }

    [Fact]
    public void Block_FailsCleanly_WhenRegistryUnavailable()
    {
        _registry.Available = false;

        var result = CreateBlocker().Block(["chrome.exe"]);

        Assert.False(result.Success);
        Assert.Contains("Administrator", result.Message);
        Assert.Empty(_registry.ListOwned());
    }

    [Fact]
    public void Unblock_RemovesOnlySenkronEntries_EvenFromANewInstanceAfterRestart()
    {
        _registry.SetForeign("notepad.exe", "C:\\Tools\\debugger.exe");
        CreateBlocker().Block(["chrome.exe", "msedge.exe"]);

        var result = CreateBlocker().Unblock();

        Assert.True(result.Success, result.Message);
        Assert.Empty(_registry.ListOwned());
        Assert.Equal(new IfeoEntry("C:\\Tools\\debugger.exe", OwnedBySenkron: false), _registry.Read("notepad.exe"));
    }

    [Fact]
    public void CheckAvailability_ReportsForeignDebuggerOnRestrictableExecutable()
    {
        _registry.SetForeign("msedge.exe", "other.exe");

        var (available, detail) = CreateBlocker().CheckAvailability(["chrome.exe", "msedge.exe"]);

        Assert.False(available);
        Assert.Contains("msedge.exe", detail);
    }

    [Fact]
    public void CheckAvailability_TrueWhenRegistryUsableAndNoConflicts()
    {
        CreateBlocker().Block(["chrome.exe"]);

        var (available, _) = CreateBlocker().CheckAvailability(["chrome.exe", "msedge.exe"]);

        Assert.True(available);
    }
}
