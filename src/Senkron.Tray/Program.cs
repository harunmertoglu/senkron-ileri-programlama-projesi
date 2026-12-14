using System.Drawing;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using Senkron.Shared.Contracts;
using Senkron.Shared.Enums;
using Senkron.Shared.Models;

namespace Senkron.Tray;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Windows starts the tray this way when a restricted app is launched (IFEO launch blocking).
        // Show why the app did not open and exit; this must not wait for the single-instance lock.
        if (BlockedLaunch.TryParse(args, out var blockedApp))
        {
            // A browser that is still open can spawn many child processes before it is closed;
            // show one message per application at a time instead of a stack of dialogs.
            using var shown = new Mutex(true, @"Local\Senkron.Tray.Blocked." + (blockedApp ?? "app").Replace('\\', '_'), out var firstMessage);
            if (!firstMessage) return;
            MessageBox.Show(
                $"{blockedApp ?? "Bu uygulama"} bu oturumda öğretim görevlisi tarafından kısıtlandığı için açılamaz.\n\n"
                + "Kısıtlama, mod Normal'e döndüğünde veya oturum süresi bittiğinde kendiliğinden kalkar.",
                "SENKRON – Uygulama engellendi",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button1,
                MessageBoxOptions.DefaultDesktopOnly);
            return;
        }

        using var instance = new Mutex(true, @"Local\Senkron.Tray.v1", out var first);
        if (!first) return;
        Application.Run(new StudentForm());
    }
}

internal sealed class StudentForm : Form
{
    private readonly CancellationTokenSource _stop = new();
    private readonly System.Windows.Forms.Timer _countdownTimer = new() { Interval = 500 };

    private readonly Panel _headerPanel;
    private readonly Label _modeLabel;
    private readonly Label _connectionLabel;

    private readonly Label _timerValueLabel;
    private readonly Label _timerSubLabel;

    private readonly Label _internetBadge;
    private readonly Label _blockedAppsBadge;

    private readonly Panel _alertPanel;
    private readonly Label _alertTitleLabel;
    private readonly Label _alertMessageLabel;

    private readonly NotifyIcon _trayIcon;

    private string _currentMode = "Normal";
    private bool _internetAllowed = true;
    private DateTimeOffset? _expiresAtUtc;
    private IReadOnlyList<string> _blockedApps = Array.Empty<string>();
    private bool _connectedOnce;

