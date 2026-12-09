using System.Diagnostics;
using System.Windows;
using Senkron.Panel.Services;
using Senkron.Panel.ViewModels;

namespace Senkron.Panel;

public partial class App : Application
{
    private PanelHost? _host;
    private MainViewModel? _viewModel;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var host = await PanelHost.StartAsync();
            _host = host;
            _viewModel = new MainViewModel(host.Services, host.ServerUrl, host.CertificateFingerprint);
            MainWindow = new MainWindow { DataContext = _viewModel };
            MainWindow.Show();
        }
        catch (Exception error)
        {
            MessageBox.Show($"Senkron sunucusu başlatılamadı.\n{error.Message}", "Senkron",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Stop();
        try
        {
            _host?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            Trace.TraceError(error.ToString());
        }
        base.OnExit(e);
    }
}
