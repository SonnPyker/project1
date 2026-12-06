using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Base64Transfer;

public record DeviceInfo(string Ip, string Name, int Port)
{
    public override string ToString() => $"{Name} ({Ip}:{Port})";
}

public static class LanDiscovery
{
    public const int Port = 5001;

    public static async Task RespondAsync(int tcpPort, CancellationToken ct)
    {
        using var udp = new UdpClient();
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any, Port));

        byte[] reply = Encoding.UTF8.GetBytes($"HERE|{Environment.MachineName}|{tcpPort}");

        while (!ct.IsCancellationRequested)
        {
            var req = await udp.ReceiveAsync(ct);
            if (Encoding.UTF8.GetString(req.Buffer) == "DISCOVER")
                await udp.SendAsync(reply, req.RemoteEndPoint, ct);
        }
    }

    public static async Task<List<DeviceInfo>> ScanAsync(int timeoutMs = 1500)
    {
        var devices = new List<DeviceInfo>();
        var seen = new HashSet<string>();

        using var udp = new UdpClient(0) { EnableBroadcast = true };
        byte[] msg = Encoding.UTF8.GetBytes("DISCOVER");

        foreach (IPAddress ip in GetBroadcastIps())
        {
            try { await udp.SendAsync(msg, new IPEndPoint(ip, Port)); }
            catch (SocketException) { }
        }

        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            while (true)
            {
                var res = await udp.ReceiveAsync(cts.Token);
                string[] parts = Encoding.UTF8.GetString(res.Buffer).Split('|');
                if (parts.Length != 3 || parts[0] != "HERE" || !int.TryParse(parts[2], out int tcpPort))
                    continue;

                string ip = res.RemoteEndPoint.Address.ToString();
                if (seen.Add($"{ip}:{tcpPort}"))
                    devices.Add(new DeviceInfo(ip, parts[1], tcpPort));
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) { }

        return devices;
    }

    private static List<IPAddress> GetBroadcastIps()
    {
        var ips = new List<IPAddress> { IPAddress.Broadcast };
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

            foreach (var addr in nic.GetIPProperties().UnicastAddresses)
            {
                if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;

                byte[] ip = addr.Address.GetAddressBytes();
                byte[] mask = addr.IPv4Mask.GetAddressBytes();
                byte[] bcast = new byte[4];
                for (int i = 0; i < 4; i++)
                    bcast[i] = (byte)(ip[i] | ~mask[i]);

                ips.Add(new IPAddress(bcast));
            }
        }
        return ips;
    }
}
