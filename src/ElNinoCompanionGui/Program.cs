using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;

namespace ElNinoCompanion;

internal static class Program
{
    // Entry point.
    //   (no args)            -> launches the Avalonia GUI (runs as the normal user)
    //   --serve <redirectIp> -> headless server mode, run as root via pkexec by the GUI.
    //                           Binds DNS/HTTP on privileged ports, logs to stdout,
    //                           and shuts down cleanly when its stdin is closed (EOF)
    //                           or on SIGTERM/SIGINT.
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--serve")
        {
            var redirect = (args.Length > 1 && IPAddress.TryParse(args[1], out var ip))
                ? ip : IPAddress.Loopback;
            return RunServer(redirect);
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static int RunServer(IPAddress redirectTo)
    {
        try
        {
            var webRoot = ExtractWebFiles();

            var http = new HttpServer();
            http.Log += Console.WriteLine;
            var dns = new DnsServer();
            dns.Log += Console.WriteLine;

            // Bind on all interfaces; answer manuals.playstation.net with the PC's LAN IP.
            http.Start(IPAddress.Any, webRoot);
            dns.Start(IPAddress.Any, redirectTo, IPAddress.Parse("8.8.8.8"));

            Console.WriteLine($"Servers running. DNS redirect -> {redirectTo}. Ready.");
            Console.Out.Flush();

            var exit = new ManualResetEventSlim(false);

            using var sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => exit.Set());
            using var sigInt = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx => { ctx.Cancel = true; exit.Set(); });

            // When the GUI closes our stdin pipe, Console.Read() returns -1 (EOF) -> stop.
            _ = Task.Run(() =>
            {
                try { while (Console.Read() != -1) { } } catch { }
                exit.Set();
            });

            exit.Wait();

            dns.Stop();
            http.Stop();
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"serve error: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    private static string ExtractWebFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ElNinoCompanion_www");
        if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        Directory.CreateDirectory(tempDir);

        var assembly = Assembly.GetExecutingAssembly();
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
        }
        return tempDir;
    }
}
