using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Base64Transfer;

public class MainForm : Form
{
    private readonly TextBox txtIp = new() { Text = "127.0.0.1", Width = 115 };
    private readonly NumericUpDown numSendPort = NewPortBox();
    private readonly Button btnScan = new() { Text = "Quét LAN", AutoSize = true };
    private readonly ComboBox cboDevices = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly Button btnChoose = new() { Text = "Chọn file...", AutoSize = true };
    private readonly Button btnClear = new() { Text = "Xóa", AutoSize = true, Enabled = false };
    private readonly Button btnSend = new() { Text = "Gửi", AutoSize = true, Enabled = false };
    private readonly ListBox lstSend = NewListBox();

    private readonly NumericUpDown numListenPort = NewPortBox();
    private readonly Button btnListen = new() { Text = "Bắt đầu nhận", AutoSize = true };
    private readonly ListBox lstReceive = NewListBox();

    private readonly TextBox txtHex = NewReadOnlyBox();
    private readonly TextBox txtLog = NewReadOnlyBox();

    private readonly List<string> selectedFiles = [];
    private TcpListener? listener;
    private CancellationTokenSource? listenCts;

    private const int HexPreviewBytes = 512;

    private const string FileFilter =
        "Tất cả file|*.*" +
        "|Ảnh|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico" +
        "|Tài liệu|*.pdf;*.doc;*.docx;*.xls;*.xlsx;*.ppt;*.pptx;*.txt" +
        "|Âm thanh / video|*.mp3;*.wav;*.mp4;*.mkv;*.avi" +
        "|File nén|*.zip;*.rar;*.7z";

    public MainForm()
    {
        Text = "Truyền file nhị phân qua LAN";
        Size = new Size(1050, 720);
        StartPosition = FormStartPosition.CenterScreen;

        var sendBar = NewBar(
            new Label { Text = "IP nhận:", AutoSize = true, Anchor = AnchorStyles.Left },
            txtIp,
            new Label { Text = "Port:", AutoSize = true, Anchor = AnchorStyles.Left },
            numSendPort,
            btnScan,
            cboDevices,
            btnChoose,
            btnClear,
            btnSend);

        var receiveBar = NewBar(
            new Label { Text = "Port:", AutoSize = true, Anchor = AnchorStyles.Left },
            numListenPort,
            btnListen);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new Padding(6) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        layout.Controls.Add(NewGroup("GỬI (danh sách file đã chọn)", lstSend, sendBar), 0, 0);
        layout.Controls.Add(NewGroup("NHẬN (file đã nhận hợp lệ)", lstReceive, receiveBar), 1, 0);
        layout.Controls.Add(NewGroup($"Bytes của file dạng hex ({HexPreviewBytes} byte đầu)", txtHex), 0, 1);
        layout.Controls.Add(NewGroup("Nhật ký", txtLog), 1, 1);
        Controls.Add(layout);

        btnScan.Click += async (_, _) => await ScanLanAsync();
        cboDevices.SelectedIndexChanged += (_, _) => SelectDevice();
        btnChoose.Click += (_, _) => ChooseFiles();
        btnClear.Click += (_, _) => ClearFiles();
        btnSend.Click += async (_, _) => await SendFilesAsync();
        btnListen.Click += (_, _) => ToggleListening();
        FormClosing += (_, _) => StopListening();
    }

    private async Task ScanLanAsync()
    {
        btnScan.Enabled = false;
        cboDevices.Items.Clear();
        Log("Đang quét LAN...");

        var devices = await LanDiscovery.ScanAsync();
        foreach (var d in devices) cboDevices.Items.Add(d);

        if (devices.Count == 0)
        {
            Log("Không tìm thấy máy nào.");
        }
        else
        {
            Log($"Tìm thấy {devices.Count} máy: {string.Join(", ", devices)}");
            cboDevices.SelectedIndex = 0;
        }
        btnScan.Enabled = true;
    }

    private void SelectDevice()
    {
        if (cboDevices.SelectedItem is not DeviceInfo d) return;
        txtIp.Text = d.Ip;
        numSendPort.Value = Math.Clamp(d.Port, numSendPort.Minimum, numSendPort.Maximum);
    }

    private void ChooseFiles()
    {
        using var dialog = new OpenFileDialog { Filter = FileFilter, Multiselect = true };
        if (dialog.ShowDialog() != DialogResult.OK) return;

        int added = 0;
        foreach (string file in dialog.FileNames)
        {
            if (!selectedFiles.Contains(file))
            {
                selectedFiles.Add(file);
                lstSend.Items.Add(Path.GetFileName(file));
                added++;
            }
        }

        if (selectedFiles.Count > 0)
        {
            txtHex.Text = ToHex(File.ReadAllBytes(selectedFiles[^1]));
            btnSend.Enabled = true;
            btnClear.Enabled = true;
            btnSend.Text = $"Gửi ({selectedFiles.Count} file)";
        }
        Log($"Đã thêm {added} file (tổng {selectedFiles.Count} file).");
    }

