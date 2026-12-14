using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Senkron.Agent.ApplicationControl;

/// <summary>
/// Real Image File Execution Options access. Senkron marks every entry it writes
/// (SenkronBlocked) and whether it created the key (SenkronCreatedKey), so removal
/// touches only its own values and never deletes a key that existed before.
/// Writes go to every given view (64-bit and 32-bit) so launches from either side are covered.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsIfeoRegistry(RegistryHive hive, string basePath, IReadOnlyList<RegistryView> views) : IIfeoRegistry
{
    public const string MachineIfeoPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    public const string DebuggerValue = "Debugger";
    public const string OwnedMarkerValue = "SenkronBlocked";
    public const string CreatedKeyMarkerValue = "SenkronCreatedKey";

    public static WindowsIfeoRegistry ForLocalMachine() => new(
        RegistryHive.LocalMachine,
        MachineIfeoPath,
        Environment.Is64BitOperatingSystem ? [RegistryView.Registry64, RegistryView.Registry32] : [RegistryView.Registry32]);

    public bool IsAvailable(out string detail)
    {
        try
        {
            foreach (var view in views)
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(basePath, writable: true);
                if (key is null)
                {
                    detail = $"Image File Execution Options key not found ({view}).";
                    return false;
                }
            }

            detail = "Image File Execution Options is writable.";
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            detail = "Administrator privileges are required to block application launches.";
            return false;
        }
    }

    public IfeoEntry? Read(string executable)
    {
        using var root = RegistryKey.OpenBaseKey(hive, views[0]);
        using var key = root.OpenSubKey($@"{basePath}\{executable}");
        if (key?.GetValue(DebuggerValue) is not string debugger)
            return null;

        return new IfeoEntry(debugger, IsOwned(key));
    }

    public IReadOnlyList<string> ListOwned()
    {
        var owned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var view in views)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var baseKey = root.OpenSubKey(basePath);
            if (baseKey is null) continue;

            foreach (var name in baseKey.GetSubKeyNames())
            {
                using var key = baseKey.OpenSubKey(name);
                if (key is not null && IsOwned(key))
                    owned.Add(name.ToLowerInvariant());
            }
        }

        return owned.ToList();
    }

    public void Block(string executable, string debuggerCommand)
    {
        foreach (var view in views)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var baseKey = root.OpenSubKey(basePath, writable: true)
                ?? throw new InvalidOperationException($"Image File Execution Options key not found ({view}).");

            using var existing = baseKey.OpenSubKey(executable);
            var created = existing is null;
            using var key = baseKey.CreateSubKey(executable, writable: true);
            if (created)
                key.SetValue(CreatedKeyMarkerValue, 1, RegistryValueKind.DWord);
            key.SetValue(DebuggerValue, debuggerCommand, RegistryValueKind.String);
            key.SetValue(OwnedMarkerValue, 1, RegistryValueKind.DWord);
        }
    }

    public void Unblock(string executable)
    {
        foreach (var view in views)
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var baseKey = root.OpenSubKey(basePath, writable: true);
            if (baseKey is null) continue;

            bool deleteKey;
            using (var key = baseKey.OpenSubKey(executable, writable: true))
            {
                if (key is null || !IsOwned(key)) continue;

                var createdBySenkron = key.GetValue(CreatedKeyMarkerValue) is not null;
                key.DeleteValue(DebuggerValue, throwOnMissingValue: false);
                key.DeleteValue(OwnedMarkerValue, throwOnMissingValue: false);
                key.DeleteValue(CreatedKeyMarkerValue, throwOnMissingValue: false);
                deleteKey = createdBySenkron && key.ValueCount == 0 && key.SubKeyCount == 0;
            }

            if (deleteKey)
                baseKey.DeleteSubKey(executable, throwOnMissingSubKey: false);
        }
    }

    private static bool IsOwned(RegistryKey key) => key.GetValue(OwnedMarkerValue) is int marker && marker == 1;
}
