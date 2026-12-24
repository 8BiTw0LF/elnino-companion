using System;
using System.IO;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace ElNinoCompanion;

public static class PayloadSender
{
    public static async Task SendAsync(string host, int port, byte[] payload, Action<int> onProgress)
    {
        using var client = new TcpClient();
        client.SendTimeout = 10000;
        await client.ConnectAsync(host, port);
        var stream = client.GetStream();

        int chunkSize = 4096;
        int sent = 0;
        while (sent < payload.Length)
        {
            int end = Math.Min(sent + chunkSize, payload.Length);
            await stream.WriteAsync(payload.AsMemory(sent, end - sent));
            sent = end;
            onProgress((sent * 100) / payload.Length);
        }

        await stream.FlushAsync();
    }
}
