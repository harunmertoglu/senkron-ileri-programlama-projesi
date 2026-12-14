using System.Reflection;

namespace Senkron.Agent.Services;

/// <summary>Agent version and git commit (from the SDK's InformationalVersion), shown on the panel.</summary>
public static class AgentBuildInfo
{
    public static string Current { get; } = Read();

    private static string Read()
    {
        var info = typeof(AgentBuildInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(info))
            return typeof(AgentBuildInfo).Assembly.GetName().Version?.ToString() ?? "unknown";

        // "1.0.0+<40-char commit>" -> "1.0.0+<7-char commit>"
        var plus = info.IndexOf('+');
        return plus >= 0 && info.Length > plus + 8 ? info[..(plus + 8)] : info;
    }
}