    public StudentForm()
    {
        Text = "SENKRON – Öğrenci Durumu";
        ClientSize = new Size(440, 290);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(248, 250, 252);
        Font = new Font("Segoe UI", 9.5f);

        // Place neatly near bottom-right corner of the primary screen
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(Math.Max(16, wa.Right - Width - 20), Math.Max(16, wa.Bottom - Height - 20));

        // 1. Header bar
        _headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 46,
            BackColor = Color.FromArgb(27, 107, 74),
            Padding = new Padding(14, 0, 14, 0)
        };
        _modeLabel = new Label
        {
            Text = "SENKRON  ·  Normal Mod",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _connectionLabel = new Label
        {
            Text = "Hizmet bekleniyor...",
            ForeColor = Color.FromArgb(209, 250, 229),
            Font = new Font("Segoe UI", 8.5f),
            AutoSize = false,
            Width = 140,
            Dock = DockStyle.Right,
            TextAlign = ContentAlignment.MiddleRight
        };
        _headerPanel.Controls.Add(_modeLabel);
        _headerPanel.Controls.Add(_connectionLabel);

        // 2. Countdown card
        var timerCard = new Panel
        {
            Location = new Point(14, 58),
            Size = new Size(412, 92),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle
        };
        _timerValueLabel = new Label
        {
            Text = "--:--",
            ForeColor = Color.FromArgb(15, 23, 42),
            Font = new Font("Consolas", 30f, FontStyle.Bold),
            Location = new Point(8, 8),
            Size = new Size(394, 52),
            TextAlign = ContentAlignment.MiddleCenter
        };
        _timerSubLabel = new Label
        {
            Text = "Aktif zamanlayıcı yok (Normal mod)",
            ForeColor = Color.FromArgb(100, 116, 139),
            Font = new Font("Segoe UI", 8.8f),
            Location = new Point(8, 62),
            Size = new Size(394, 22),
            TextAlign = ContentAlignment.MiddleCenter
        };
        timerCard.Controls.Add(_timerValueLabel);
        timerCard.Controls.Add(_timerSubLabel);

        // 3. Status badges
        _internetBadge = new Label
        {
            Text = "İnternet: AÇIK",
            Location = new Point(14, 160),
            Size = new Size(150, 32),
            BackColor = Color.FromArgb(237, 247, 242),
            ForeColor = Color.FromArgb(27, 107, 74),
            Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle
        };
        _blockedAppsBadge = new Label
        {
            Text = "Kısıtlı Uygulama: Yok",
            Location = new Point(172, 160),
            Size = new Size(254, 32),
            BackColor = Color.FromArgb(241, 245, 249),
            ForeColor = Color.FromArgb(51, 65, 85),
            Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleCenter,
            BorderStyle = BorderStyle.FixedSingle
        };

        // 4. Non-blocking alert banner
        _alertPanel = new Panel
        {
            Location = new Point(14, 202),
            Size = new Size(412, 74),
            BackColor = Color.FromArgb(241, 245, 249),
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(10, 6, 10, 6)
        };
        _alertTitleLabel = new Label
        {
            Text = "Bildirimler",
            ForeColor = Color.FromArgb(15, 23, 42),
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 20
        };
        _alertMessageLabel = new Label
        {
            Text = "SENKRON öğrenci bildirimleri açık. Yönetim hizmeti bekleniyor.",
            ForeColor = Color.FromArgb(51, 65, 85),
            Font = new Font("Segoe UI", 8.8f),
            Dock = DockStyle.Fill
        };
        _alertPanel.Controls.Add(_alertMessageLabel);
        _alertPanel.Controls.Add(_alertTitleLabel);

        Controls.Add(_alertPanel);
        Controls.Add(_blockedAppsBadge);
        Controls.Add(_internetBadge);
        Controls.Add(timerCard);
        Controls.Add(_headerPanel);

        // System tray icon for quick restore & hover countdown
        _trayIcon = new NotifyIcon
        {
            Icon = SystemIcons.Shield,
            Text = "SENKRON · Normal Mod",
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreWindow();
        _trayIcon.Click += (_, _) => RestoreWindow();

        _countdownTimer.Tick += (_, _) => RefreshCountdownUi();
        _countdownTimer.Start();

        Shown += async (_, _) => await ListenAsync(_stop.Token);
        FormClosed += (_, _) =>
        {
            _countdownTimer.Stop();
            _stop.Cancel();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        };
    }

    private void RestoreWindow()
    {
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Show();
        Activate();
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var pipe = new NamedPipeClientStream(".", "Senkron.StudentNotifications.v1",
                    PipeDirection.In, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
                await pipe.ConnectAsync(1000, ct);
                // The installed LocalSystem service owns the pipe; a student process cannot impersonate it.
                var owner = pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
                if (owner is null || !owner.IsWellKnown(WellKnownSidType.LocalSystemSid))
                {
                    await Task.Delay(500, ct);
                    continue;
                }
                using var reader = new StreamReader(pipe);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var line = await reader.ReadLineAsync(timeout.Token);
                if (line is null || line.Length > 8192) continue;
                var note = JsonSerializer.Deserialize<TrayNotification>(line);
                if (note is not null) HandleNotification(note);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (OperationCanceledException) { }
            catch (TimeoutException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            catch (JsonException) { }
            await Task.Delay(200, ct).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    private void HandleNotification(TrayNotification note)
    {
        _connectedOnce = true;
        _connectionLabel.Text = "● Hizmet Bağlı";

        if (!string.IsNullOrWhiteSpace(note.ModeName))
            _currentMode = note.ModeName;

        if (note.InternetAllowed.HasValue)
            _internetAllowed = note.InternetAllowed.Value;

        if (note.BlockedApplications is not null)
            _blockedApps = note.BlockedApplications;

        if (note.ModeName is not null || note.IsStatusSync)
            _expiresAtUtc = note.ExpiresAtUtc;

        RefreshStatusUi();
        RefreshCountdownUi();

        // Silent periodic sync only updates status/timer without overriding the latest alert message.
        if (note.IsStatusSync)
            return;

        var timeStamp = DateTime.Now.ToString("HH:mm:ss");
        _alertTitleLabel.Text = $"[{timeStamp}] {note.Title}";
        _alertMessageLabel.Text = note.Message;

        switch (note.Severity)
        {
            case TrayNotificationSeverity.Critical:
                _alertPanel.BackColor = Color.FromArgb(255, 241, 242);
                _alertTitleLabel.ForeColor = Color.FromArgb(190, 18, 60);
                break;
            case TrayNotificationSeverity.Warning:
                _alertPanel.BackColor = Color.FromArgb(255, 251, 235);
                _alertTitleLabel.ForeColor = Color.FromArgb(180, 83, 9);
                break;
            default:
                _alertPanel.BackColor = Color.FromArgb(237, 247, 242);
                _alertTitleLabel.ForeColor = Color.FromArgb(27, 107, 74);
                break;
        }

        // Bring attention gently via non-blocking tray balloon (never freezes pipe reading!).
        try
        {
            var tipIcon = note.Severity switch
            {
                TrayNotificationSeverity.Critical => ToolTipIcon.Error,
                TrayNotificationSeverity.Warning => ToolTipIcon.Warning,
                _ => ToolTipIcon.Info
            };
            _trayIcon.ShowBalloonTip(4000, note.Title, note.Message, tipIcon);
        }
        catch
        {
            // Ignore balloon failures on restricted desktops.
        }
    }

    private void RefreshStatusUi()
    {
        var restricted = !_internetAllowed || _blockedApps.Count > 0;
        _headerPanel.BackColor = restricted
            ? Color.FromArgb(185, 28, 28)
            : Color.FromArgb(27, 107, 74);
        _modeLabel.Text = $"SENKRON  ·  {_currentMode}";
        _connectionLabel.Text = _connectedOnce ? "● Hizmet Bağlı" : "Hizmet bekleniyor...";

        if (_internetAllowed)
        {
            _internetBadge.Text = "İnternet: AÇIK";
            _internetBadge.BackColor = Color.FromArgb(237, 247, 242);
            _internetBadge.ForeColor = Color.FromArgb(27, 107, 74);
        }
        else
        {
            _internetBadge.Text = "İnternet: KAPALI";
            _internetBadge.BackColor = Color.FromArgb(255, 241, 242);
            _internetBadge.ForeColor = Color.FromArgb(190, 18, 60);
        }

        if (_blockedApps.Count > 0)
        {
            _blockedAppsBadge.Text = "Engelli: " + string.Join(", ", _blockedApps);
            _blockedAppsBadge.BackColor = Color.FromArgb(255, 251, 235);
            _blockedAppsBadge.ForeColor = Color.FromArgb(180, 83, 9);
        }
        else
        {
            _blockedAppsBadge.Text = "Kısıtlı Uygulama: Yok";
            _blockedAppsBadge.BackColor = Color.FromArgb(241, 245, 249);
            _blockedAppsBadge.ForeColor = Color.FromArgb(51, 65, 85);
        }
    }

    private void RefreshCountdownUi()
    {
        if (!_expiresAtUtc.HasValue)
        {
            _timerValueLabel.Text = "--:--";
            _timerValueLabel.ForeColor = Color.FromArgb(100, 116, 139);
            _timerSubLabel.Text = "Aktif zamanlayıcı yok (Normal mod)";
            SetTrayTooltip($"SENKRON · {_currentMode}");
            return;
        }

        var remaining = _expiresAtUtc.Value - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            _timerValueLabel.Text = "00:00";
            _timerValueLabel.ForeColor = Color.FromArgb(27, 107, 74);
            _timerSubLabel.Text = "Süre doldu — Normal moda dönülüyor...";
            SetTrayTooltip($"SENKRON · {_currentMode} · Süre doldu");
            return;
        }

        var formatted = remaining.TotalHours >= 1
            ? $"{(int)remaining.TotalHours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}"
            : $"{(int)remaining.TotalMinutes:00}:{remaining.Seconds:00}";

        _timerValueLabel.Text = formatted;
        _timerValueLabel.ForeColor = remaining.TotalMinutes <= 1
            ? Color.FromArgb(190, 18, 60)
            : Color.FromArgb(15, 23, 42);

        var localEnd = _expiresAtUtc.Value.ToLocalTime().ToString("HH:mm:ss");
        _timerSubLabel.Text = $"Kalan Süre   ·   Bitiş Saati: {localEnd}";
        SetTrayTooltip($"SENKRON · {_currentMode} · Kalan: {formatted}");
    }

    private void SetTrayTooltip(string text)
    {
        // NotifyIcon.Text has a 63-character Windows limit.
        _trayIcon.Text = text.Length <= 63 ? text : text[..63];
    }
}
