namespace Senkron.Agent.Configuration;

public sealed class AgentOptions
{
    public const string SectionName = "SenkronAgent";

    /// <summary>
    /// Directory where identity, policy state, and firewall baseline are stored.
    /// Defaults to %ProgramData%\Senkron on Windows or ~/.local/share/senkron on Linux.
    /// </summary>
    public string? DataDirectory { get; set; }

    public int HeartbeatIntervalSeconds { get; set; } = 15;
    public int DeadlineCheckIntervalSeconds { get; set; } = 5;
    public int ConnectivityVerifyTimeoutSeconds { get; set; } = 10;

    public bool AllowDnsWhenRestricted { get; set; } = true;
    public bool AllowDhcpWhenRestricted { get; set; } = true;
    public List<string> ExtraAllowedAddresses { get; set; } = new();

    /// <summary>
    /// When true (or when running on non-Windows OS), uses SimulatedNetworkPolicyProvider.
    /// On Windows, defaults to false so Windows Defender Firewall API is used.
    /// </summary>
    public bool UseSimulatedFirewall { get; set; }

    // Local administrator opt-in: exact SID of the dedicated standard lab account.
    public string? AppLockerStudentSid { get; set; }
    public bool EnableAppLocker { get; set; }
    public bool AllowWmiFallback { get; set; } = true;


    public string ResolveDataDirectory()
    {
        if (!string.IsNullOrWhiteSpace(DataDirectory))
            return Path.GetFullPath(DataDirectory);

        if (OperatingSystem.IsWindows())
        {
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return Path.Combine(programData, "Senkron");
        }

        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(string.IsNullOrWhiteSpace(localData) ? Path.GetTempPath() : localData, "senkron");
    }
}
