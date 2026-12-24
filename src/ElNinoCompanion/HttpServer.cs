using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace ElNinoCompanion;

public class HttpServer
{
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private string _webRoot = "";

    public event Action<string>? Log;

    public void Start(IPAddress bindAddress, int port, string webRoot)
    {
        _webRoot = webRoot;
        _cts = new CancellationTokenSource();
        _listener = new HttpListener();
        try
        {
            _listener.Prefixes.Add($"http://+:{port}/");
            _listener.Start();
        }
        catch (HttpListenerException)
        {
            _listener.Close();
            _listener = new HttpListener();
            _listener.Prefixes.Add($"http://{bindAddress}:{port}/");
            _listener.Start();
            Log?.Invoke($"Bound to {bindAddress} only (run as admin for all interfaces)");
        }
        Task.Run(() => ListenLoop(_cts.Token));
        Log?.Invoke($"HTTP server listening on port {port}");
        Log?.Invoke($"Serving files from: {_webRoot}");
    }

    public void Stop()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener = null;
        Log?.Invoke("HTTP server stopped");
    }

    private async Task ListenLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var ctx = await _listener!.GetContextAsync();
                _ = Task.Run(() => HandleRequest(ctx), ct);
            }
            catch (ObjectDisposedException) { break; }
            catch (HttpListenerException) { break; }
            catch (Exception ex)
            {
                Log?.Invoke($"HTTP error: {ex.Message}");
            }
        }
    }

    private async Task HandleRequest(HttpListenerContext ctx)
    {
        var path = ctx.Request.Url?.AbsolutePath?.TrimStart('/') ?? "";
        if (string.IsNullOrEmpty(path)) path = "index.html";

        // block path traversal
        path = path.Replace('\\', '/');
        if (path.Contains(".."))
        {
            ctx.Response.StatusCode = 403;
            ctx.Response.Close();
            return;
        }

        var filePath = Path.Combine(_webRoot, path.Replace('/', Path.DirectorySeparatorChar));

        try
        {
            if (File.Exists(filePath))
            {
                var bytes = await File.ReadAllBytesAsync(filePath);
                ctx.Response.ContentType = GetMimeType(filePath);
                ctx.Response.ContentLength64 = bytes.Length;
                ctx.Response.Headers.Add("Access-Control-Allow-Origin", "*");
                ctx.Response.Headers.Add("Cache-Control", "no-cache");
                await ctx.Response.OutputStream.WriteAsync(bytes);
                Log?.Invoke($"HTTP 200: /{path} ({bytes.Length} bytes)");
            }
            else
            {
                ctx.Response.StatusCode = 404;
                var body = System.Text.Encoding.UTF8.GetBytes("404 Not Found");
                ctx.Response.ContentLength64 = body.Length;
                await ctx.Response.OutputStream.WriteAsync(body);
                Log?.Invoke($"HTTP 404: /{path}");
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke($"HTTP serve error: {ex.Message}");
            ctx.Response.StatusCode = 500;
        }
        finally
        {
            ctx.Response.Close();
        }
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
