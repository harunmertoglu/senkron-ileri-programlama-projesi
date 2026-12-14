using Senkron.Agent.ApplicationControl;

namespace Senkron.Agent.Tests;

internal sealed class FakeIfeoRegistry : IIfeoRegistry
{
    private readonly Dictionary<string, IfeoEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public bool Available { get; set; } = true;
    public bool IgnoreDebuggerWrites { get; set; }
    public string? ThrowOnBlockFor { get; set; }

    public void SetForeign(string executable, string debugger) =>
        _entries[executable] = new IfeoEntry(debugger, OwnedBySenkron: false);

    public bool IsAvailable(out string detail)
    {
        detail = Available ? "ok" : "Administrator privileges are required.";
        return Available;
    }

    public IfeoEntry? Read(string executable) => _entries.GetValueOrDefault(executable);

    public IReadOnlyList<string> ListOwned() =>
        _entries.Where(e => e.Value.OwnedBySenkron).Select(e => e.Key).ToList();

    public void Block(string executable, string debuggerCommand)
    {
        if (string.Equals(executable, ThrowOnBlockFor, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Access to the registry key is denied.");
        _entries[executable] = new IfeoEntry(IgnoreDebuggerWrites ? null : debuggerCommand, OwnedBySenkron: true);
    }

    public void Unblock(string executable)
    {
        if (_entries.TryGetValue(executable, out var entry) && entry.OwnedBySenkron)
            _entries.Remove(executable);
    }
}
