namespace Senkron.Agent.ApplicationControl;

public sealed record IfeoEntry(string? Debugger, bool OwnedBySenkron);

public sealed record LaunchBlockResult(bool Success, string Message);

/// <summary>
/// Image File Execution Options registry access (HKLM, administrator only).
/// Ownership is stored in the registry itself so a restarted agent or the recovery
/// script can remove exactly the entries Senkron created.
/// </summary>
public interface IIfeoRegistry
{
    bool IsAvailable(out string detail);
    IfeoEntry? Read(string executable);
    IReadOnlyList<string> ListOwned();
    void Block(string executable, string debuggerCommand);
    void Unblock(string executable);
}

/// <summary>Non-Windows development hosts: launch blocking is never available.</summary>
public sealed class UnsupportedIfeoRegistry : IIfeoRegistry
{
    public bool IsAvailable(out string detail)
    {
        detail = "Launch blocking requires Windows.";
        return false;
    }

    public IfeoEntry? Read(string executable) => null;
    public IReadOnlyList<string> ListOwned() => [];
    public void Block(string executable, string debuggerCommand) => throw new PlatformNotSupportedException();
    public void Unblock(string executable) { }
}

/// <summary>
/// Prevents selected executables from starting by redirecting their launch (Image File
/// Execution Options "Debugger") to the student notifier. Windows applies the redirect
/// before the program runs, for Start menu, desktop and terminal launches alike.
/// Entries owned by anything other than Senkron are never overwritten or removed.
/// </summary>
public sealed class LaunchBlocker(IIfeoRegistry registry, string notifierCommand)
{
    public LaunchBlockResult Block(IReadOnlyCollection<string> executables)
    {
        if (!registry.IsAvailable(out var detail))
            return new(false, detail);

        var requested = executables.Select(e => e.ToLowerInvariant()).Distinct().ToList();
        var conflicts = FindForeignEntries(requested);
        if (conflicts.Count > 0)
            return new(false, $"Another program already controls the launch of {string.Join(", ", conflicts)}; not overwritten.");

        try
        {
            foreach (var stale in registry.ListOwned().Where(e => !requested.Contains(e, StringComparer.OrdinalIgnoreCase)))
                registry.Unblock(stale);

            foreach (var executable in requested)
                registry.Block(executable, notifierCommand);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException
                                       or IOException or InvalidOperationException or PlatformNotSupportedException)
        {
            var rollback = SafeUnblock();
            return new(false, $"Launch block could not be written ({ex.GetType().Name}); "
                + (rollback.Success ? "rolled back." : rollback.Message));
        }

        var unverified = requested.Where(e => registry.Read(e) is not { OwnedBySenkron: true } entry
            || !string.Equals(entry.Debugger, notifierCommand, StringComparison.Ordinal)).ToList();
        if (unverified.Count > 0)
        {
            Unblock();
            return new(false, $"Launch block could not be verified for {string.Join(", ", unverified)}; rolled back.");
        }

        return new(true, $"Launch blocked for {string.Join(", ", requested)}.");
    }

    public LaunchBlockResult Unblock()
    {
        if (!registry.IsAvailable(out var detail))
            return new(false, detail);

        foreach (var executable in registry.ListOwned())
            registry.Unblock(executable);

        var remaining = registry.ListOwned();
        return remaining.Count == 0
            ? new(true, "Senkron launch blocks removed.")
            : new(false, $"Launch block removal incomplete: {string.Join(", ", remaining)}.");
    }

    public (bool Available, string Detail) CheckAvailability(IReadOnlyCollection<string> executables)
    {
        if (!registry.IsAvailable(out var detail))
            return (false, detail);

        var conflicts = FindForeignEntries(executables);
        return conflicts.Count == 0
            ? (true, "Launch blocking available.")
            : (false, $"Another program already controls the launch of {string.Join(", ", conflicts)}.");
    }

    private LaunchBlockResult SafeUnblock()
    {
        try { return Unblock(); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return new(false, $"Rollback failed ({ex.GetType().Name}); run local recovery.");
        }
    }

    private List<string> FindForeignEntries(IEnumerable<string> executables) =>
        executables.Where(e => registry.Read(e) is { OwnedBySenkron: false, Debugger: not null }).ToList();
}
