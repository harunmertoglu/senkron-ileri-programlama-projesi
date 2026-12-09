using System.Collections.ObjectModel;
using Senkron.Server;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Panel.Models;

public sealed class ModeCatalog
{
    private readonly PolicyProfiles _profiles;
    public ObservableCollection<ModeDefinition> Modes { get; } = new();

    public ModeCatalog(PolicyProfiles profiles)
    {
        _profiles = profiles;

        var defaults = new[]
        {
            PolicyState.Normal(),
            PolicyState.Normal() with { ModeName = "Ders", ModeType = PolicyModeType.Lesson },
            PolicyState.Normal() with
            {
                ModeName = "Sınav", ModeType = PolicyModeType.Exam, InternetAllowed = false,
                BlockedApplications = ["chrome.exe", "msedge.exe"]
            }
        };
        var saved = profiles.List().ToDictionary(profile => profile.ModeName, StringComparer.OrdinalIgnoreCase);
        foreach (var profile in defaults)
        {
            if (!saved.ContainsKey(profile.ModeName))
            {
                profiles.Save(profile);
                saved.Add(profile.ModeName, profile);
            }
        }

        Modes.Add(new ModeDefinition(PolicyState.Normal()));
        foreach (var profile in saved.Values.Where(profile => !profile.ModeName.Equals("Normal", StringComparison.OrdinalIgnoreCase)))
            Modes.Add(new ModeDefinition(profile));
    }

    public void Save(ModeDefinition mode, bool internetOpen, IReadOnlyList<string> blockedApps) =>
        _profiles.Save(mode.CreateProfile() with { InternetAllowed = internetOpen, BlockedApplications = blockedApps });
}
