// 2세대(PLF20WH, Qualcomm) EDL 통신: Sahara 로 Firehose 를 기기 RAM 에 올리고, Firehose XML 명령으로 UFS 를 읽고 쓴다.
//
// 예전 Python 도구가 쓰던 bkerler/edl(커밋 01f84bf9)의 UsbClass·sahara·firehose 와 같은 순서·같은 바이트를 보낸다.
// 다른 점: 실패 경로에서 nandprg·streaming 탐색 바이트를 보내지 않고 멈춘다. 쓰기 시간 제한을 1초 → 10초로 늘리고
// 실패하면 바로 멈춘다(edl 은 쓰기 실패를 무시하고 넘어갔다).
using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;

namespace Tf;

public sealed class EdlException(string message) : Exception(message);

public sealed class Edl : IDisposable
{
    public const ushort Vid = 0x05C6, Pid = 0x9008;
    public const int Sector = 4096;
    public const string Label = "2세대 EDL(05c6:9008)";
    const int WriteTimeoutMs = 10000;

    readonly IUsbDevice dev;
    readonly IUsbPipe pipe;
    readonly byte[] buffer = new byte[1 << 20];
    readonly List<(int Lun, long Start, long Count)>? writes;
    long pending;                  // 허용된 program 명령 뒤에 아직 보내도 되는 데이터 바이트
    bool guarded;                  // Firehose 가 올라간 뒤로는 읽기 외 명령을 막는다

    /// <summary>EDL 읽기 시간 제한(ms). edl 의 cdc.timeout 과 같은 뜻. 0 이면 pyusb 기본값 1000 ms.</summary>
    int timeoutMs;

    public string Chip { get; }
    public int MaxPayloadToTarget { get; private set; } = 1048576;
    int maxXml = 4096;
    string memoryName = "ufs";

    Edl(IUsbDevice dev, IUsbPipe pipe, string chip, List<(int, long, long)>? writes)
    {
        this.dev = dev;
        this.pipe = pipe;
        Chip = chip;
        this.writes = writes;
    }

    public void Dispose() => dev.Dispose();

    // ----------------------------------------------------------------------- 연결

    /// <summary>EDL 기기에 Firehose 를 올리고(이미 올라가 있으면 그대로 쓰고) 붙는다. 그 뒤로는 읽기 외 명령을 막는다.
    /// writes: install·restore 만 넘긴다. [(lun, 시작 섹터, 섹터 수)] 범위 안의 program 명령과
    /// 그 명령이 선언한 만큼의 데이터만 추가로 허용한다. erase·patch·power 등은 계속 막는다.</summary>
    public static Edl Connect(string firehosePath, string firehoseSha, List<(int Lun, long Start, long Count)>? writes = null)
    {
        if (Common.Sha256File(firehosePath) != firehoseSha)
            throw new EdlException($"Firehose 해시가 다릅니다: {firehosePath}");
        var programmer = File.ReadAllBytes(firehosePath);

        var found = Usb.Host.Find(Vid, Pid);
        if (found.Count == 0)
            throw new EdlException("EDL 기기를 찾지 못했습니다 (05c6:9008).");
        foreach (var other in found.Skip(1))
            other.Dispose();
        var dev = found[0];
        IUsbPipe pipe;
        string product;
        try
        {
            pipe = dev.Claim(null);
            product = dev.Product ?? "";
        }
        catch (UsbException e)
        {
            dev.Dispose();
            throw new EdlException($"EDL 기기를 열지 못했습니다: {e.Message}\n{Common.DriverHint}");
        }
        var m = System.Text.RegularExpressions.Regex.Match(product, "SN:([0-9A-Fa-f]{8})");
        if (!m.Success)
        {
            dev.Dispose();
            throw new EdlException("USB product 에서 칩 시리얼(SN:)을 읽지 못했습니다.");
        }
        var edl = new Edl(dev, pipe, m.Groups[1].Value.ToLowerInvariant(), writes);
        try
        {
            edl.Start(programmer);
        }
        catch
        {
            edl.Dispose();
            throw;
        }
        return edl;
    }

