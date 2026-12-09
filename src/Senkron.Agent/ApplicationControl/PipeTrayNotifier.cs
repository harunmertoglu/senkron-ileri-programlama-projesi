using Microsoft.Extensions.Logging;
using Senkron.Shared.Contracts;
using Senkron.Shared.Models;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace Senkron.Agent.ApplicationControl;

// Local, one-way notification channel. Never accepts policy commands or credentials.
public sealed class PipeTrayNotifier(ILogger<PipeTrayNotifier> logger) : ITrayNotifier
{
    public const string PipeName = "Senkron.StudentNotifications.v1";
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task NotifyAsync(TrayNotification notification, CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows()) return;
        await _gate.WaitAsync(ct);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            var acl = new PipeSecurity();
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl, AccessControlType.Deny));
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                PipeAccessRights.Read, AccessControlType.Allow));
            acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User!,
                PipeAccessRights.FullControl, AccessControlType.Allow));
            await using var pipe = NamedPipeServerStreamAcl.Create(PipeName, PipeDirection.Out, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 4096, 4096, acl);
            await pipe.WaitForConnectionAsync(timeout.Token);
            await using var writer = new StreamWriter(pipe) { AutoFlush = true };
            await writer.WriteLineAsync(JsonSerializer.Serialize(notification).AsMemory(), timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { logger.LogWarning("Student tray is not connected."); }
        catch (IOException ex) { logger.LogWarning(ex, "Student notification not delivered."); }
        catch (UnauthorizedAccessException ex) { logger.LogWarning(ex, "Student notification pipe unavailable."); }
        finally { _gate.Release(); }
    }
}
