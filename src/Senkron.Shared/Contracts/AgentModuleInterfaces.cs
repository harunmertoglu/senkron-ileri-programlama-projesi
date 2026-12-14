using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Shared.Contracts;

public sealed record NetworkRestrictionOptions
{
    public IReadOnlyList<string> ManagementServerAddresses { get; init; } = Array.Empty<string>();
    public int ManagementServerPort { get; init; } = 5443;
    public bool AllowDns { get; init; } = true;
    public bool AllowDhcp { get; init; } = true;
    public IReadOnlyList<string> ExtraAllowedAddresses { get; init; } = Array.Empty<string>();
}

public sealed record NetworkPolicyResult
{
    public bool Success { get; init; }
    public bool InternetAllowed { get; init; }
    public bool Verified { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? ErrorCode { get; init; }

    public static NetworkPolicyResult Ok(bool internetAllowed, string message) => new()
    {
        Success = true,
        InternetAllowed = internetAllowed,
        Verified = true,
        Message = message
    };

    public static NetworkPolicyResult Fail(bool internetAllowed, string message, string? errorCode = null) => new()
    {
        Success = false,
        InternetAllowed = internetAllowed,
        Verified = false,
        Message = message,
        ErrorCode = errorCode
    };
}

/// <summary>
/// Kişi 3 (Öğrenci hizmeti & internet kontrolü) tarafından uygulanır.
/// </summary>
public interface INetworkPolicyProvider
{
    Task<NetworkPolicyResult> RestrictToManagementOnlyAsync(
        NetworkRestrictionOptions options,
        CancellationToken cancellationToken = default);

    Task<NetworkPolicyResult> RestoreNormalAsync(
        CancellationToken cancellationToken = default);

    Task<bool> IsRestrictedAsync(CancellationToken cancellationToken = default);

    Task<(bool Available, string Detail)> CheckAvailabilityAsync(
        CancellationToken cancellationToken = default);
}

public sealed record AppRestrictionResult
{
    public bool Success { get; init; }
    public AppRestrictionMode ActiveMode { get; init; } = AppRestrictionMode.None;
    public string Message { get; init; } = string.Empty;

    public static AppRestrictionResult Ok(AppRestrictionMode mode, string message) => new()
    {
        Success = true,
        ActiveMode = mode,
        Message = message
    };

    public static AppRestrictionResult Fail(string message) => new()
    {
        Success = false,
        ActiveMode = AppRestrictionMode.None,
        Message = message
    };
}

/// <summary>
/// Kişi 4 (IFEO açılış engelleme / WMI uygulama kısıtlama) tarafından uygulanır.
/// Senkron.Agent varsayılan olarak No-Op implementasyonla bağımsız çalışabilir.
/// </summary>
public interface IAppRestrictionProvider
{
    Task<AppRestrictionResult> ApplyRestrictionsAsync(
        IReadOnlyList<string> blockedApplications,
        int openAppWarningSeconds,
        CancellationToken cancellationToken = default);

    Task<AppRestrictionResult> ClearRestrictionsAsync(
        CancellationToken cancellationToken = default);

    Task<AppRestrictionAvailability> CheckAvailabilityAsync(
        CancellationToken cancellationToken = default);
}

/// <param name="LaunchBlocking">Restricted apps can be prevented from starting (IFEO).</param>
/// <param name="Wmi">Restricted apps can be observed and closed after they start.</param>
/// <param name="Detail">Why a capability is unavailable (shown on the panel).</param>
public sealed record AppRestrictionAvailability(bool LaunchBlocking, bool Wmi, string Detail);

/// <summary>
/// Kişi 4 (Senkron.Tray Named Pipe bildirim köprüsü) tarafından uygulanır.
/// </summary>
public interface ITrayNotifier
{
    Task NotifyAsync(TrayNotification notification, CancellationToken cancellationToken = default);
}

/// <summary>
/// Kişi 4 (yerel SQLite olay tamponu) tarafından uygulanır.
/// </summary>
public interface IEventCollector
{
    Task RecordAsync(ActivityEvent activityEvent, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ActivityEvent>> DequeueBatchAsync(int maxCount, CancellationToken cancellationToken = default);
    Task AcknowledgeAsync(IReadOnlyList<Guid> eventIds, CancellationToken cancellationToken = default);
    Task<int> GetPendingCountAsync(CancellationToken cancellationToken = default);
}
