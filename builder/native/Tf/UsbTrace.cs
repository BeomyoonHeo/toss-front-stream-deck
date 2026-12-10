// Windows 64비트 USB-UCX 이벤트 추적(.etl)에서 1세대 로더 전송의 제어 요청 결과를 요약한다.
using System.Buffers.Binary;
using System.Text.Json;

namespace Tf;

public static class UsbTrace
{
    const string PowerShell = """
        $ErrorActionPreference = 'Stop'
        $events = Get-WinEvent -Path $env:TF_GEN1_USB_TRACE_PATH -Oldest | Where-Object {
            $_.ProviderName -eq 'Microsoft-Windows-USB-UCX' -and $_.Id -eq 21
        }
        $records = foreach ($entry in $events) {
            [xml] $xml = $entry.ToXml()
            $urb = $xml.Event.EventData.ComplexData | Where-Object Name -eq 'fid_UCX_URB_CONTROL_TRANSFER'
            [pscustomobject]@{
                time = $entry.TimeCreated.ToString('HH:mm:ss.fff')
                version = [int] $entry.Version
                urb = $urb.InnerText
                device = ($xml.Event.EventData.Data | Where-Object Name -eq 'fid_UsbDevice').'#text'
            }
        }
        ConvertTo-Json -InputObject @($records) -Compress
        """;

    static readonly Dictionary<(byte, byte, ushort, ushort), string> Requests = new()
    {
        [(0x80, 0, 0, 0)] = "GET_STATUS",
        [(0x80, 6, 0x0100, 0)] = "GET_DESCRIPTOR",
        [(0x80, 8, 0, 0)] = "GET_CONFIGURATION",
        [(0x40, 0x0C, 0, 0x0471)] = "DDR loader",
        [(0x40, 0x0C, 0, 0x0472)] = "USB loader",
    };

    static readonly Dictionary<uint, string> Statuses = new()
    {
        [0] = "SUCCESS", [0xC0000004] = "STALL_PID", [0xC0000005] = "DEV_NOT_RESPONDING", [0xC0000011] = "XACT_ERROR",
    };

    public record Record(string? Device, string Time, int Version, string? Urb);

    public record Transfer(string Time, string Request, int Requested, uint Completed, uint Status);

    /// <summary>(로더 요청으로 기기를 특정했는지, 전송 목록). 특정했으면 그 기기의 전송만 남긴다.</summary>
    public static (bool Scoped, List<Transfer> Transfers) Summarize(IEnumerable<Record> records)
    {
        var transfers = new List<(string? Device, Transfer T)>();
        foreach (var row in records)
        {
            var raw = Convert.FromHexString(row.Urb ?? "");
            // USB-UCX event 21 의 버전 0·1, 64비트 URB 포인터.
            if (row.Version is not (0 or 1) || raw.Length != 136)
                continue;
            var s = raw.AsSpan(128);
            var key = (s[0], s[1], BinaryPrimitives.ReadUInt16LittleEndian(s[2..]), BinaryPrimitives.ReadUInt16LittleEndian(s[4..]));
            if (!Requests.TryGetValue(key, out var request))
                continue;
            var status = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(4));
            var completed = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(36));
            transfers.Add((row.Device, new Transfer(row.Time, request, BinaryPrimitives.ReadUInt16LittleEndian(s[6..]), completed, status)));
        }
        var targets = transfers.Where(t => t.T.Request is "DDR loader" or "USB loader").Select(t => t.Device).ToHashSet();
        return (targets.Count > 0, transfers.Where(t => targets.Count == 0 || targets.Contains(t.Device)).Select(t => t.T).ToList());
    }

    public static void Run(string trace)
    {
        if (!Common.Windows)
            throw new ToolExit("USB 추적 파일은 Windows 에서만 읽을 수 있습니다.");
        var path = Path.GetFullPath(trace);
        if (!File.Exists(path))
            throw new ToolExit($"추적 파일이 없습니다: {path}");
        var r = Common.Run("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", PowerShell],
                           env: new Dictionary<string, string> { ["TF_GEN1_USB_TRACE_PATH"] = path });
        if (r.Code != 0)
            throw new ToolExit($"USB-UCX 추적을 읽지 못했습니다: {r.Err.Trim()}");
        var records = new List<Record>();
        using (var doc = JsonDocument.Parse(r.Out))
            foreach (var e in doc.RootElement.EnumerateArray())
                records.Add(new Record(e.GetProperty("device").GetString(), e.GetProperty("time").GetString() ?? "",
                                       e.GetProperty("version").GetInt32(), e.GetProperty("urb").GetString()));
        var (scoped, transfers) = Summarize(records);
        if (transfers.Count == 0)
            throw new ToolExit("이 추적에 해당하는 64비트 USB-UCX 제어 전송 완료 기록이 없습니다.");
        if (!scoped)
            Console.WriteLine("기기를 특정할 로더 요청이 없습니다. 다른 USB 기기의 기록이 섞여 있을 수 있습니다.");
        Console.WriteLine($"{"Time",-13} {"Request",-18} {"Bytes",11}  USB status");
        foreach (var t in transfers)
            Console.WriteLine($"{t.Time,-13} {t.Request,-18} {t.Completed,5}/{t.Requested,-5}  " +
                              $"0x{t.Status:X8} {Statuses.GetValueOrDefault(t.Status, "")}");
    }
}
