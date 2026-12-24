using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace ElNinoCompanion;

public partial class MainWindow : Window
{
    private readonly DnsServer _dns = new();
    private readonly HttpServer _http = new();
    private bool _serverRunning;
    private byte[]? _payload;
    private IPAddress? _localIp;

    public MainWindow()
    {
        InitializeComponent();
        _dns.Log += AppendLog;
        _http.Log += AppendLog;
        DetectLocalIp();
    }

    private void DetectLocalIp()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 53);
            _localIp = ((IPEndPoint)socket.LocalEndPoint!).Address;
            IpLabel.Text = _localIp.ToString();
        }
        catch
        {
            IpLabel.Text = "Could not detect";
        }
    }

    private void ToggleServer_Click(object sender, RoutedEventArgs e)
    {
        if (!_serverRunning)
        {
            if (_localIp == null)
            {
                AppendLog("Cannot start: no local IP detected");
                return;
            }

            var webRoot = Path.Combine(AppContext.BaseDirectory, "elnino");
            if (!Directory.Exists(webRoot))
            {
                AppendLog($"ElNino web files not found at: {webRoot}");
                return;
            }

            try
            {
                _http.Start(_localIp, 80, webRoot);
                _dns.Start(_localIp, _localIp, IPAddress.Parse("8.8.8.8"));
                _serverRunning = true;
                StatusLabel.Text = "Running";
                StatusLabel.Foreground = (Brush)FindResource("AccentBrush");
                ToggleServerButton.Content = "Stop Server";
                ToggleServerButton.Background = (Brush)FindResource("ErrorBrush");
                InstructionLabel.Visibility = Visibility.Visible;
                AppendLog("All services started");
            }
            catch (SocketException ex)
            {
                AppendLog($"Socket error: {ex.Message} (code {ex.SocketErrorCode})");
                if (ex.SocketErrorCode == SocketError.AccessDenied || ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
                    AppendLog("Try: right-click ElNinoCompanion.exe > Run as administrator");
                _http.Stop();
                _dns.Stop();
            }
            catch (HttpListenerException ex)
            {
                AppendLog($"HTTP listener error: {ex.Message}");
                AppendLog("Try: right-click ElNinoCompanion.exe > Run as administrator");
                _http.Stop();
                _dns.Stop();
            }
            catch (Exception ex)
            {
                AppendLog($"Failed to start: {ex.GetType().Name}: {ex.Message}");
                _http.Stop();
                _dns.Stop();
            }
        }
        else
        {
            _dns.Stop();
            _http.Stop();
            _serverRunning = false;
            StatusLabel.Text = "Stopped";
            StatusLabel.Foreground = (Brush)FindResource("ErrorBrush");
            ToggleServerButton.Content = "Start Server";
            ToggleServerButton.Background = (Brush)FindResource("AccentBrush");
            InstructionLabel.Visibility = Visibility.Collapsed;
        }
    }

    private void PickFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "ELF payloads (*.elf)|*.elf|All files (*.*)|*.*",
            Title = "Select payload"
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _payload = File.ReadAllBytes(dlg.FileName);
                var name = Path.GetFileName(dlg.FileName);
                var sizeKb = (_payload.Length + 1023) / 1024;
                FileLabel.Text = $"{name} ({sizeKb} KB)";
                SendButton.IsEnabled = true;
            }
            catch (Exception ex)
            {
                FileLabel.Text = $"Error: {ex.Message}";
                SendButton.IsEnabled = false;
            }
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        var host = Ps5IpBox.Text.Trim();
        if (string.IsNullOrEmpty(host) || _payload == null) return;

        SendButton.IsEnabled = false;
        SendProgress.Visibility = Visibility.Visible;
        SendProgress.Value = 0;
        SendStatusLabel.Visibility = Visibility.Visible;
        SendStatusLabel.Text = "Connecting...";
        SendStatusLabel.Foreground = (Brush)FindResource("TextDimBrush");

        try
        {
            await PayloadSender.SendAsync(host, 9021, _payload, pct =>
            {
                Dispatcher.Invoke(() =>
                {
                    SendProgress.Value = pct;
                    SendStatusLabel.Text = $"Sending... {pct}%";
                });
            });

            SendStatusLabel.Text = "Sent successfully";
            SendStatusLabel.Foreground = (Brush)FindResource("AccentBrush");
            AppendLog($"Payload sent to {host}:9021 ({_payload.Length} bytes)");
        }
        catch (Exception ex)
        {
            SendStatusLabel.Text = $"Failed: {ex.Message}";
            SendStatusLabel.Foreground = (Brush)FindResource("ErrorBrush");
            AppendLog($"Payload send failed: {ex.Message}");
        }
        finally
        {
            SendButton.IsEnabled = true;
        }
    }

    private void AppendLog(string msg)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => AppendLog(msg));
            return;
        }
        LogOutput.Text += $"[{DateTime.Now:HH:mm:ss}] {msg}\n";
        LogScroller.ScrollToEnd();
    }

    protected override void OnClosed(EventArgs e)
    {
        _dns.Stop();
        _http.Stop();
        base.OnClosed(e);
    }
}
