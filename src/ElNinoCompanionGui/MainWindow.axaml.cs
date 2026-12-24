using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace ElNinoCompanion;

public partial class MainWindow : Window
{
    private readonly TextBlock _ipLabel;
    private readonly TextBlock _statusLabel;
    private readonly Button _toggleButton;
    private readonly TextBlock _instructions;
    private readonly TextBox _ps5IpBox;
    private readonly TextBlock _fileLabel;
    private readonly Button _sendButton;
    private readonly ProgressBar _sendProgress;
    private readonly TextBox _log;

    private static readonly IBrush Accent = Brush.Parse("#4ade80");
    private static readonly IBrush Error = Brush.Parse("#f85149");

    private IPAddress? _localIp;
    private byte[]? _payload;
    private Process? _serverProc;
    private bool _running;

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);

        _ipLabel = this.FindControl<TextBlock>("IpLabel")!;
        _statusLabel = this.FindControl<TextBlock>("StatusLabel")!;
        _toggleButton = this.FindControl<Button>("ToggleServerButton")!;
        _instructions = this.FindControl<TextBlock>("InstructionLabel")!;
        _ps5IpBox = this.FindControl<TextBox>("Ps5IpBox")!;
        _fileLabel = this.FindControl<TextBlock>("FileLabel")!;
        _sendButton = this.FindControl<Button>("SendButton")!;
        _sendProgress = this.FindControl<ProgressBar>("SendProgress")!;
        _log = this.FindControl<TextBox>("LogOutput")!;

        DetectLocalIp();
    }

    private void DetectLocalIp()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 53);
            _localIp = ((IPEndPoint)socket.LocalEndPoint!).Address;
            _ipLabel.Text = _localIp.ToString();
        }
        catch
        {
            _ipLabel.Text = "Could not detect";
        }
    }

    private void OnToggleServer(object? sender, RoutedEventArgs e)
    {
        if (!_running) StartServer();
        else StopServer();
    }

    private void StartServer()
    {
        if (_localIp == null)
        {
            AppendLog("Cannot start: no local IP detected.");
            return;
        }

        // In an AppImage, APPIMAGE points to the outer .AppImage file; running that as
        // root lets root mount its own copy (the user's FUSE mount isn't root-readable).
        var self = Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath;
        if (string.IsNullOrEmpty(self))
        {
            AppendLog("Cannot locate the executable to elevate.");
            return;
        }

        var psi = new ProcessStartInfo
        {
            FileName = "pkexec",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add(self);
        psi.ArgumentList.Add("--serve");
        psi.ArgumentList.Add(_localIp.ToString());

        try
        {
            _serverProc = Process.Start(psi);
        }
        catch (Exception ex)
        {
            AppendLog($"Failed to launch elevated helper: {ex.Message}");
            return;
        }

        if (_serverProc == null)
        {
            AppendLog("Failed to start the elevated helper (pkexec).");
            return;
        }

        _serverProc.EnableRaisingEvents = true;
        _serverProc.OutputDataReceived += (_, ev) => { if (ev.Data != null) Dispatcher.UIThread.Post(() => AppendLog(ev.Data)); };
        _serverProc.ErrorDataReceived += (_, ev) => { if (ev.Data != null) Dispatcher.UIThread.Post(() => AppendLog(ev.Data)); };
        _serverProc.Exited += (_, __) => Dispatcher.UIThread.Post(OnServerExited);
        _serverProc.BeginOutputReadLine();
        _serverProc.BeginErrorReadLine();

        _running = true;
        _statusLabel.Text = "Running";
        _statusLabel.Foreground = Accent;
        _toggleButton.Content = "Stop Server";
        _toggleButton.Background = Error;
        _instructions.IsVisible = true;
        AppendLog("Requesting elevation (pkexec) and starting servers...");
    }

    private void StopServer()
    {
        // Closing stdin makes the root helper read EOF and shut itself down cleanly;
        // a user process cannot signal a root process directly.
        try { _serverProc?.StandardInput.Close(); } catch { }
    }

    private void OnServerExited()
    {
        _running = false;
        _serverProc = null;
        _statusLabel.Text = "Stopped";
        _statusLabel.Foreground = Error;
        _toggleButton.Content = "Start Server";
        _toggleButton.Background = Accent;
        _instructions.IsVisible = false;
        AppendLog("Servers stopped.");
    }

    private async void OnPickFile(object? sender, RoutedEventArgs e)
    {
        var files = await this.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select ELF payload",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("ELF payloads") { Patterns = new[] { "*.elf" } },
                new FilePickerFileType("All files") { Patterns = new[] { "*" } },
            },
        });

        if (files.Count == 0) return;

        try
        {
            var path = files[0].Path.LocalPath;
            _payload = File.ReadAllBytes(path);
            _fileLabel.Text = Path.GetFileName(path);
            _fileLabel.Foreground = Accent;
            _sendButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            AppendLog($"Could not read file: {ex.Message}");
        }
    }

    private async void OnSend(object? sender, RoutedEventArgs e)
    {
        if (_payload == null) return;

        var ipText = _ps5IpBox.Text?.Trim();
        if (!IPAddress.TryParse(ipText, out var ps5))
        {
            AppendLog("Invalid PS5 IP address.");
            return;
        }

        _sendButton.IsEnabled = false;
        _sendProgress.IsVisible = true;
        _sendProgress.Value = 0;
        AppendLog($"Sending {_fileLabel.Text} ({_payload.Length} bytes) to {ps5}:9021...");

        try
        {
            await PayloadSender.SendAsync(ps5.ToString(), 9021, _payload,
                p => Dispatcher.UIThread.Post(() => _sendProgress.Value = p));
            AppendLog("Payload sent successfully.");
        }
        catch (Exception ex)
        {
            AppendLog($"Send failed: {ex.Message}");
        }
        finally
        {
            _sendButton.IsEnabled = true;
            _sendProgress.IsVisible = false;
        }
    }

    private void AppendLog(string msg)
    {
        var time = DateTime.Now.ToString("HH:mm:ss");
        _log.Text += $"[{time}] {msg}\n";
        _log.CaretIndex = _log.Text?.Length ?? 0;
    }

    protected override void OnClosed(EventArgs e)
    {
        try { _serverProc?.StandardInput.Close(); } catch { }
        base.OnClosed(e);
    }
}
