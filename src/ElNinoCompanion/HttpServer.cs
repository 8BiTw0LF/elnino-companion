using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ElNinoCompanion;

public class HttpServer
{
    private TcpListener? _httpsListener;
    private TcpListener? _httpListener;
    private CancellationTokenSource? _cts;
    private X509Certificate2? _cert;
    private string _webRoot = "";

    public event Action<string>? Log;

    // Fired for every request with (clientAddress, rawUrl). Lets a host detect
    // the PS5's address and the "auto=pldmgr" query without the HTTP server
    // itself needing to know anything about payloads.
    public event Action<IPAddress, string>? RequestReceived;

    public void Start(IPAddress bindAddress, string webRoot)
    {
        _webRoot = webRoot;
        _cts = new CancellationTokenSource();

        _cert = GenerateSelfSignedCert("manuals.playstation.net");
        Log?.Invoke("Generated self-signed cert for manuals.playstation.net");

        _httpsListener = new TcpListener(bindAddress, 443);
        _httpsListener.Start();
        Task.Run(() => AcceptLoop(_httpsListener, true, _cts.Token));
        Log?.Invoke($"HTTPS server listening on {bindAddress}:443");

        try
        {
            _httpListener = new TcpListener(bindAddress, 80);
            _httpListener.Start();
            Task.Run(() => AcceptLoop(_httpListener, false, _cts.Token));
            Log?.Invoke($"HTTP server listening on {bindAddress}:80");
        }
        catch (Exception ex)
        {
            Log?.Invoke($"HTTP port 80 unavailable ({ex.Message}), HTTPS only");
        }

        Log?.Invoke($"Serving files from: {_webRoot}");
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _httpsListener?.Stop(); } catch { }
        try { _httpListener?.Stop(); } catch { }
        _cert?.Dispose();
        _httpsListener = null;
        _httpListener = null;
        _cert = null;
        Log?.Invoke("HTTP/HTTPS server stopped");
    }

    private async Task AcceptLoop(TcpListener listener, bool useTls, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClient(client, useTls), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex)
            {
                Log?.Invoke($"Accept error: {ex.Message}");
            }
        }
    }

    private async Task HandleClient(TcpClient client, bool useTls)
    {
        try
        {
            client.ReceiveTimeout = 30000;
            client.SendTimeout = 10000;
            var remoteIp = ((IPEndPoint)client.Client.RemoteEndPoint!).Address;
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
                RequestReceived?.Invoke(remoteIp, rawUrl);
                var path = parts.Length > 1 ? parts[1].TrimStart('/') : "";
                if (string.IsNullOrEmpty(path) || path == "/") path = "index.html";

                path = path.Split('?')[0].Split('#')[0];
                path = path.Replace('\\', '/');
                if (path.Contains(".."))
                {
                    await SendResponse(stream, 403, "text/plain", "Forbidden"u8.ToArray(), false);
                    break;
                }

                var filePath = Path.Combine(_webRoot, path.Replace('/', Path.DirectorySeparatorChar));

                if (File.Exists(filePath))
                {
                    var bytes = await File.ReadAllBytesAsync(filePath);
                    await SendResponse(stream, 200, GetMimeType(filePath), bytes, true);
                    Log?.Invoke($"{(useTls ? "HTTPS" : "HTTP")} 200: /{path} ({bytes.Length} bytes)");
                }
                else if (path != "index.html")
                {
                    await SendRedirect(stream, "/");
                    Log?.Invoke($"{(useTls ? "HTTPS" : "HTTP")} 302: /{path} -> /");
                }
                else
                {
                    await SendResponse(stream, 404, "text/plain", "Not Found"u8.ToArray(), false);
                    Log?.Invoke($"{(useTls ? "HTTPS" : "HTTP")} 404: /{path}");
                    break;
                }
            }

            client.Close();
        }
        catch (Exception ex)
        {
            Log?.Invoke($"Client error: {ex.Message}");
            try { client.Close(); } catch { }
        }
    }

    private static async Task SendRedirect(Stream stream, string location)
    {
        var header = $"HTTP/1.1 302 Found\r\n" +
                     $"Location: {location}\r\n" +
                     "Content-Length: 0\r\n" +
                     "Connection: keep-alive\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header));
        await stream.FlushAsync();
    }

    private static async Task SendResponse(Stream stream, int status, string contentType, byte[] body, bool keepAlive)
    {
        var statusText = status switch { 200 => "OK", 403 => "Forbidden", 404 => "Not Found", _ => "Error" };
        var conn = keepAlive ? "keep-alive" : "close";
        var header = $"HTTP/1.1 {status} {statusText}\r\n" +
                     $"Content-Type: {contentType}\r\n" +
                     $"Content-Length: {body.Length}\r\n" +
                     "Access-Control-Allow-Origin: *\r\n" +
                     "Cache-Control: no-cache\r\n" +
                     $"Connection: {conn}\r\n\r\n";
        var headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes);
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    private static X509Certificate2 GenerateSelfSignedCert(string hostname)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            $"CN={hostname}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(hostname);
        req.CertificateExtensions.Add(san.Build());

        req.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));

        var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(2));
        return new X509Certificate2(cert.Export(X509ContentType.Pfx));
    }

    private static string GetMimeType(string path)
    {
        return Path.GetExtension(path).ToLower() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "application/javascript; charset=utf-8",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".json" => "application/json",
            ".elf" => "application/octet-stream",
            _ => "application/octet-stream"
        };
    }
}
