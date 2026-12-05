using Senkron.Shared.Models;

namespace Senkron.Server;

public sealed class PolicyProfiles(ServerStore store)
{
    public void Save(PolicyState profile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profile.ModeName);
        store.SaveProfile(profile with
        {
            ModeName = profile.ModeName.Trim(), PolicyVersion = 0, SessionId = null, ExpiresAtUtc = null
        });
    }

    public IReadOnlyList<PolicyState> List() => store.ReadProfiles();
}
