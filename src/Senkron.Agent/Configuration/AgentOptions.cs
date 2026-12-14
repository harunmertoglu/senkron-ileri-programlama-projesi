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

    /// <summary>
    /// Waits between SignalR's automatic reconnect attempts. When they are used up the agent
    /// starts a new connection itself (every few seconds), so a panel closed for a long time
    /// is found again as soon as it is back.
    /// </summary>
    public int[] ReconnectDelaysSeconds { get; set; } = [2, 5, 10, 20, 30];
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

    /// <summary>
    /// SID of the student account whose session is observed (WMI) and notified (Tray pipe).
    /// </summary>
    public string? StudentSid { get; set; }

    /// <summary>
    /// When launch blocking (IFEO) cannot be applied, close restricted apps after they start (WMI).
    /// </summary>
    public bool AllowWmiFallback { get; set; } = true;

    /// <summary>
    /// Program Windows starts instead of a blocked application; it tells the student why.
    /// Defaults to the installed Senkron.Tray.
    /// </summary>
    public string? BlockedAppNotifierPath { get; set; }

    public string ResolveBlockedAppNotifierCommand()
    {
        var path = !string.IsNullOrWhiteSpace(BlockedAppNotifierPath)
            ? BlockedAppNotifierPath
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Senkron", "Tray", "Senkron.Tray.exe");
        return $"\"{path}\" {Senkron.Shared.Contracts.BlockedLaunch.Argument}";
    }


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