    void Start(byte[] programmer)
    {
        // Sahara: edl.py 와 같은 순서(hello → 정보 조회 → hello → 프로그래머 전송)로 RAM 에만 올린다.
        timeoutMs = 100;
        var (mode, hello) = SaharaConnect();
        if (mode == "sahara" && hello is { } h && h.Mode != SaharaModeMemoryDebug)
        {
            timeoutMs = 0;
            SaharaInfo();
            (mode, hello) = SaharaConnect();
            if (mode == "sahara")
                mode = UploadLoader(programmer);
            if (mode != "firehose")
                throw new EdlException($"Firehose 적재에 실패했습니다 (mode='{mode}').");
            Console.WriteLine("Firehose 적재 완료");
        }
        else if (mode == "firehose")
            Console.WriteLine("이미 올라가 있는 Firehose 를 씁니다.");
        else
            throw new EdlException($"기기가 예상하지 못한 상태입니다 (mode='{mode}'). 전원을 모두 뺐다가 EDL 로 다시 들어가세요.");

        guarded = true;
        FirehoseConnect();
        if (!Configure(0) || memoryName.ToLowerInvariant() != "ufs")
            throw new EdlException("Firehose 구성에 실패했습니다.");
        timeoutMs = 10000;
    }

    // ----------------------------------------------------------------------- USB 전송 (edl UsbClass 와 같게)

    /// <summary>한 번의 전송을 받는다. 길이 0 패킷은 건너뛰고, 시간 안에 아무것도 오지 않으면 빈 배열.</summary>
    byte[] RawRead(int? timeout = null)
    {
        var t = timeout ?? timeoutMs;
        while (true)
        {
            int n;
            try
            {
                n = pipe.Read(buffer, t == 0 ? 1000 : t);
            }
            catch (UsbException e) when (e.IsTimeout)
            {
                return [];
            }
            if (n > 0)
                return buffer[..n];
        }
    }

    internal void Write(ReadOnlySpan<byte> data)
    {
        if (guarded)
            Guard(data);
        pipe.Write(data, WriteTimeoutMs);
    }

    internal void Write(string text) => Write(Encoding.UTF8.GetBytes(text));

    /// <summary>Firehose 가 올라간 뒤 보내는 모든 것을 검사한다. read·configure·nop·getstorageinfo 와
    /// writes 범위 안의 program(과 그 데이터)만 보낸다. 나머지는 보내기 전에 멈춘다.</summary>
    void Guard(ReadOnlySpan<byte> data)
    {
        if (pending > 0)
        {
            if (data.Length > pending)
                throw new EdlException("program 이 선언한 것보다 많은 데이터를 보내려 했습니다.");
            pending -= data.Length;
            return;
        }
        if (data.Length == 0)          // 데이터 끝 표시(빈 패킷)
            return;
        var text = Encoding.UTF8.GetString(data);
        XElement? cmd = null;
        try
        {
            var root = XDocument.Parse(text).Root;
            if (root is { Name.LocalName: "data" } && root.Elements().Count() == 1)
                cmd = root.Elements().First();
        }
        catch (System.Xml.XmlException)
        {
        }
        if (cmd is not null && cmd.Name.LocalName is "configure" or "nop" or "read" or "getstorageinfo")
            return;
        if (cmd is { Name.LocalName: "program" } && writes is not null)
        {
            if (int.TryParse((string?)cmd.Attribute("physical_partition_number"), out var lun) &&
                long.TryParse((string?)cmd.Attribute("start_sector"), out var start) &&
                long.TryParse((string?)cmd.Attribute("num_partition_sectors"), out var count) &&
                (string?)cmd.Attribute("SECTOR_SIZE_IN_BYTES") == Sector.ToString() && count > 0 &&
                writes.Any(w => w.Lun == lun && w.Start <= start && start + count <= w.Start + w.Count))
            {
                pending = count * Sector;
                return;
            }
        }
        var shown = Encoding.Latin1.GetString(data[..Math.Min(160, data.Length)]);
        throw new EdlException("허용되지 않은 명령이 차단됐습니다: " + shown);
    }

