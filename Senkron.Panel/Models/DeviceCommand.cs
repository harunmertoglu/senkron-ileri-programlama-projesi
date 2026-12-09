namespace Senkron.Panel.Models;

public record DeviceCommand(
    string Title,
    bool InternetOpen,
    string? ModeName,
    DateTime? ModeEndsAt);