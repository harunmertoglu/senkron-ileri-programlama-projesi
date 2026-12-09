using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Text.Json;
using Senkron.Shared.Models;

namespace Senkron.Tray;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var instance = new Mutex(true, @"Local\Senkron.Tray.v1", out var first);
        if (!first) return;
        Application.Run(new StudentForm());
    }
}

internal sealed class StudentForm : Form
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Label _status = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
        Text = "SENKRON öğrenci bildirimleri açık. Yönetim hizmeti bekleniyor." };
    public StudentForm()
    {
        Text = "SENKRON – Öğrenci bildirimi"; Width = 480; Height = 180;
        Controls.Add(_status);
        Shown += async (_, _) => await ListenAsync(_stop.Token);
        FormClosed += (_, _) => _stop.Cancel();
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
                if (owner is null || !owner.IsWellKnown(WellKnownSidType.LocalSystemSid)) { await Task.Delay(500, ct); continue; }
                using var reader = new StreamReader(pipe);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var line = await reader.ReadLineAsync(timeout.Token);
                if (line is null || line.Length > 8192) continue;
                var note = JsonSerializer.Deserialize<TrayNotification>(line);
                if (note is not null) ShowNotification(note);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (OperationCanceledException) { }
            catch (TimeoutException) { }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            catch (JsonException) { }
            await Task.Delay(250, ct).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    private void ShowNotification(TrayNotification note)
    {
        _status.Text = note.Title + "\n" + note.Message;
        var app = note.CloseApplication?.ToLowerInvariant();
        if (app is not ("chrome.exe" or "msedge.exe"))
        {
            MessageBox.Show(this, note.Message, note.Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        // Pipe messages cannot silently terminate applications. User confirms, only own session is targeted.
        if (MessageBox.Show(this, note.Message + "\n\nTarayıcıyı şimdi kapatmayı denemek ister misin?",
            note.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        using var own = Process.GetCurrentProcess();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(app)))
        {
            using (process)
            {
                try { if (process.SessionId == own.SessionId && process.MainWindowHandle != IntPtr.Zero) process.CloseMainWindow(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
    }
}
