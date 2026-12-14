using System.Management;
using Microsoft.Extensions.Options;
using Senkron.Agent.Configuration;

namespace Senkron.Agent.ApplicationControl;

/// <param name="Name">Application identity used for policy (e.g. chrome.exe, also for a renamed copy).</param>
/// <param name="ImageName">Actual executable file name of the process when it differs from Name.</param>
public sealed record ObservedProcess(int Id, int Session, string Name, string Created, string? ImageName = null);

/// <summary>
/// Lists the student's processes that Senkron observes or restricts.
/// </summary>
public interface IProcessSnapshotSource
{
    IReadOnlyList<ObservedProcess> Take();
}

/// <summary>
/// WMI (Win32_Process) snapshot limited to the configured student SID and to the
/// observed application names; nothing else about the student's session is read.
/// </summary>
public sealed class WmiProcessSnapshotSource(IOptions<AgentOptions> options) : IProcessSnapshotSource
{
    private const int MaxCachedPaths = 4096;
    private readonly Dictionary<string, string?> _originalNameByPath = new(StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> ObservedNames = new(StringComparer.OrdinalIgnoreCase)
        { "chrome.exe", "msedge.exe", "firefox.exe", "brave.exe", "opera.exe", "code.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "dotnet.exe", "notepad.exe" };

    public IReadOnlyList<ObservedProcess> Take()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var sid = options.Value.StudentSid;
        if (string.IsNullOrWhiteSpace(sid)) throw new InvalidOperationException("A dedicated student SID must be configured locally.");
        // Handle is Win32_Process's key: without it the returned objects have no path and
        // GetOwnerSid cannot be invoked on them ("Operation is not valid due to the current state").
        using var query = new ManagementObjectSearcher("SELECT Handle, ProcessId, SessionId, Name, ExecutablePath, CreationDate FROM Win32_Process WHERE SessionId > 0");
        using var result = query.Get();
        var list = new List<ObservedProcess>();
        foreach (ManagementObject p in result)
        {
            using (p)
            {
                if (p["Name"] is not string imageName) continue;
                var name = ExecutableIdentity.Resolve(imageName, p["ExecutablePath"] as string, ObservedNames, OriginalFileNameOf);
                if (name is null) continue;
                // A process can exit between the query and the ownership call.
                ManagementBaseObject? owner;
                try { owner = p.InvokeMethod("GetOwnerSid", null, null); }
                catch (ManagementException ex) when (ex.ErrorCode is ManagementStatus.NotFound or ManagementStatus.AccessDenied) { continue; }
                using var owned = owner;
                if (owner is null || Convert.ToUInt32(owner["ReturnValue"]) != 0 ||
                    !string.Equals(Convert.ToString(owner["Sid"]), sid, StringComparison.OrdinalIgnoreCase)) continue;
                var renamedFrom = string.Equals(imageName, name, StringComparison.OrdinalIgnoreCase) ? null : imageName;
                list.Add(new(Convert.ToInt32(p["ProcessId"]), Convert.ToInt32(p["SessionId"]), name, Convert.ToString(p["CreationDate"]) ?? "", renamedFrom));
            }
        }
        return list;
    }

    // Version resources rarely change for a given path; cache them so the 500 ms poll stays cheap.
    // Take() runs concurrently from the monitor loop and from heartbeat availability checks.
    private string? OriginalFileNameOf(string path)
    {
        lock (_originalNameByPath)
        {
            if (_originalNameByPath.TryGetValue(path, out var cached))
                return cached;
        }

        var original = ExecutableIdentity.ReadOriginalFileName(path);
        lock (_originalNameByPath)
        {
            if (_originalNameByPath.Count >= MaxCachedPaths)
                _originalNameByPath.Clear();
            _originalNameByPath[path] = original;
        }

        return original;
    }
}
