using System.Net.Sockets;
using System.Security.Cryptography;

namespace Base64Transfer;

public record ReceivedFile(string Name, byte[] Bytes, string Hash, bool IsValid);

public static class FileProtocol
{
    public static Task SendFilesAsync(string host, int port, string[] filePaths, Action<string>? onSent = null) =>
        Task.Run(() =>
        {
            using var client = new TcpClient(host, port);
            using var writer = new BinaryWriter(client.GetStream());

            writer.Write(filePaths.Length);
            foreach (string path in filePaths)
            {
                string name = Path.GetFileName(path);
                byte[] data = File.ReadAllBytes(path);
                byte[] hash = SHA256.HashData(data);

                writer.Write(name);
                writer.Write(data.Length);
                writer.Write(hash);
                writer.Write(data);

                onSent?.Invoke($"{name} ({data.Length:N0} bytes) | SHA-256: {Convert.ToHexString(hash)}");
            }
        });

    public static Task<List<ReceivedFile>> ReceiveFilesAsync(TcpClient client) =>
        Task.Run(() =>
        {
            var files = new List<ReceivedFile>();
            using var stream = client.GetStream();
            using var reader = new BinaryReader(stream);

            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string name = Path.GetFileName(reader.ReadString());
                int size = reader.ReadInt32();
                if (size < 0) throw new InvalidDataException("Kích thước file không hợp lệ.");

                byte[] expectedHash = new byte[32];
                stream.ReadExactly(expectedHash);

                byte[] data = new byte[size];
                stream.ReadExactly(data);

                byte[] actualHash = SHA256.HashData(data);
                bool isValid = actualHash.SequenceEqual(expectedHash);

                files.Add(new ReceivedFile(name, data, Convert.ToHexString(actualHash), isValid));
            }
            return files;
        });
}
