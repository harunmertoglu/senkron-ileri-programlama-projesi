using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Extensions.Options;
using Senkron.Agent.ApplicationControl;
using Senkron.Agent.Configuration;

namespace Senkron.Agent.Tests;

/// <summary>
/// Real WMI (Win32_Process) on the test machine: the snapshot must work while observed
/// applications are running, including a renamed copy of one.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WmiProcessSnapshotSourceTests : IDisposable
{
    private readonly List<Process> _started = [];
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "senkron-wmi-" + Guid.NewGuid().ToString("N"));

    private static WmiProcessSnapshotSource CreateSource() => new(Options.Create(new AgentOptions
    {
        StudentSid = WindowsIdentity.GetCurrent().User!.Value
    }));

    private Process StartWaiting(string exe)
    {
        var process = Process.Start(new ProcessStartInfo(exe, "/c ping -n 30 127.0.0.1 >nul")
        {
            CreateNoWindow = true,
            UseShellExecute = false
        })!;
        _started.Add(process);
        return process;
    }

    [Fact]
    public void Take_ReportsObservedProcessOfTheConfiguredUser()
    {
        var cmd = StartWaiting(Path.Combine(Environment.SystemDirectory, "cmd.exe"));

        var snapshot = CreateSource().Take();

        var found = Assert.Single(snapshot, p => p.Id == cmd.Id);
        Assert.Equal("cmd.exe", found.Name);
        Assert.Null(found.ImageName);
    }

    [Fact]
    public void Take_IdentifiesRenamedCopy_ByOriginalFileName()
    {
        Directory.CreateDirectory(_tempDir);
        var renamed = Path.Combine(_tempDir, "not-a-shell.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "cmd.exe"), renamed);
        var copy = StartWaiting(renamed);

        var snapshot = CreateSource().Take();

        var found = Assert.Single(snapshot, p => p.Id == copy.Id);
        Assert.Equal("cmd.exe", found.Name);
        Assert.Equal("not-a-shell.exe", found.ImageName);
    }

    public void Dispose()
    {
        foreach (var process in _started)
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); process.WaitForExit(5000); }
            catch (InvalidOperationException) { }
            process.Dispose();
        }

        try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
