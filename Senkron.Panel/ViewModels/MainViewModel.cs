using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Senkron.Panel.Models;
using Senkron.Panel.Services;
using Senkron.Server;
using Senkron.Shared.Enums;

namespace Senkron.Panel.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly DeviceRegistry _devices;
    private readonly PolicyDispatcher _dispatcher;
    private readonly DispatcherTimer _timer;
    private bool _refreshing;
    private DateTimeOffset _nextActivityRefresh;
    private int _loginGeneration;

    public LoginViewModel LoginVm { get; }
    public DevicesViewModel DevicesVm { get; }
    public ModesViewModel ModesVm { get; }
    public ActivityViewModel ActivityVm { get; }
    public PairingViewModel PairingVm { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoginVisible))]
    private bool isLoggedIn;

    [ObservableProperty] private string refreshError = "";

    public bool IsLoginVisible => !IsLoggedIn;

    public MainViewModel(IServiceProvider services, string serverUrl, string certificateFingerprint)
    {
        _devices = services.GetRequiredService<DeviceRegistry>();
        _dispatcher = services.GetRequiredService<PolicyDispatcher>();
        var security = new ServerSecurityService(services.GetRequiredService<PanelPassword>(), _devices);
        var catalog = new ModeCatalog(services.GetRequiredService<PolicyProfiles>());

        LoginVm = new LoginViewModel(security, HandleLogin);
        DevicesVm = new DevicesViewModel(catalog, services.GetRequiredService<PanelPolicies>());
        ModesVm = new ModesViewModel(catalog);
        ActivityVm = new ActivityViewModel();
        PairingVm = new PairingViewModel(security, DevicesVm.Devices, serverUrl, certificateFingerprint);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) => await RefreshAsync();
    }

    private void HandleLogin()
    {
        _loginGeneration++;
        _nextActivityRefresh = DateTimeOffset.MinValue;
        IsLoggedIn = true;
        _timer.Start();
        _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (!IsLoggedIn || _refreshing)
            return;

        _refreshing = true;
        var generation = _loginGeneration;
        try
        {
            DevicesVm.RefreshClock();
            var readActivity = DateTimeOffset.UtcNow >= _nextActivityRefresh;
            var snapshot = await Task.Run(() => (
                Devices: _devices.GetDevices(),
                Policies: _dispatcher.GetDevicePolicies(),
                Activity: readActivity ? LoadActivity() : null));

            if (generation != _loginGeneration)
                return;

            DevicesVm.UpdateDevices(snapshot.Devices, snapshot.Policies);
            if (snapshot.Activity is not null)
            {
                ActivityVm.ReplaceRows(snapshot.Activity);
                _nextActivityRefresh = DateTimeOffset.UtcNow.AddSeconds(5);
            }
            RefreshError = "";
        }
        catch (Exception ex)
        {
            // Show the actual cause: a bare "could not refresh" hid a WPF error for a long time.
            RefreshError = $"Sunucu kayıtları yenilenemedi: {ex.GetType().Name}: {ex.Message}";
        }
        finally
        {
            _refreshing = false;
        }
    }

    private ActivityEvent[] LoadActivity()
    {
        var events = _devices.GetRecentActivity(500).Select(item => new ActivityEvent
        {
            Time = item.Event.OccurredAtUtc.LocalDateTime,
            ReceivedAt = (item.Event.ReceivedAtUtc ?? item.Event.OccurredAtUtc).LocalDateTime,
            DeviceName = item.MachineName,
            SessionName = item.Event.SessionId ?? "",
            Detail = item.Event.Summary,
            Category = item.Event.EventType switch
            {
                ActivityEventType.AppStarted or ActivityEventType.AppStopped => ActivityCategory.App,
                ActivityEventType.ConnectionEstablished or ActivityEventType.ConnectionLost => ActivityCategory.Connection,
                ActivityEventType.CommandReceived or ActivityEventType.CommandApplied or ActivityEventType.CommandFailed
                    or ActivityEventType.PolicyReverted => ActivityCategory.Command,
                _ => ActivityCategory.System
            }
        });

        var commands = _dispatcher.GetRecentCommandActivity(500).Select(item =>
        {
            var tracked = item.Command;
            var detail = DevicesViewModel.ResultDetail(tracked.Result);
            return new ActivityEvent
            {
                Time = tracked.Command.IssuedAtUtc.LocalDateTime,
                ReceivedAt = tracked.Command.IssuedAtUtc.LocalDateTime,
                DeviceName = item.MachineName,
                SessionName = tracked.Command.SessionId ?? "",
                Category = ActivityCategory.Command,
                Detail = string.Join(" · ", new[]
                {
                    tracked.Command.DesiredPolicy.ModeName,
                    Device.Describe(DevicesViewModel.MapStatus(tracked.Status)),
                    detail
                }.Where(value => value.Length > 0))
            };
        });

        return events.Concat(commands).OrderByDescending(row => row.Time).ToArray();
    }

    [RelayCommand]
    private void Logout()
    {
        Stop();
        LoginVm.Reset();
        DevicesVm.ClearSelectionCommand.Execute(null);
    }

    public void Stop()
    {
        _timer.Stop();
        _loginGeneration++;
        IsLoggedIn = false;
        PairingVm.Reset();
    }
}
