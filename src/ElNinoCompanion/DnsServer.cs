using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ElNinoCompanion;

public class DnsServer
{
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private readonly string _redirectDomain = "manuals.playstation.net";
    private IPAddress _redirectTo = IPAddress.Loopback;
    private IPAddress _upstream = IPAddress.Parse("8.8.8.8");

    public event Action<string>? Log;

    public void Start(IPAddress bindAddress, IPAddress redirectTo, IPAddress upstream)
    {
        _redirectTo = redirectTo;
        _upstream = upstream;
        _cts = new CancellationTokenSource();
        _udp = new UdpClient();
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(bindAddress, 53));
        Task.Run(() => ListenLoop(_cts.Token));
        Log?.Invoke($"DNS server listening on {bindAddress}:53");
        Log?.Invoke($"Redirecting {_redirectDomain} -> {_redirectTo}");
        Log?.Invoke($"Upstream DNS: {_upstream}");
    }

    public void Stop()
    {
        _cts?.Cancel();
        _udp?.Close();
        _udp = null;
        Log?.Invoke("DNS server stopped");
    }

    private async Task ListenLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await _udp!.ReceiveAsync(ct);
                _ = Task.Run(() => HandleQuery(result.Buffer, result.RemoteEndPoint), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex)
            {
                Log?.Invoke($"DNS error: {ex.Message}");
            }
        }
    }

    private async Task HandleQuery(byte[] query, IPEndPoint remote)
    {
        try
        {
            var domain = ExtractDomain(query);
            if (domain != null && domain.Equals(_redirectDomain, StringComparison.OrdinalIgnoreCase))
            {
                Log?.Invoke($"DNS: {remote.Address} -> {_redirectDomain} => {_redirectTo}");
                var response = BuildResponse(query, _redirectTo);
                await _udp!.SendAsync(response, response.Length, remote);
            }
            else
            {
                var response = await ForwardToUpstream(query);
                if (response != null)
                    await _udp!.SendAsync(response, response.Length, remote);
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke($"DNS handle error: {ex.Message}");
        }
    }

    private async Task<byte[]?> ForwardToUpstream(byte[] query)
    {
        using var forwarder = new UdpClient();
        forwarder.Client.ReceiveTimeout = 3000;
        var upstream = new IPEndPoint(_upstream, 53);
        await forwarder.SendAsync(query, query.Length, upstream);
        try
        {
            var result = await forwarder.ReceiveAsync();
            return result.Buffer;
        }
        catch { return null; }
    }

    private static string? ExtractDomain(byte[] packet)
    {
        if (packet.Length < 12) return null;
        int pos = 12;
        var sb = new StringBuilder();
        while (pos < packet.Length)
        {
            int len = packet[pos++];
            if (len == 0) break;
            if (pos + len > packet.Length) return null;
            if (sb.Length > 0) sb.Append('.');
            sb.Append(Encoding.ASCII.GetString(packet, pos, len));
            pos += len;
        }
        return sb.ToString();
    }

    private static byte[] BuildResponse(byte[] query, IPAddress ip)
    {
        var ipBytes = ip.GetAddressBytes();
        int questionEnd = 12;
        while (questionEnd < query.Length && query[questionEnd] != 0) questionEnd += query[questionEnd] + 1;
        questionEnd += 5; // null + qtype(2) + qclass(2)

        var resp = new byte[questionEnd + 16];
        Array.Copy(query, resp, questionEnd);

        // header flags: response, authoritative, no recursion
        resp[2] = 0x84; resp[3] = 0x00;
        // QDCOUNT stays 1 (copied from the query); ANCOUNT = 1
        resp[6] = 0x00; resp[7] = 0x01;
        // NSCOUNT = 0 and ARCOUNT = 0. The query often carries an EDNS/OPT record
        // in its Additional section (ARCOUNT=1); since the response body contains
        // only the question + one answer, these counts must be zeroed or the packet
        // is malformed and strict resolvers (e.g. the PS5) reject it.
        resp[8] = 0x00; resp[9] = 0x00;
        resp[10] = 0x00; resp[11] = 0x00;

        int pos = questionEnd;
        // name pointer to question
        resp[pos++] = 0xC0; resp[pos++] = 0x0C;
        // type A
        resp[pos++] = 0x00; resp[pos++] = 0x01;
        // class IN
        resp[pos++] = 0x00; resp[pos++] = 0x01;
        // TTL 60s
        resp[pos++] = 0x00; resp[pos++] = 0x00; resp[pos++] = 0x00; resp[pos++] = 0x3C;
        // rdlength 4
        resp[pos++] = 0x00; resp[pos++] = 0x04;
        // IP
        Array.Copy(ipBytes, 0, resp, pos, 4);

        return resp;
    }
}
