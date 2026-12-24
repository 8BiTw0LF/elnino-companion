using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Principal;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ElNinoCompanionCli;

class Program
{
    static readonly CancellationTokenSource _cts = new();
    static IPAddress? _localIp;
    static IPAddress? _ps5Ip;
    static string _webRoot = "";
    static X509Certificate2? _cert;
    static bool _autoSendPldMgr;

    static async Task Main(string[] args)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && !IsRunAsAdmin())
        {
            var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (exe != null)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = exe,
                        Arguments = string.Join(" ", args),
                        UseShellExecute = true,
                        Verb = "runas"
                    });
                    return;
                }
                catch
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("This app requires administrator privileges (DNS port 53, HTTPS port 443).");
                    Console.ResetColor();
                    Console.WriteLine("Press any key to exit...");
                    Console.ReadKey(true);
                    return;
                }
            }
        }

        Console.Title = "ElNino Companion";
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine(@"
  _____ _ _   _ _             ____                                  _
 | ____| | \ | (_)_ __   ___ / ___|___  _ __ ___  _ __   __ _ _ __ (_) ___  _ __
 |  _| | |  \| | | '_ \ / _ \ |   / _ \| '_ ` _ \| '_ \ / _` | '_ \| |/ _ \| '_ \
 | |___| | |\  | | | | | (_) | |__| (_) | | | | | | |_) | (_| | | | | | (_) | | | |
 |_____|_|_| \_|_|_| |_|\___/ \____\___/|_| |_| |_| .__/ \__,_|_| |_|_|\___/|_| |_|
                                                    |_|
");
        Console.ResetColor();

        _webRoot = ExtractWebFiles();
        Log($"Web files ready at: {_webRoot}");

        _localIp = DetectLocalIp();
        if (_localIp == null)
        {
            LogError("Could not detect local IP. Make sure you're connected to a network.");
            return;
        }
        Log($"Your PC IP: {_localIp}");

        _cert = GenerateSelfSignedCert("manuals.playstation.net");
        Log("Generated TLS certificate for manuals.playstation.net");

        Console.CancelKeyPress += (_, e) => { e.Cancel = true; _cts.Cancel(); };

        var dnsTask = RunDnsServer(_cts.Token);
        var httpsTask = RunHttpsServer(_cts.Token);
        var httpTask = RunHttpServer(_cts.Token);

        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("=== Server Running ===");
        Console.ResetColor();
        Console.WriteLine();
        Console.WriteLine("PS5 Setup:");
        Console.WriteLine($"  1. Settings > Network > Set Up Internet Connection");
        Console.WriteLine($"  2. Select your connection > Advanced Settings");
        Console.WriteLine($"  3. Set DNS to Manual, Primary DNS = {_localIp}");
        Console.WriteLine($"  4. Settings > User's Guide/Helpful Info > User Guide");
        Console.WriteLine($"  5. The jailbreak page loads automatically");
        Console.WriteLine();
        Console.WriteLine("Commands: [S]end payload  [Q]uit");
        Console.WriteLine();

        _ = Task.Run(() => HandleInput(_cts.Token));

        try
        {
            await Task.WhenAll(dnsTask, httpsTask, httpTask);
        }
        catch (OperationCanceledException) { }

        Log("Shutting down...");
    }

    static string ExtractWebFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ElNinoCompanion_www");
        if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        Directory.CreateDirectory(tempDir);

        var assembly = Assembly.GetExecutingAssembly();
        var count = 0;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            var filePath = name.Replace('\\', '/');
            if (!filePath.StartsWith("www/")) continue;
            var relativePath = filePath.Substring(4); // strip "www/"
            var destPath = Path.Combine(tempDir, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
            using var stream = assembly.GetManifestResourceStream(name);
            if (stream == null) continue;
            using var fs = File.Create(destPath);
            stream.CopyTo(fs);
            count++;
        }
        Log($"Extracted {count} web files");
        return tempDir;
    }

    static IPAddress? DetectLocalIp()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 53);
            return ((IPEndPoint)socket.LocalEndPoint!).Address;
        }
        catch { return null; }
    }

    static void Log(string msg)
    {
        var time = DateTime.Now.ToString("HH:mm:ss");
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.Write($"[{time}] ");
        Console.ResetColor();
        Console.WriteLine(msg);
    }

    static void LogError(string msg)
    {
        var time = DateTime.Now.ToString("HH:mm:ss");
        Console.ForegroundColor = ConsoleColor.Red;
        Console.Write($"[{time}] ");
        Console.WriteLine(msg);
        Console.ResetColor();
    }

    // ── DNS Server ──────────────────────────────────────────────────────────

    static async Task RunDnsServer(CancellationToken ct)
    {
        var udp = new UdpClient();
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, 53));
        Log("DNS server listening on port 53");

        var upstream = new IPEndPoint(IPAddress.Parse("8.8.8.8"), 53);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await udp.ReceiveAsync(ct);
                var data = result.Buffer;
                var domain = ExtractDomain(data);

                if (domain != null && domain.Contains("manuals.playstation.net", StringComparison.OrdinalIgnoreCase))
                {
                    _ps5Ip = result.RemoteEndPoint.Address;
                    Log($"DNS: {domain} -> {_localIp} (intercepted, PS5 at {_ps5Ip})");
                    var response = BuildDnsResponse(data, _localIp!);
                    await udp.SendAsync(response, response.Length, result.RemoteEndPoint);
                }
                else
                {
                    using var fwd = new UdpClient();
                    await fwd.SendAsync(data, data.Length, upstream);
                    var fwdResult = await fwd.ReceiveAsync(ct);
                    await udp.SendAsync(fwdResult.Buffer, fwdResult.Buffer.Length, result.RemoteEndPoint);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { LogError($"DNS error: {ex.Message}"); }
        }
    }

    static string? ExtractDomain(byte[] data)
    {
        if (data.Length < 12) return null;
        var pos = 12;
        var parts = new List<string>();
        while (pos < data.Length)
        {
            int len = data[pos++];
            if (len == 0) break;
            if (pos + len > data.Length) return null;
            parts.Add(Encoding.ASCII.GetString(data, pos, len));
            pos += len;
        }
        return parts.Count > 0 ? string.Join(".", parts) : null;
    }

    static byte[] BuildDnsResponse(byte[] query, IPAddress redirectTo)
    {
        var response = new byte[query.Length + 16];
        Array.Copy(query, response, query.Length);
        response[2] = 0x81; response[3] = 0x80;
        response[6] = 0x00; response[7] = 0x01;
        var offset = query.Length;
        response[offset++] = 0xC0; response[offset++] = 0x0C;
        response[offset++] = 0x00; response[offset++] = 0x01;
        response[offset++] = 0x00; response[offset++] = 0x01;
        response[offset++] = 0x00; response[offset++] = 0x00;
        response[offset++] = 0x00; response[offset++] = 0x3C;
        response[offset++] = 0x00; response[offset++] = 0x04;
        var ip = redirectTo.GetAddressBytes();
        Array.Copy(ip, 0, response, offset, 4);
        return response;
    }

    // ── HTTPS Server ────────────────────────────────────────────────────────

    static async Task RunHttpsServer(CancellationToken ct)
    {
        var listener = new TcpListener(IPAddress.Any, 443);
        listener.Start();
        Log("HTTPS server listening on port 443");
        ct.Register(() => listener.Stop());

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = HandleHttpClient(client, true);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) { LogError($"HTTPS accept error: {ex.Message}"); }
        }
    }

    static async Task RunHttpServer(CancellationToken ct)
    {
        try
        {
            var listener = new TcpListener(IPAddress.Any, 80);
            listener.Start();
            Log("HTTP server listening on port 80 (fallback)");
            ct.Register(() => listener.Stop());

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var client = await listener.AcceptTcpClientAsync(ct);
                    _ = HandleHttpClient(client, false);
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception ex) { LogError($"HTTP accept error: {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            Log($"HTTP port 80 unavailable ({ex.Message}), HTTPS only");
        }
    }

    static async Task HandleHttpClient(TcpClient client, bool useTls)
    {
        try
        {
            client.ReceiveTimeout = 30000;
            client.SendTimeout = 10000;
            var remoteIp = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
            if (_ps5Ip == null && !IPAddress.IsLoopback(remoteIp) && !remoteIp.Equals(_localIp))
            {
                _ps5Ip = remoteIp;
                Log($"PS5 detected at {_ps5Ip} (from HTTP connection)");
            }
            Stream stream = client.GetStream();

            if (useTls)
            {
                var sslStream = new SslStream(stream, false);
                await sslStream.AuthenticateAsServerAsync(_cert!);
                stream = sslStream;
            }

            var buffer = new byte[8192];
            while (true)
            {
                int read;
                try { read = await stream.ReadAsync(buffer); }
                catch { break; }
                if (read == 0) break;

                var request = Encoding.ASCII.GetString(buffer, 0, read);
                var firstLine = request.Split('\n')[0];
                var parts = firstLine.Split(' ');
                var rawUrl = parts.Length > 1 ? parts[1] : "/";
                var path = rawUrl.TrimStart('/');
                if (string.IsNullOrEmpty(path) || path == "/") path = "index.html";

                if (path.Contains("elnino/index.html") && rawUrl.Contains("auto=pldmgr") && !_autoSendPldMgr)
                {
                    _autoSendPldMgr = true;
                    _ = Task.Run(() => AutoSendPayloadManager());
                }

                path = path.Split('?')[0].Split('#')[0];
                path = path.Replace('\\', '/');
                if (path.Contains(".."))
                {
                    await SendResponse(stream, 403, "text/plain", Encoding.UTF8.GetBytes("Forbidden"), false);
                    break;
                }

                var filePath2 = Path.Combine(_webRoot, path.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(filePath2))
                {
                    var fileBytes = await File.ReadAllBytesAsync(filePath2);
                    await SendResponse(stream, 200, GetMimeType(path), fileBytes, true);
                    Log($"{(useTls ? "HTTPS" : "HTTP")} 200: /{path} ({fileBytes.Length} bytes)");
                }
                else if (path != "index.html")
                {
                    await SendRedirect(stream, "/");
                    Log($"{(useTls ? "HTTPS" : "HTTP")} 302: /{path} -> /");
                }
                else
                {
                    await SendResponse(stream, 404, "text/plain", Encoding.UTF8.GetBytes("Not Found"), false);
                    Log($"{(useTls ? "HTTPS" : "HTTP")} 404: /{path}");
                    break;
                }
            }
            client.Close();
        }
        catch (AuthenticationException) { try { client.Close(); } catch { } }
        catch (IOException) { try { client.Close(); } catch { } }
        catch (Exception ex)
        {
            LogError($"Client error: {ex.Message}");
            try { client.Close(); } catch { }
        }
    }

    static async Task SendRedirect(Stream stream, string location)
    {
        var header = $"HTTP/1.1 302 Found\r\nLocation: {location}\r\nContent-Length: 0\r\nConnection: keep-alive\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
        await stream.FlushAsync();
    }

    static async Task SendResponse(Stream stream, int status, string contentType, byte[] body, bool keepAlive)
    {
        var statusText = status switch { 200 => "OK", 403 => "Forbidden", 404 => "Not Found", _ => "Error" };
        var conn = keepAlive ? "keep-alive" : "close";
        var header = $"HTTP/1.1 {status} {statusText}\r\n" +
                     $"Content-Type: {contentType}\r\n" +
                     $"Content-Length: {body.Length}\r\n" +
                     "Access-Control-Allow-Origin: *\r\n" +
                     "Cache-Control: no-cache\r\n" +
                     $"Connection: {conn}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    static string GetMimeType(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".json" => "application/json",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".svg" => "image/svg+xml",
            ".woff" => "font/woff",
            ".woff2" => "font/woff2",
            ".elf" => "application/octet-stream",
            ".webp" => "image/webp",
            ".ico" => "image/x-icon",
            _ => "application/octet-stream",
        };
    }

    static X509Certificate2 GenerateSelfSignedCert(string hostname)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest($"CN={hostname}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(hostname);
        san.AddDnsName("*." + hostname);
        req.CertificateExtensions.Add(san.Build());
        var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(2));
        return new X509Certificate2(cert.Export(X509ContentType.Pfx));
    }

    // ── Payload Sender ──────────────────────────────────────────────────────

    static async Task HandleInput(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var key = Console.ReadKey(true);
            if (key.Key == ConsoleKey.Q)
            {
                _cts.Cancel();
                break;
            }
            if (key.Key == ConsoleKey.S)
            {
                await SendPayloadInteractive();
            }
        }
    }

    static async Task SendPayloadInteractive()
    {
        Console.Write("ELF file path: ");
        var filePath = Console.ReadLine()?.Trim().Trim('"');
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            LogError("File not found");
            return;
        }

        Console.Write("PS5 IP [172.20.10.2]: ");
        var ipStr = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(ipStr)) ipStr = "172.20.10.2";

        if (!IPAddress.TryParse(ipStr, out var ps5Ip))
        {
            LogError("Invalid IP address");
            return;
        }

        var payload = await File.ReadAllBytesAsync(filePath);
        Log($"Sending {Path.GetFileName(filePath)} ({payload.Length} bytes) to {ps5Ip}:9021...");

        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(ps5Ip, 9021);
            using var stream = tcp.GetStream();
            await stream.WriteAsync(payload);
            Log("Payload sent successfully!");
        }
        catch (Exception ex)
        {
            LogError($"Send failed: {ex.Message}");
        }
    }

    static async Task AutoSendPayloadManager()
    {
        if (_ps5Ip == null)
        {
            LogError("Auto-send: PS5 IP not detected yet");
            _autoSendPldMgr = false;
            return;
        }

        var assembly = Assembly.GetExecutingAssembly();
        byte[]? pldmgr = null;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (name.Contains("pldmgr-ng") && name.EndsWith(".elf"))
            {
                using var s = assembly.GetManifestResourceStream(name);
                if (s == null) continue;
                using var ms = new MemoryStream();
                s.CopyTo(ms);
                pldmgr = ms.ToArray();
                break;
            }
        }
        if (pldmgr == null)
        {
            foreach (var name in assembly.GetManifestResourceNames())
            {
                if (name.Contains("pldmgr") && name.EndsWith(".elf"))
                {
                    using var s = assembly.GetManifestResourceStream(name);
                    if (s == null) continue;
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    pldmgr = ms.ToArray();
                    break;
                }
            }
        }

        if (pldmgr == null)
        {
            var pldmgrPath = Path.Combine(_webRoot, "elnino", "payloads", "pldmgr-ng_v0.7.8.elf");
            if (!File.Exists(pldmgrPath))
                pldmgrPath = Path.Combine(_webRoot, "elnino", "payloads", "pldmgr_v0.6.6.elf");
            if (File.Exists(pldmgrPath))
                pldmgr = await File.ReadAllBytesAsync(pldmgrPath);
        }

        if (pldmgr == null)
        {
            LogError("Auto-send: Payload Manager ELF not found in embedded resources");
            _autoSendPldMgr = false;
            return;
        }

        Log($"Waiting for elfldr on {_ps5Ip}:9021 (jailbreak must succeed first)...");

        for (int attempt = 0; attempt < 120; attempt++)
        {
            if (_cts.IsCancellationRequested) return;
            try
            {
                using var tcp = new TcpClient();
                tcp.SendTimeout = 5000;
                tcp.ReceiveTimeout = 5000;
                await tcp.ConnectAsync(_ps5Ip, 9021);
                using var stream = tcp.GetStream();
                await stream.WriteAsync(pldmgr);
                Console.ForegroundColor = ConsoleColor.Green;
                Log($"Payload Manager sent to {_ps5Ip}:9021 ({pldmgr.Length} bytes)");
                Console.ResetColor();
                _autoSendPldMgr = false;
                return;
            }
            catch
            {
                await Task.Delay(2000);
            }
        }

        LogError("Auto-send: timed out waiting for elfldr (4 minutes)");
        _autoSendPldMgr = false;
    }

    static bool IsRunAsAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }
}