    // ----------------------------------------------------------------------- Sahara

    const uint HelloReq = 0x01, HelloRsp = 0x02, ReadData = 0x03, EndTransfer = 0x04, DoneReq = 0x05;
    const uint CmdReady = 0x0B, SwitchMode = 0x0C, ExecuteReq = 0x0D, ExecuteRsp = 0x0E, ExecuteData = 0x0F, ReadData64 = 0x12;
    const uint SaharaModeImageTxPending = 0, SaharaModeMemoryDebug = 2, SaharaModeCommand = 3;

    record struct Hello(uint Version, uint VersionMin, uint MaxCmdLen, uint Mode);

    static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));

    static byte[] Pack(params uint[] values)
    {
        var b = new byte[values.Length * 4];
        for (var i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(i * 4), values[i]);
        return b;
    }

    static bool HasXml(byte[] b) => b.AsSpan().IndexOf("<?xml"u8) >= 0;

    (string Mode, Hello? Hello) SaharaConnect()
    {
        var v = RawRead();
        if (v.Length > 1)
        {
            if (v[0] == HelloReq && v.Length >= 48)
                return ("sahara", new Hello(U32(v, 8), U32(v, 12), U32(v, 16), U32(v, 20)));
            if (v[0] == EndTransfer)
                return ("sahara", null);
            if (HasXml(v))
                return ("firehose", null);
            return ("", null);
        }
        // 아무것도 오지 않으면 Firehose 가 이미 떠 있는지 nop 으로 묻는다.
        Write("<?xml version=\"1.0\" ?><data><nop /></data>"u8);
        var res = RawRead();
        if (HasXml(res))
            return ("firehose", null);
        return (res.Length > 0 && res[0] == EndTransfer ? "sahara" : "", null);
    }

    /// <summary>Sahara 응답 하나. (명령, 받은 바이트). 아무것도 오지 않으면 실패.</summary>
    (uint Cmd, byte[] Raw) SaharaResponse(string what)
    {
        var v = RawRead();
        if (v.Length < 8)
            throw new EdlException($"Sahara {what} 응답이 없습니다.");
        return (U32(v, 0), v);
    }

    void SaharaHello(uint mode) => Write(Pack(HelloRsp, 0x30, 2, 1, 0, mode, 0, 0, 0, 0, 0, 0));

    byte[] SaharaExec(uint command)
    {
        Write(Pack(ExecuteReq, 0xC, command));
        var (cmd, raw) = SaharaResponse("명령 실행");
        if (cmd != ExecuteRsp || raw.Length < 16)
            throw new EdlException($"Sahara 명령 실행 응답이 다릅니다 (0x{cmd:x}).");
        Write(Pack(ExecuteData, 0xC, command));
        return RawRead();
    }

    /// <summary>edl cmd_info: 명령 모드로 들어가 시리얼·HWID·PK 해시를 읽고 다시 hello 를 받게 한다.
    /// 읽은 값은 쓰지 않는다(화면에도 찍지 않는다). edl 과 같은 순서를 지키려고 묻는다.</summary>
    void SaharaInfo()
    {
        SaharaHello(SaharaModeCommand);
        var (cmd, _) = SaharaResponse("명령 모드");
        if (cmd != CmdReady)
            throw new EdlException("Sahara 정보 조회에 실패했습니다.");
        if (SaharaExec(0x01).Length < 4)                  // 시리얼
            throw new EdlException("Sahara 정보 조회에 실패했습니다.");
        SaharaExec(0x02);                                // HWID
        SaharaExec(0x03);                                // PK 해시
        Write(Pack(SwitchMode, 0xC, SaharaModeCommand));
    }

    string UploadLoader(byte[] programmer)
    {
        SaharaHello(SaharaModeImageTxPending);
        var mode = "";
        while (true)
        {
            var (cmd, raw) = SaharaResponse("프로그래머 전송");
            ulong id, offset, length;
            if (cmd == ReadData64 && raw.Length >= 32)
                (id, offset, length) = (BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan(8)),
                                        BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan(16)),
                                        BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan(24)));
            else if (cmd == ReadData && raw.Length >= 20)
                (id, offset, length) = (U32(raw, 8), U32(raw, 12), U32(raw, 16));
            else if (cmd == EndTransfer && raw.Length >= 16)
            {
                var status = U32(raw, 12);
                if (status != 0)
                    throw new EdlException($"기기가 Firehose 를 받지 않았습니다 (Sahara 상태 0x{status:x}).");
                Write(Pack(DoneReq, 0x8));
                SaharaResponse("전송 완료");                   // DONE_RSP. edl 과 같이 내용은 따지지 않는다
                Thread.Sleep(300);
                return mode;
            }
            else
                throw new EdlException($"Firehose 전송 중 예상하지 못한 Sahara 응답 (0x{cmd:x}).");
            mode = id switch { 0x7 => "nandprg", 0xB => "enandprg", >= 0xC => "firehose", _ => mode };
            if (offset + length > int.MaxValue)
                throw new EdlException("Sahara 가 너무 큰 범위를 요청했습니다.");
            // 파일 끝을 넘는 요청은 0xFF 로 채운다(edl 과 같게).
            var part = new byte[length];
            Array.Fill(part, (byte)0xFF);
            if ((long)offset < programmer.Length)
                programmer.AsSpan((int)offset, (int)Math.Min(length, (ulong)programmer.Length - offset)).CopyTo(part);
            Write(part);
        }
    }

    // ----------------------------------------------------------------------- Firehose

    /// <summary>XML 문서들(&lt;?xml 로 나뉨) 의 &lt;response&gt; 속성을 하나로 합친다.</summary>
    public static Dictionary<string, string> GetResponse(byte[] input)
    {
        var content = new Dictionary<string, string>();
        foreach (var doc in Documents(input))
            foreach (var r in doc.Elements("response"))
                foreach (var a in r.Attributes())
                    content[a.Name.LocalName] = a.Value;
        return content;
    }

    public static List<string> GetLog(byte[] input) =>
        Documents(input).SelectMany(d => d.Elements("log")).Select(l => (string?)l.Attribute("value"))
                        .Where(v => v is not null).Select(v => v!).ToList();

    static IEnumerable<XElement> Documents(byte[] input)
    {
        var text = Encoding.UTF8.GetString(input);
        foreach (var piece in text.Split("<?xml"))
            if (piece.Length > 0)
                yield return XDocument.Parse("<?xml" + piece).Root!;
    }

    /// <summary>XML 명령을 보내고 &lt;response 가 올 때까지 받는다. (상태, 응답 속성, 받은 바이트)</summary>
    (bool Ok, Dictionary<string, string> Resp, byte[] Raw) XmlSend(string command, bool skipResponse = false)
    {
        var bytes = Encoding.UTF8.GetBytes(command);
        Write(bytes.AsSpan(0, Math.Min(bytes.Length, maxXml)));
        if (skipResponse)
            return (true, new() { ["value"] = "ACK" }, []);
        var data = new MemoryStream();
        var counter = 0;
        while (data.ToArray().AsSpan().IndexOf("<response"u8) < 0)
        {
            var tmp = RawRead();
            if (tmp.Length == 0)
            {
                counter++;
                Thread.Sleep(50);
                if (counter > 30)
                    break;
            }
            data.Write(tmp);
        }
        var raw = data.ToArray();
        try
        {
            var resp = GetResponse(raw);
            var ok = !resp.TryGetValue("value", out var value) || value == "ACK";
            return (ok, resp, raw);
        }
        catch (System.Xml.XmlException)
        {
            return (true, new() { ["value"] = "NAK" }, raw);
        }
    }

    byte[] WaitForData()
    {
        var data = new MemoryStream();
        var timeouts = 0;
        while (data.ToArray().AsSpan().IndexOf("response value"u8) < 0)
        {
            var res = RawRead();
            if (res.Length == 0)
            {
                timeouts++;
                if (timeouts == 4)
                    break;
                Thread.Sleep(100);
            }
            data.Write(res);
        }
        return data.ToArray();
    }

    /// <summary>edl firehose.connect(--memory 지정): 기기가 먼저 보내는 로그를 비우고, 없으면 nop 을 보낸다.</summary>
    void FirehoseConnect()
    {
        timeoutMs = 10;
        var info = new List<string>();
        while (true)
        {
            var v = RawRead();
            if (v.Length == 0)
                break;
            try
            {
                var log = GetLog(v);
                if (log.Count > 0)
                    info.Add(log[0]);
            }
            catch (System.Xml.XmlException)
            {
                continue;
            }
            if (info.Count == 0)
                break;
        }
        if (info.Count == 0 || info[0].Contains("ERROR"))
        {
            XmlSend("<?xml version=\"1.0\" ?><data><nop /></data>", skipResponse: true);
            while (RawRead().Length > 0)
            {
            }
        }
        RawRead();                                       // logbuf
    }

    bool Configure(int level)
    {
        var command = "<?xml version =\"1.0\" ?><data>" +
                      $"<configure MemoryName=\"{memoryName}\" ZLPAwareHost=\"1\" SkipStorageInit=\"0\" SkipWrite=\"0\" " +
                      $"MaxPayloadSizeToTargetInBytes=\"{MaxPayloadToTarget}\"/></data>";
        var (ok, resp, raw) = XmlSend(command);
        if (ok && resp.Count > 0)
        {
            RawRead();
            memoryName = resp.GetValueOrDefault("MemoryName", "eMMC");
            MaxPayloadToTarget = int.Parse(resp.GetValueOrDefault("MaxPayloadSizeToTargetInBytes", "1038576"));
            maxXml = int.Parse(resp.GetValueOrDefault("MaxXMLSizeInBytes", "4096"));
        }
        else
        {
            if (raw.AsSpan().IndexOf("ERROR"u8) >= 0)
                throw new EdlException("Firehose 구성에 실패했습니다: " + Encoding.UTF8.GetString(raw).Trim());
            if (resp.ContainsKey("MaxPayloadSizeToTargetInBytes"))
            {
                memoryName = resp.GetValueOrDefault("MemoryName", memoryName);
                MaxPayloadToTarget = int.Parse(resp["MaxPayloadSizeToTargetInBytes"]);
                maxXml = int.Parse(resp.GetValueOrDefault("MaxXMLSizeInBytes", maxXml.ToString()));
                if (level == 0)
                    return Configure(1);
                throw new EdlException("Firehose 구성에 실패했습니다: " + string.Join(", ", resp.Select(p => $"{p.Key}={p.Value}")));
            }
        }
        // edl 과 같이 LUN0 섹터 1 을 한 번 읽어 저장장치가 열리는지 본다.
        var test = "<?xml version=\"1.0\" ?><data><read SECTOR_SIZE_IN_BYTES=\"4096\" num_partition_sectors=\"1\"" +
                   " physical_partition_number=\"0\" start_sector=\"1\"/>\n</data>";
        var r = XmlSend(test);
        if (r.Ok && r.Resp.GetValueOrDefault("value") != "NAK")
        {
            var left = Sector;
            while (left > 0)
                left -= RawRead().Length;
            WaitForData();
        }
        return true;
    }

    // ----------------------------------------------------------------------- 읽기·쓰기

    /// <summary>lun 의 sector 부터 count 섹터를 읽어 받은 조각마다 sink 에 넘긴다.</summary>
    public void Read(int lun, long sector, long count, Action<ReadOnlySpan<byte>> sink)
    {
        var cmd = $"<?xml version=\"1.0\"?><data><read SECTOR_SIZE_IN_BYTES=\"{Sector}\" " +
                  $"physical_partition_number=\"{lun}\" start_sector=\"{sector}\" " +
                  $"num_partition_sectors=\"{count}\"/></data>";
        var (ok, resp, _) = XmlSend(cmd);
        if (!ok || resp.GetValueOrDefault("value") != "ACK")
            throw new EdlException($"read 거부됨: {Show(resp)}");
        var left = count * Sector;
        var empty = 0;
        while (left > 0)
        {
            var n = pipe.Read(buffer.AsSpan(0, (int)Math.Min(buffer.Length, left)), 10000);
            if (n == 0)
            {
                if (++empty > 32)
                    throw new EdlException("USB 빈 패킷이 반복됩니다.");
                continue;
            }
            empty = 0;
            sink(buffer.AsSpan(0, n));
            left -= n;
        }
        var done = GetResponse(WaitForData());
        if (done.GetValueOrDefault("value") != "ACK")
            throw new EdlException($"read 완료 ACK 없음: {Show(done)}");
    }

    public byte[] ReadBytes(int lun, long sector, long count)
    {
        var m = new MemoryStream();
        Read(lun, sector, count, d => m.Write(d));
        return m.ToArray();
    }

    /// <summary>program 명령 하나로 data 를 쓴다. edl 의 파일용 cmd_program 과 같은 순서로 보낸다.
    /// (edl 01f84bf9 의 cmd_program_buffer 는 데이터 대신 명령 XML 문자열을 보내는 버그가 있어 따르지 않는다.)</summary>
    public void Program(int lun, long start, ReadOnlySpan<byte> data)
    {
        var n = data.Length / Sector;
        if (n * Sector != data.Length || n == 0)
            throw new EdlException("program 데이터 길이가 섹터 배수가 아닙니다.");
        var cmd = $"<?xml version=\"1.0\" ?><data>\n<program SECTOR_SIZE_IN_BYTES=\"{Sector}\" " +
                  $"num_partition_sectors=\"{n}\" physical_partition_number=\"{lun}\" start_sector=\"{start}\" />\n</data>";
        var (ok, resp, _) = XmlSend(cmd);
        if (!ok || resp.GetValueOrDefault("value") != "ACK")
            throw new EdlException($"program 거부됨 (LUN{lun} 섹터 {start}): {Show(resp)}");
        var step = MaxPayloadToTarget;
        if (step <= 0 || step % Sector != 0)
            throw new EdlException($"MaxPayloadSizeToTargetInBytes 가 이상합니다: {step}");
        for (var pos = 0; pos < data.Length; pos += step)
        {
            Write(data.Slice(pos, Math.Min(step, data.Length - pos)));
            Write(ReadOnlySpan<byte>.Empty);
        }
        var done = GetResponse(WaitForData());
        if (done.GetValueOrDefault("value") != "ACK")
            throw new EdlException($"program 완료 ACK 없음 (LUN{lun} 섹터 {start}): {Show(done)}");
    }

    /// <summary>getstorageinfo 의 로그 줄들. 기기가 거부하면 null.</summary>
    public List<string>? StorageInfo()
    {
        var (ok, _, raw) = XmlSend("<?xml version=\"1.0\" ?><data><getstorageinfo physical_partition_number=\"0\"/></data>");
        if (!ok)
            return null;
        try
        {
            return GetLog(raw);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }

    static string Show(Dictionary<string, string> resp) => "{" + string.Join(", ", resp.Select(p => $"'{p.Key}': '{p.Value}'")) + "}";
}
