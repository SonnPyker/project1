using System.Net;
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
        using var udp = new UdpClient(Port);
        string replyText = $"HERE|{Environment.MachineName}|{tcpPort}";
        byte[] replyBytes = Encoding.UTF8.GetBytes(replyText);

        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult req = await udp.ReceiveAsync(ct);
            string message = Encoding.UTF8.GetString(req.Buffer);

            if (message == "DISCOVER")
            {
                await udp.SendAsync(replyBytes, req.RemoteEndPoint, ct);
            }
        }
    }

    public static async Task<List<DeviceInfo>> ScanAsync()
    {
        var devices = new List<DeviceInfo>();

        using var udp = new UdpClient();
        udp.EnableBroadcast = true;

        byte[] requestBytes = Encoding.UTF8.GetBytes("DISCOVER");
        var broadcastEndPoint = new IPEndPoint(IPAddress.Broadcast, Port);
        await udp.SendAsync(requestBytes, broadcastEndPoint);

        using var cts = new CancellationTokenSource(1500);
        try
        {
            while (true)
            {
                UdpReceiveResult res = await udp.ReceiveAsync(cts.Token);
                string reply = Encoding.UTF8.GetString(res.Buffer);
                string[] parts = reply.Split('|');

                if (parts.Length == 3 && parts[0] == "HERE" && int.TryParse(parts[2], out int tcpPort))
                {
                    string ip = res.RemoteEndPoint.Address.ToString();
                    string machineName = parts[1];
                    devices.Add(new DeviceInfo(ip, machineName, tcpPort));
                }
            }
        }
        catch (OperationCanceledException)
        {
        }

        return devices;
    }
}
