using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Senkron.Agent.ApplicationControl;
using Senkron.Agent.Configuration;
using Senkron.Shared.Contracts;
using Senkron.Shared.Models;

namespace Senkron.Agent.Tests;

public sealed class LiveWindowsObservationTests
{
    private sealed class NoNotifications : ITrayNotifier
    {
        public Task NotifyAsync(TrayNotification notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task WmiSeesActualCmdStartAndExitInCurrentSession()
    {
        // Only run real observation in the explicitly opted-in Windows CI job.
        if (Environment.GetEnvironmentVariable("SENKRON_LIVE_WMI") != "1") return;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Live WMI requires Windows.");
        using var current = Process.GetCurrentProcess();
        Assert.True(current.SessionId > 0, "Runner has no interactive Windows session; cannot verify student observation.");
        using var identity = WindowsIdentity.GetCurrent();
        var dir = Path.Combine(Path.GetTempPath(), "senkron-live-wmi-" + Guid.NewGuid());
        try
        {
            var provider = new BrowserRestrictionProvider(new NoNotifications(),
                NullLogger<BrowserRestrictionProvider>.Instance, Options.Create(new AgentOptions {
                    AppLockerStudentSid = identity.User!.Value, DataDirectory = dir,
                    EnableAppLocker = false, AllowWmiFallback = false
                }));
            var before = provider.Snapshot();
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"), "/d /q")
            { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true })!;
            try
            {
                ObservedProcess? found = null;
                for (var i = 0; i < 20 && found is null; i++)
                {
                    found = provider.Snapshot().FirstOrDefault(x => x.Id == p.Id && x.Name == "cmd.exe");
                    if (found is null) await Task.Delay(250);
                }
                Assert.NotNull(found);
                Assert.DoesNotContain(before, x => x == found);
                Assert.Equal(current.SessionId, found!.Session);
                p.StandardInput.WriteLine("exit");
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                bool gone = false;
                for (var i = 0; i < 20 && !gone; i++)
                {
                    gone = !provider.Snapshot().Contains(found);
                    if (!gone) await Task.Delay(250);
                }
                Assert.True(gone, "Exited cmd.exe remained in the WMI snapshot.");
                Console.WriteLine("LIVE WMI: actual cmd.exe start and exit observed.");
            }
            finally
            {
                if (!p.HasExited) { p.StandardInput.WriteLine("exit"); await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
            }
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
