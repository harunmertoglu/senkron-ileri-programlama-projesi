using Senkron.Shared.Contracts;

namespace Senkron.Agent.Tests;

public sealed class BlockedLaunchTests
{
    [Fact]
    public void Parses_ApplicationName_FromRedirectedLaunch()
    {
        // Windows appends the original command line after the IFEO "Debugger" command.
        string[] args = [BlockedLaunch.Argument, @"C:\Program Files\Google\Chrome\Application\chrome.exe", "--profile-directory=Default"];

        Assert.True(BlockedLaunch.TryParse(args, out var applicationName));
        Assert.Equal("chrome.exe", applicationName);
    }

    [Fact]
    public void Parses_WithoutApplicationPath()
    {
        Assert.True(BlockedLaunch.TryParse([BlockedLaunch.Argument], out var applicationName));
        Assert.Null(applicationName);
    }

    [Fact]
    public void IgnoresNormalTrayStart()
    {
        Assert.False(BlockedLaunch.TryParse([], out _));
        Assert.False(BlockedLaunch.TryParse(["--other"], out _));
    }

    [Fact]
    public void NotifierCommand_PassesBlockedArgumentToQuotedPath()
    {
        var options = new Senkron.Agent.Configuration.AgentOptions { BlockedAppNotifierPath = @"C:\Program Files\Senkron\Tray\Senkron.Tray.exe" };

        Assert.Equal("\"C:\\Program Files\\Senkron\\Tray\\Senkron.Tray.exe\" --blocked", options.ResolveBlockedAppNotifierCommand());
    }
}