    private void ClearFiles()
    {
        selectedFiles.Clear();
        lstSend.Items.Clear();
        btnSend.Enabled = false;
        btnClear.Enabled = false;
        btnSend.Text = "Gửi";
    }

    private async Task SendFilesAsync()
    {
        if (selectedFiles.Count == 0) return;
        btnSend.Enabled = false;
        try
        {
            string host = txtIp.Text.Trim();
            int port = (int)numSendPort.Value;
            await FileProtocol.SendFilesAsync(host, port, selectedFiles.ToArray(),
                info => BeginInvoke(() => Log($"Đã gửi: {info}")));
            Log($"Xong! Đã gửi {selectedFiles.Count} file tới {host}:{port}");
        }
        catch (Exception ex)
        {
            Log("LỖI gửi: " + ex.Message);
        }
        finally
        {
            btnSend.Enabled = selectedFiles.Count > 0;
        }
    }

    private void ToggleListening()
    {
        if (listener is null) _ = ListenLoopAsync();
        else StopListening();
    }

    private async Task ListenLoopAsync()
    {
        int port = (int)numListenPort.Value;
        try
        {
            listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
        }
        catch (Exception ex)
        {
            Log("LỖI mở cổng: " + ex.Message);
            listener = null;
            return;
        }

        listenCts = new CancellationTokenSource();
        btnListen.Text = "Dừng nhận";
        numListenPort.Enabled = false;
        Log($"Đang nghe TCP:{port} & UDP:{LanDiscovery.Port} (IP: {string.Join(", ", LocalIPv4())})");

        _ = RespondUdpAsync(port, listenCts.Token);

        try
        {
            while (true)
            {
                using TcpClient client = await listener.AcceptTcpClientAsync(listenCts.Token);
                Log($"Kết nối từ {client.Client.RemoteEndPoint}");
                await HandleClientAsync(client);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log("LỖI nhận: " + ex.Message); }
        finally { StopListening(); }
    }

    private async Task RespondUdpAsync(int tcpPort, CancellationToken ct)
    {
        try { await LanDiscovery.RespondAsync(tcpPort, ct); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log("LỖI UDP: " + ex.Message); }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        try
        {
            var files = await FileProtocol.ReceiveFilesAsync(client);
            string folder = Path.Combine(AppContext.BaseDirectory, "Received");
            Directory.CreateDirectory(folder);

            foreach (var f in files)
            {
                if (!f.IsValid)
                {
                    Log($"SAI SHA-256: {f.Name} ({f.Hash}) -> bỏ qua!");
                    continue;
                }

                string savePath = Path.Combine(folder, f.Name);
                await File.WriteAllBytesAsync(savePath, f.Bytes);
                Log($"Nhận OK: {f.Name} ({f.Bytes.Length:N0} bytes) | SHA-256: {f.Hash} -> {savePath}");
                lstReceive.Items.Add(f.Name);
                txtHex.Text = ToHex(f.Bytes);
            }
        }
        catch (Exception ex)
        {
            Log("LỖI nhận file: " + ex.Message);
        }
    }

    private void StopListening()
    {
        listenCts?.Cancel();
        listener?.Stop();
        listener = null;
        btnListen.Text = "Bắt đầu nhận";
        numListenPort.Enabled = true;
    }

    private static string ToHex(byte[] bytes)
    {
        int count = Math.Min(bytes.Length, HexPreviewBytes);
        var sb = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            sb.Append(bytes[i].ToString("X2")).Append(' ');
            if (i % 16 == 15) sb.AppendLine();
        }
        if (bytes.Length > count) sb.AppendLine().Append($"... (còn {bytes.Length - count:N0} bytes)");
        return sb.ToString();
    }

    private void Log(string message) =>
        txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");

    private static IEnumerable<string> LocalIPv4() =>
        Dns.GetHostAddresses(Dns.GetHostName())
           .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
           .Select(a => a.ToString());

    private static NumericUpDown NewPortBox() => new() { Minimum = 1, Maximum = 65535, Value = 5000, Width = 70 };

    private static ListBox NewListBox() => new()
    {
        Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Segoe UI", 10)
    };

    private static TextBox NewReadOnlyBox() => new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 9)
    };

    private static FlowLayoutPanel NewBar(params Control[] controls)
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        bar.Controls.AddRange(controls);
        return bar;
    }

    private static GroupBox NewGroup(string title, Control fill, Control? top = null)
    {
        var group = new GroupBox { Text = title, Dock = DockStyle.Fill };
        group.Controls.Add(fill);
        if (top is not null) group.Controls.Add(top);
        return group;
    }
}
