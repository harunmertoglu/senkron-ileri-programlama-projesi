namespace Senkron.Shared.Enums;

public enum DeviceConnectionStatus
{
    Offline = 0,
    Online = 1,
    PairingPending = 2,
    Revoked = 3
}

public enum CommandStatus
{
    Sent = 0,
    Applied = 1,
    PartiallyApplied = 2,
    Failed = 3,
    TimedOut = 4,
    Unverified = 5,
    Rejected = 6
}

public enum PolicyModeType
{
    Normal = 0,
    Lesson = 1,
    Exam = 2,
    Custom = 3
}

public enum AppRestrictionMode
{
    None = 0,
    LaunchBlocking = 1,
    WmiProcessMonitor = 2
}

public enum ActivityEventType
{
    AppStarted = 0,
    AppStopped = 1,
    CommandReceived = 2,
    CommandApplied = 3,
    CommandFailed = 4,
    PolicyReverted = 5,
    ConnectionEstablished = 6,
    ConnectionLost = 7,
    BufferOverflow = 8,
    WatcherError = 9,
    LocalRecovery = 10
}

public enum TrayNotificationSeverity
{
    Info = 0,
    Warning = 1,
    Critical = 2
}
