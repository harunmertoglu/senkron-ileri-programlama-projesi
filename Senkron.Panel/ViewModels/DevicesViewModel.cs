using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Senkron.Panel.Models;
using Senkron.Server;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;
using AgentStatus = Senkron.Shared.Enums.CommandStatus;
using PanelStatus = Senkron.Panel.Models.CommandStatus;

namespace Senkron.Panel.ViewModels;

public partial class DevicesViewModel : ObservableObject
{
    private const int MaxExamMinutes = 300;
    private readonly PanelPolicies _policies;

    public ObservableCollection<Device> Devices { get; } = new();
    public ICollectionView DevicesView { get; }
    public ObservableCollection<ModeDefinition> Modes { get; }

    [ObservableProperty] private string selectionText = "";
    [ObservableProperty] private string summaryText = "";
    [ObservableProperty] private string shownText = "";
    [ObservableProperty] private string searchText = "";
    [ObservableProperty] private int selectedFilterIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndTimePreview), nameof(SelectedModeSummary))]
    [NotifyCanExecuteChangedFor(nameof(ApplyModeCommand))]
    private ModeDefinition? selectedMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EndTimePreview))]
    [NotifyCanExecuteChangedFor(nameof(ApplyModeCommand), nameof(CloseInternetCommand))]
    private string examMinutes = "40";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CloseInternetCommand), nameof(OpenInternetCommand),
        nameof(RetryFailedCommand), nameof(ApplyModeCommand))]
    private bool isBusy;

    public string SelectedModeSummary => SelectedMode?.Summary ?? "";

    public string EndTimePreview => IsDurationValid
        ? $"Süre gerekirse bitiş: {DateTime.Now.AddMinutes(DurationMinutes):HH:mm}"
        : $"Süre 1–{MaxExamMinutes} dk olmalı";

    private int DurationMinutes => int.TryParse(ExamMinutes, out var minutes) ? minutes : 0;
    private bool IsDurationValid => DurationMinutes is >= 1 and <= MaxExamMinutes;

    public DevicesViewModel(ModeCatalog catalog, PanelPolicies policies)
    {
        _policies = policies;
        Modes = catalog.Modes;
        DevicesView = CollectionViewSource.GetDefaultView(Devices);
        DevicesView.Filter = FilterDevice;
        Devices.CollectionChanged += (sender, args) =>
        {
            if (args.OldItems is not null)
                foreach (Device item in args.OldItems)
                    item.PropertyChanged -= OnDeviceChanged;
            if (args.NewItems is not null)
                foreach (Device item in args.NewItems)
                    item.PropertyChanged += OnDeviceChanged;
            UpdateCounts();
        };
        SelectedMode = Modes[0];
        UpdateCounts();
    }

    public void UpdateDevices(IReadOnlyList<DeviceSnapshot> snapshots,
        IReadOnlyDictionary<string, (PolicyState? Target, TrackedCommand? LatestCommand)> policies)
    {
        var ids = snapshots.Select(snapshot => snapshot.DeviceId).ToHashSet(StringComparer.Ordinal);
        foreach (var removed in Devices.Where(device => !ids.Contains(device.Id)).ToArray())
            Devices.Remove(removed);

        var current = Devices.ToDictionary(device => device.Id, StringComparer.Ordinal);
        foreach (var snapshot in snapshots.OrderBy(snapshot => snapshot.MachineName, StringComparer.CurrentCultureIgnoreCase))
        {
            var id = snapshot.DeviceId;
            var existing = current.TryGetValue(id, out var device);
            device ??= new Device { Id = id, Name = snapshot.MachineName };
            var (target, command) = policies.GetValueOrDefault(id);
            UpdateDevice(device, snapshot, target, command);
            if (!existing)
                Devices.Add(device);
        }

        ApplyFilter();
        RetryFailedCommand.NotifyCanExecuteChanged();
    }

    private static void UpdateDevice(Device device, DeviceSnapshot snapshot, PolicyState? target, TrackedCommand? command)
    {
        device.IsOnline = snapshot.ConnectionStatus == DeviceConnectionStatus.Online;
        device.LastSeen = snapshot.LastSeenUtc.LocalDateTime;
        device.HasCurrentTarget = target is not null;
        device.DesiredMode = target is null ? "—"
            : $"{target.ModeName} · İnternet {(target.InternetAllowed ? "açık" : "kapalı")}";

        var heartbeat = snapshot.LastHeartbeat;
        var result = command?.Result;
        var newerResult = result?.VerifiedPolicy is not null
            && (heartbeat is null || result.VerifiedAtUtc >= heartbeat.TimestampUtc);
        var actual = newerResult ? result!.VerifiedPolicy : heartbeat?.CurrentPolicy;
        var unverified = newerResult ? result!.Status == AgentStatus.Unverified : heartbeat?.HasUnverifiedRestrictions == true;

        device.ModeText = actual is null ? "Durum bekleniyor"
            : unverified ? $"{actual.ModeName} (doğrulanamadı)" : actual.ModeName;
        device.InternetOpen = unverified ? null : actual?.InternetAllowed;
        var readiness = ReadinessEvaluator.Evaluate(heartbeat, device.IsOnline);
        device.IsReadyForExam = readiness?.IsReady;
        device.ReadinessText = readiness?.Label ?? "—";
        device.ReadinessWarning = readiness?.Detail;
        device.ModeEndsAt = actual?.ExpiresAtUtc;
        device.CommandResult = target is not null && (command is null || target.PolicyVersion > command.Command.PolicyVersion)
            ? PanelStatus.PendingConnection
            : MapStatus(command?.Status);
        device.ErrorMessage = device.CommandResult == PanelStatus.PendingConnection
            ? "Hedef kaydedildi. Cihaz bağlandığında iletilecek."
            : ResultDetail(result);
    }

    internal static PanelStatus MapStatus(AgentStatus? status) => status switch
    {
        AgentStatus.Sent => PanelStatus.Sent,
        AgentStatus.Applied => PanelStatus.Applied,
        AgentStatus.PartiallyApplied => PanelStatus.PartiallyApplied,
        AgentStatus.Failed => PanelStatus.Failed,
        AgentStatus.TimedOut => PanelStatus.TimedOut,
        AgentStatus.Unverified => PanelStatus.Unverified,
        AgentStatus.Rejected => PanelStatus.Rejected,
        _ => PanelStatus.None
    };

    internal static string ResultDetail(CommandResult? result) => string.Join(" · ",
        new[] { result?.ErrorMessage, result?.NetworkMessage, result?.AppRestrictionMessage }
            .Where(message => !string.IsNullOrWhiteSpace(message)));

    public void RefreshClock()
    {
        foreach (var device in Devices)
            device.RefreshRemaining();
        OnPropertyChanged(nameof(EndTimePreview));
    }

    partial void OnSelectedModeChanged(ModeDefinition? oldValue, ModeDefinition? newValue)
    {
        if (oldValue is not null)
            oldValue.PropertyChanged -= OnModeChanged;
        if (newValue is not null)
            newValue.PropertyChanged += OnModeChanged;
    }

    private void OnModeChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(SelectedModeSummary));
        ApplyModeCommand.NotifyCanExecuteChanged();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();
    partial void OnSelectedFilterIndexChanged(int value) => ApplyFilter();

    private bool FilterDevice(object item) => item is Device device
        && device.Name.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase)
        && (SelectedFilterIndex switch
        {
            1 => device.IsOnline,
            2 => !device.IsOnline,
            3 => IsFailure(device),
            4 => device.CommandResult == PanelStatus.TimedOut,
            _ => true
        });

    private void ApplyFilter()
    {
        DevicesView.Refresh();
        foreach (var device in Devices.Where(device => device.IsSelected && !FilterDevice(device)))
            device.IsSelected = false;
        UpdateCounts();
    }

    private void OnDeviceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Device.IsSelected))
            UpdateCounts();
    }

    private void UpdateCounts()
    {
        SelectionText = $"Seçili: {Devices.Count(device => device.IsSelected)} / {Devices.Count}";
        ShownText = $"Gösterilen: {Devices.Count(FilterDevice)} / {Devices.Count}";
        CloseInternetCommand.NotifyCanExecuteChanged();
        OpenInternetCommand.NotifyCanExecuteChanged();
        ApplyModeCommand.NotifyCanExecuteChanged();
        RetryFailedCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var device in Devices.Where(FilterDevice))
            device.IsSelected = true;
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var device in Devices)
            device.IsSelected = false;
    }

    private string[] SelectedIds() => Devices.Where(device => device.IsSelected).Select(device => device.Id).ToArray();
    private bool HasSelection() => !IsBusy && Devices.Any(device => device.IsSelected);
    private bool CanCloseInternet() => HasSelection() && IsDurationValid;
    private bool CanApplyMode() => HasSelection() && SelectedMode is { } mode && (!mode.NeedsEndTime || IsDurationValid);
    private bool CanRetryFailed() => !IsBusy && Devices.Any(IsRetryable);
    private static bool IsFailure(Device device) => device.CommandResult is
        PanelStatus.PartiallyApplied or PanelStatus.Failed or PanelStatus.Unverified or PanelStatus.Rejected;
    private static bool IsRetryable(Device device) => device.HasCurrentTarget
        && (IsFailure(device) || device.CommandResult == PanelStatus.TimedOut);

    [RelayCommand(CanExecute = nameof(CanCloseInternet))]
    private Task CloseInternetAsync() => SetInternetAsync(false);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task OpenInternetAsync() => SetInternetAsync(true);

    private Task SetInternetAsync(bool allowed)
    {
        var ids = SelectedIds();
        var duration = TimeSpan.FromMinutes(DurationMinutes);
        return RunCommandAsync(() => _policies.SetInternetAsync(ids, allowed, duration));
    }

    [RelayCommand(CanExecute = nameof(CanApplyMode))]
    private Task ApplyModeAsync()
    {
        var ids = SelectedIds();
        var profile = SelectedMode!.CreateProfile();
        var duration = TimeSpan.FromMinutes(DurationMinutes);
        return RunCommandAsync(() => _policies.ApplyModeAsync(ids, profile, duration));
    }

    [RelayCommand(CanExecute = nameof(CanRetryFailed))]
    private Task RetryFailedAsync()
    {
        var ids = Devices.Where(IsRetryable).Select(device => device.Id).ToArray();
        return RunCommandAsync(() => _policies.RetryFailedAsync(ids));
    }

    private async Task RunCommandAsync(Func<Task> operation)
    {
        IsBusy = true;
        SummaryText = "";
        try
        {
            await Task.Run(operation);
        }
        catch (Exception)
        {
            SummaryText = "İşlem tamamlanamadı. Kaydedilen sonuçları cihaz satırlarından kontrol edin.";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
