namespace Senkron.Panel.Models;

public enum CommandStatus
{
    None,
    PendingConnection,
    Sent,
    Applied,
    PartiallyApplied,
    Failed,
    TimedOut,
    Unverified,
    Rejected
}
