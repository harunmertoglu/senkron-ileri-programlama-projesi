namespace Senkron.Shared.Contracts;

/// <summary>
/// Agent ↔ Panel contract version. Increase it whenever heartbeat/readiness meaning changes,
/// so the panel can tell an outdated agent (or an outdated panel) instead of showing a silent "not ready".
/// History: 0 = agents before versioning (AppLocker readiness), 2 = IFEO launch blocking readiness.
/// </summary>
public static class SenkronProtocol
{
    public const int Version = 2;
}
