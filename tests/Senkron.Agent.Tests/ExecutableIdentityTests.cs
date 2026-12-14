using Senkron.Agent.ApplicationControl;

namespace Senkron.Agent.Tests;

public sealed class ExecutableIdentityTests
{
    private static readonly HashSet<string> Observed = new(StringComparer.OrdinalIgnoreCase) { "chrome.exe", "notepad.exe" };

    [Fact]
    public void Resolve_UsesImageName_WhenItIsObserved()
    {
        Assert.Equal("chrome.exe", ExecutableIdentity.Resolve("Chrome.exe", @"C:\x\Chrome.exe", Observed, _ => throw new InvalidOperationException("not needed")));
    }

    [Fact]
    public void Resolve_IdentifiesRenamedCopy_ByEmbeddedOriginalFileName()
    {
        Assert.Equal("chrome.exe", ExecutableIdentity.Resolve("abc.exe", @"C:\Users\s\abc.exe", Observed, _ => "chrome.exe"));
    }

    [Fact]
    public void Resolve_HandlesMuiSuffixedOriginalFileName()
    {
        Assert.Equal("notepad.exe", ExecutableIdentity.Resolve("editor.exe", @"C:\x\editor.exe", Observed, _ => "NOTEPAD.EXE.MUI"));
    }

    [Fact]
    public void Resolve_ReturnsNull_ForUnrelatedOrUnreadableProgram()
    {
        Assert.Null(ExecutableIdentity.Resolve("game.exe", @"C:\x\game.exe", Observed, _ => "game.exe"));
        Assert.Null(ExecutableIdentity.Resolve("game.exe", @"C:\x\game.exe", Observed, _ => null));
        Assert.Null(ExecutableIdentity.Resolve("game.exe", null, Observed, _ => "chrome.exe"));
    }

    [Fact]
    public void ReadOriginalFileName_ReadsEmbeddedName_NotTheFileName()
    {
        var copy = Path.Combine(Path.GetTempPath(), "senkron-renamed-" + Guid.NewGuid().ToString("N") + ".exe");
        File.Copy(typeof(LaunchBlocker).Assembly.Location, copy);
        try
        {
            Assert.Equal("Senkron.Agent.dll", ExecutableIdentity.ReadOriginalFileName(copy));
        }
        finally
        {
            File.Delete(copy);
        }
    }
}
