// 1·1.5세대(PLF00WH·PLF02WH, RK3399) 순정 백업, LineageOS 18.1 이미지 만들기, 설치, 되돌리기.
// 기기는 MaskROM(또는 Loader 모드)으로 연결돼 있어야 한다. MaskROM 이면 로더를 기기 RAM 에 먼저 올린다.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SharpCompress.Compressors.Xz;

namespace Tf;

public static class Gen1
{
    const int Sector = Rk.Sector;
    public static readonly string[] Parts = ["uboot", "vbmeta", "boot", "super"];

    // 공개 799 빌더(kei9327/toss-front-lineageos-builder, 799 브랜치)가 실기에서 쓴 것과 같은 GSI.
    public const string Gsi = "lineage-18.1-20240121-UNOFFICIAL-arm64_bvS.img.xz";
    const string GsiUrl = $"https://sourceforge.net/projects/andyyan-gsi/files/lineage-18.x/{Gsi}/download";
    const string GsiSha = "ee126763ee3a03518d829c9ae08204a535342c062936b3124bd0e93e623ff941";
    // 공개 가이드(gist luftaquila/f15c2db7…, 4절)가 PLF00WH 빌드 673 순정 백업에서 꺼낸 원본 U-Boot.
    const string Uboot = "uboot-673-signed.img";
    const string UbootUrl = "https://gist.githubusercontent.com/luftaquila/f15c2db7a4a81bde3f6d7ba9b983d71c/raw/" +
                            $"2c108d5e389ac922c474a178f95e1f9ea367062e/{Uboot}";
    const string UbootSha = "73002a889406dcb9876d1b978dbd76fcb9fd7cdf32a3b6810a06f4b9b1280555";

    /// <summary>Windows 에서 기기의 드라이버 서비스와 연결 경로를 읽는다. 시험에서는 바꿔 둔다.</summary>
    public static Func<List<(string Service, string Path)>> WindowsConnections { get; set; } = ReadWindowsConnections;

    // ----------------------------------------------------------------------- 연결 진단

    static List<(string, string)> ReadWindowsConnections()
    {
        const string script = """
            $devices = Get-PnpDevice -PresentOnly -InstanceId 'USB\VID_2207&PID_330C\*' -ErrorAction Stop
            foreach ($device in $devices) {
                $properties = Get-PnpDeviceProperty -InstanceId $device.InstanceId `
                    -KeyName DEVPKEY_Device_Service, DEVPKEY_Device_LocationPaths -ErrorAction Stop
                $service = ($properties | Where-Object KeyName -eq 'DEVPKEY_Device_Service').Data
                $paths = ($properties | Where-Object KeyName -eq 'DEVPKEY_Device_LocationPaths').Data
                $path = $paths | Where-Object { $_ -like 'PCIROOT*' } | Select-Object -First 1
                Write-Output "$service`t$path"
            }
            """;
        var r = Common.Run("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script]);
        if (r.Code != 0)
            return [];
        return r.Out.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Split('\t', 2))
                .Select(p => (p[0], p.Length > 1 ? p[1] : ""))
                .ToList();
    }

    static List<(string Service, string Path)> TryWindowsConnections()
    {
        try
        {
            return WindowsConnections();
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or ToolExit)
        {
            return [];
        }
    }

    /// <summary>Windows 에서 MaskROM 에 libusb-win32(libusb0) 가 아닌 드라이버가 붙어 있으면 멈춘다.
    /// WinUSB 는 붙을 때 GET_STATUS 를 보내 MaskROM 을 굳혀서 로더 전송이 시간 초과된다(빌드 PC 의 USB 추적).</summary>
    static void RequireLibusb0(List<(string Service, string Path)> connections)
    {
        var other = connections.Select(c => c.Service)
                               .FirstOrDefault(s => s.Length > 0 && !s.Equals("libusb0", StringComparison.OrdinalIgnoreCase));
        if (other is not null)
            throw new ToolExit($"MaskROM 기기에 {other} 드라이버가 붙어 있어 로더를 올릴 수 없습니다. " +
                               $"{Common.Cli} setup gen1 으로 libusb-win32 드라이버로 바꾼 뒤 MaskROM 으로 다시 연결하세요.");
    }

    public static void Diagnose(bool probeLoader, bool yes)
    {
        Console.WriteLine($"{RuntimeInformation.OSDescription}, tf {Common.Version}, {Usb.Host.Describe()}");
        var found = Rk.Find();
        if (found.Count != 1)
        {
            found.ForEach(d => d.Dispose());
            throw new ToolExit($"현재 인식된 Rockchip 2207:330C 는 {found.Count}대입니다. 한 대만 연결하세요.");
        }
        var item = found[0];
        var dev = item.Dev;
        var port = dev.Port.Length > 0 ? dev.Port : "미확인";
        Console.WriteLine($"2207:330C {item.Describe()}, USB 버스 {dev.Bus}, 포트 {port}, " +
                          $"USB 0x{dev.BcdUsb:x4}, 기기 버전 0x{dev.BcdDevice:x4}");
        var connections = new List<(string Service, string Path)>();
        if (Common.Windows)
        {
            connections = TryWindowsConnections();
            if (connections.Count == 0)
                Console.WriteLine("Windows 드라이버 서비스 및 연결 경로: 미확인");
            foreach (var (service, path) in connections)
            {
                Console.WriteLine($"Windows 드라이버 서비스: {(service.Length > 0 ? service : "미확인")}");
                Console.WriteLine($"Windows USB 연결 경로: {(path.Length > 0 ? path : "미확인")}");
            }
        }

        // 로더와 무관한 표준 요청으로 USB 제어 전송 경로를 먼저 확인한다.
        // MaskROM 은 GET_CONFIGURATION·GET_STATUS 에 답하지 않고 굳어서 그 뒤 로더 전송이 실패한다(Mac 실기). 보내지 않는다.
        var controlOk = false;
        try
        {
            const int length = 18;
            try
            {
                var result = dev.ControlIn(0x80, 6, 0x0100, 0, length, 2000);
                var ok = result.Length == length;
                Console.WriteLine($"GET_DESCRIPTOR: {(ok ? "정상" : "응답 길이 오류")} ({result.Length}/{length} 바이트)");
                controlOk = ok;
            }
            catch (UsbException e)
            {
                Console.WriteLine($"GET_DESCRIPTOR: 실패 ({e.Message}, libusb {e.Code})");
            }
        }
        finally
        {
            item.Dispose();
        }

        List<(ushort Request, byte[] Data, int DelayMs)> payloads;
        try
        {
            payloads = Rk.LoaderPayloads(Paths.Rkbin);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ToolExit($"로더 파일이 없습니다. {Common.Cli} setup gen1 을 실행하세요.");
        }
        foreach (var (loader, payload) in Rk.Loader.Zip(payloads))
            Console.WriteLine($"{loader.Name}: {payload.Data.Length} 바이트, RAM 전송 데이터 SHA-256 {loader.PayloadSha}");

        RequireLibusb0(connections);
        if (probeLoader)
        {
            var (rk, info, _) = Connect(yes);
            using (rk)
                Console.WriteLine($"로더 연결 및 저장장치 정보 읽기 정상: {info.Sectors} 섹터");
        }
        else if (!controlOk)
            throw new ToolExit("USB 표준 제어 요청을 완료하지 못했습니다.");
    }

    // ----------------------------------------------------------------------- 기기 연결

    /// <summary>로더가 뜬 기기를 연다. MaskROM 이면 로더를 RAM 에 올린다(eMMC 에는 쓰지 않는다).</summary>
    public static (Rockusb Rk, FlashInfo Info, string Serial) Connect(bool yes)
    {
        var found = Rk.Find();
        if (found.Count == 0)
            throw new ToolExit("1·1.5세대 기기(Rockchip 2207:330c)가 없습니다. docs/install.md 의 \"MaskROM 으로 연결\" 을 보세요.");
        if (found.Count > 1)
        {
            found.ForEach(d => d.Dispose());
            throw new ToolExit("Rockchip 기기가 여러 대 연결돼 있습니다. 한 대만 연결하세요.");
        }
        var dev = found[0];
        if (!dev.Ready)
        {
            Console.WriteLine("== MaskROM 기기를 찾았습니다. 로더를 기기 RAM 에 올립니다 (eMMC 에는 쓰지 않습니다).");
            if (!yes)
            {
                Console.Write("쇼트를 뗐으면 Enter 를 누르세요. (쇼트가 걸린 채 올리면 저장장치 크기가 0 으로 읽힙니다) ");
                Console.ReadLine();
            }
            try
            {
                if (Common.Windows)
                    RequireLibusb0(TryWindowsConnections());
                Rk.DownloadBoot(dev.Dev, Rk.LoaderPayloads(Paths.Rkbin));
            }
            catch (RockusbException e)
            {
                var driverError = e.InnerException is UsbException { Code: -3 or -12 };
                var hint = Common.Windows && driverError ? "\n" + Common.DriverHint : "";
                throw new ToolExit($"로더를 올리지 못했습니다: {e.Message}\n" +
                                   $"전원선과 micro-USB 를 모두 뽑고 5초 뒤 MaskROM 으로 다시 연결하세요.{hint}");
            }
            finally
            {
                dev.Dispose();
            }
            // 로더가 뜨면서 USB 가 끊겼다가 이름(USB-MSC)이 바뀌어 다시 붙는다.
            RkFound? ready = null;
            for (var i = 0; i < 40 && ready is null; i++)
            {
                Thread.Sleep(500);
                var now = Rk.Find();
                ready = now.FirstOrDefault(d => d.Ready);
                foreach (var d in now.Where(d => d != ready))
                    d.Dispose();
            }
            dev = ready ?? throw new ToolExit("로더가 뜨지 않았습니다. 전원을 다시 넣고 MaskROM 부터 다시 하세요. " + Common.DriverHint);
            Console.WriteLine("  로더 올라감");
        }
        Rockusb rk;
        FlashInfo info;
        try
        {
            rk = new Rockusb(dev.Dev);
            info = rk.FlashInfo();
        }
        catch (UsbException e)
        {
            dev.Dispose();
            throw new ToolExit($"기기를 열지 못했습니다: {e.Message}\n{Common.DriverHint}");
        }
        if (info.Sectors == 0)
        {
            rk.Dispose();
            throw new ToolExit("저장장치 크기가 0 으로 읽힙니다. 쇼트를 뗀 뒤 전원을 다시 넣고 MaskROM 부터 다시 하세요.");
        }
        string serial;
        try
        {
            // 로더가 알려 주는 시리얼은 뒤에 NUL 이 붙어 있다(1.5세대 실기: 13자 + NUL 17개). 떼고 쓴다.
            serial = (dev.Dev.Serial ?? "").TrimEnd('\0');
        }
        catch (Exception)
        {
            serial = "";
        }
        return (rk, info, serial);
    }

    public static Dictionary<string, (long Start, long Count, string Sha)> ReadTable(string backup)
    {
        var rows = new Dictionary<string, (long, long, string)>();
        foreach (var line in File.ReadAllText(Path.Combine(backup, "table.txt")).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var c = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (c.Length != 4)
                throw new FormatException($"table.txt 줄 형식이 다릅니다: {line}");
            rows[c[0]] = (long.Parse(c[1]), long.Parse(c[2]), c[3]);
        }
        return rows;
    }

    public static bool IsCompleteBackup(string folder)
    {
        if (folder.EndsWith(".partial") || !File.Exists(Path.Combine(folder, "table.txt")))
            return false;
        var ppt = Path.Combine(folder, "ppt.txt");
        if (!File.Exists(ppt))
            return true;     // 예전 수동 백업에서 build 에 필요한 이미지만 가져온 형식도 있다.
        try
        {
            var parts = Rk.ParsePpt(File.ReadAllText(ppt));
            var rows = ReadTable(folder);
            if (parts.Count == 0 || parts[^1].Name != "userdata" || rows.Count != parts.Count)
                return false;
            var bounds = new List<(long Start, string Name)> { (0, "_head") };
            bounds.AddRange(parts.Select(p => (p.Start, p.Name)));
            for (var i = 0; i + 1 < bounds.Count; i++)
            {
                var (start, name) = bounds[i];
                var count = bounds[i + 1].Start - start;
                if (count <= 0 || !rows.TryGetValue(name, out var row) || (row.Start, row.Count) != (start, count))
                    return false;
                if (new FileInfo(Path.Combine(folder, name + ".img")).Length != count * Sector)
                    return false;
            }
        }
        catch (Exception e) when (e is IOException or FormatException or OverflowException)
        {
            return false;
        }
        return true;
    }

    static string ReadHash(Rockusb rk, long start, long count)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        rk.Read(start, count, d => h.AppendData(d));
        return Common.Hex(h.GetHashAndReset());
    }

    // ----------------------------------------------------------------------- backup

    /// <summary>순정 펌웨어를 영역별로 두 번 읽어 같을 때만 저장한다. 기기에는 아무것도 쓰지 않는다.
    /// _head 는 첫 파티션 앞(GPT + 부트로더 + 시리얼·MAC 저장 영역), userdata 는 건너뛴다.</summary>
    public static void Backup(bool yes)
    {
        var (rk, info, serial) = Connect(yes);
        var output = Path.Combine(Paths.Gen1Backups, Common.Timestamp());
        var pending = output + ".partial";
        using (rk)
        {
            if (Directory.Exists(output))
                throw new ToolExit($"이미 백업 폴더가 있습니다: {output}");
            Directory.CreateDirectory(pending);
            Console.WriteLine($"  저장 중: {pending}");
            SaveBackup(rk, info, serial, pending, Path.GetFileName(output));
        }
        Directory.Move(pending, output);
        Console.WriteLine($"{Common.Now()} 완료: {output}");
    }

    static void SaveBackup(Rockusb rk, FlashInfo info, string serial, string output, string backupName)
    {
        var cap = rk.Capability();
        Common.WriteText(Path.Combine(output, "rcb.txt"), Rk.CapabilityText(cap));
        // Read LBA 가 꺼진 로더는 32 MiB 이후를 0xCC 로 채워서 "성공"으로 돌려준다.
        if ((cap[0] & 8) == 0)
            throw new ToolExit($"이 로더는 Read LBA 가 꺼져 있어 백업할 수 없습니다. {Path.Combine(output, "rcb.txt")} 를 확인하세요.");
        var chip = string.Join(' ', rk.ChipInfo().Select(b => $"{b:X}"));
        var shownSerial = serial.Length > 0 ? serial : "읽지 못함";
        Common.WriteText(Path.Combine(output, "device.txt"), $"serial: {shownSerial}\nChip Info: {chip}\n" + Rk.FlashText(info));

        var parts = Rk.ReadGpt(rk);
        Common.WriteText(Path.Combine(output, "ppt.txt"), Rk.PptText(parts));
        var names = new List<string> { "_head" };
        names.AddRange(parts.Select(p => p.Name));
        var starts = new List<long> { 0 };
        starts.AddRange(parts.Select(p => p.Start));
        if (names.Count < 2 || names[^1] != "userdata")
            throw new ToolExit($"파티션 표가 예상과 다릅니다 (마지막이 userdata 가 아님). {Path.Combine(output, "ppt.txt")} 를 확인하세요.");

        for (var i = 0; i < names.Count - 1; i++)
        {
            var (name, start, count) = (names[i], starts[i], starts[i + 1] - starts[i]);
            Console.WriteLine($"{Common.Now()} {name}: LBA {start}, {count} 섹터 ({count / 2048} MiB)");
            var image = Path.Combine(output, name + ".img");
            string digest;
            using (var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            using (var f = File.Create(image))
            {
                rk.Read(start, count, data =>
                {
                    f.Write(data);
                    h.AppendData(data);
                });
                digest = Common.Hex(h.GetHashAndReset());
            }
            if (ReadHash(rk, start, count) != digest)
                throw new ToolExit("  두 번 읽은 내용이 다릅니다. 케이블·포트를 바꿔 다시 실행하세요.");
            if (new FileInfo(image).Length != count * Sector || Common.Sha256File(image) != digest)
                throw new ToolExit($"저장한 {Path.GetFileName(image)} 의 크기 또는 SHA-256 이 읽은 내용과 다릅니다: {output}");
            using (var f = File.OpenRead(image))
            {
                var tail = new byte[4096];
                f.Seek(-4096, SeekOrigin.End);
                f.ReadExactly(tail);
                if (!tail.AsSpan().ContainsAnyExcept((byte)0xCC))
                    throw new ToolExit("  끝부분이 전부 0xCC 입니다. 로더가 읽기를 막은 것으로 보여 멈춥니다.");
            }
            Common.AppendText(Path.Combine(output, "table.txt"), $"{name} {start} {count} {digest}\n");
        }

        var cli = Common.Cli;
        Common.WriteText(Path.Combine(output, "README.md"), $"""
            # 토스 프론트 순정 펌웨어 백업

            - 기기 시리얼: {shownSerial}
            - 백업 시각: {backupName}
            - 칩·저장장치 정보: device.txt

            이 백업은 위 시리얼의 기기 한 대에만 쓴다. 파티션 배치가 같은 다른 토스 프론트(1세대·1.5세대)에도 쓰지 않는다.
            시리얼, MAC 주소 같은 기기 고유 데이터가 들어 있기 때문이다. 같은 이유로 공유하지 않는다.

            ## 들어 있는 것

            - table.txt: 영역마다 한 줄씩 "이름 시작섹터 섹터수 SHA-256". 숫자는 10진수, 1섹터는 512바이트.
            - <이름>.img: 그 영역을 그대로 읽은 것. _head 는 첫 파티션 앞부분으로
              파티션 표(GPT), 부트로더, 시리얼·MAC 저장 영역이 들어 있다.
            - ppt.txt, rcb.txt, device.txt: 백업할 때 기기에서 읽은 파티션 표, 로더 기능, 기기 정보.
            - userdata(마지막 파티션)는 없다.

            ## 되돌리는 방법

            설치 때 바꾼 uboot·vbmeta·boot·super 네 영역을 이 백업으로 다시 쓴다. 기기 시리얼과 파티션 표가
            이 백업과 같을 때만 쓰고, 영역마다 쓴 뒤 다시 읽어 SHA-256 을 비교한다. 실제로 되돌려 본 적은 아직 없다.

                {cli} gen1 restore backups/{backupName}                    userdata 는 그대로
                {cli} gen1 restore backups/{backupName} --erase-userdata   userdata 도 초기화

            userdata 는 백업에 없다. 다른 OS 를 쓰던 기기를 순정으로 되돌리면 공장 초기화가 필요할 수 있다.

            """.Replace("\r", ""));
    }

    // ----------------------------------------------------------------------- build

    const string Group = "rockchip_dynamic_partitions";
    const long SuperSize = 2L << 30, GroupMax = 2143289344;                  // 순정 super 와 같은 크기·그룹 한도
    // GSI 를 풀어 ext4 크기에 맞춘 system 이미지. 예전 xz -dc | simg2img | truncate 결과(실기에서 부팅 확인)와 같다.
    const string SystemSha = "74cd884417b587afb7f08ceb4ecb4a6a5bc3b7cc86ed304a81439ea7309392f3";
    const string FstabPath = "etc/fstab.rk30board", FstabLabel = "u:object_r:vendor_configs_file:s0";

    /// <summary>out/ 에 super·boot·vbmeta·manifest.txt 를 만든다. work 는 비어 있는 작업 폴더.</summary>
    static void Assemble(string backup, string gsi, string work, string output)
    {
        var fstab = Common.Resource("fstab.rk30board");
        Console.WriteLine("== 순정 super 풀기");
        var vendor = Path.Combine(work, "vendor.img");
        var odm = Path.Combine(work, "odm.img");
        using (var f = File.OpenRead(Path.Combine(backup, "super.img")))
        {
            var lp = Lp.Read(f, 0, 0);
            foreach (var (name, dest) in new[] { ("vendor", vendor), ("odm", odm) })
            {
                if (!lp.Parts.ContainsKey(name))
                    throw new ToolExit($"순정 super 에 {name} 이 없습니다.");
                Lp.Extract(f, 0, lp, name, dest);
            }
        }
        var stockVendor = Common.Sha256File(vendor);
        string[] prop;
        using (var fs = new Ext4(vendor))
            prop = Encoding.UTF8.GetString(fs.ReadFile("build.prop")).Replace("\r", "").Split('\n');
        if (!prop.Contains("ro.product.vendor.device=TOSS_Front") ||
            !prop.Any(l => l.StartsWith("ro.vendor.build.fingerprint=SUNMI/p681x/p681x:11/", StringComparison.Ordinal)))
            throw new ToolExit("순정 vendor 가 예상한 기기(SUNMI p681x, Android 11)가 아닙니다.");
        Console.WriteLine(prop.First(l => l.StartsWith("ro.vendor.build.fingerprint=", StringComparison.Ordinal)));

        Console.WriteLine("== system: LineageOS GSI (압축 풀기, 1분쯤 걸립니다)");
        var system = Path.Combine(work, "system.img");
        using (var file = File.OpenRead(gsi))
        using (var xz = new XZStream(file))
            Sparse.Unsparse(xz, system);
        long fsSize;
        using (var fs = new Ext4(system))
            fsSize = fs.BlocksCount * fs.BlockSize;
        using (var o = new FileStream(system, FileMode.Open, FileAccess.Write))
            o.SetLength(fsSize);
        if (Common.Sha256File(system) != SystemSha)
            throw new ToolExit("풀어낸 system 이미지 해시가 고정한 값과 다릅니다.");

        Console.WriteLine("== vendor: fstab 교체");
        ReplaceFstab(vendor, fstab);

        Console.WriteLine("== super 조립");
        var images = new List<(string Name, string Path)> { ("system", system), ("vendor", vendor), ("odm", odm) };
        var super = Path.Combine(output, "super.img");
        var layout = Lp.Write(super, SuperSize, 1 << 20, 2, Group, GroupMax, virtualAb: false, images);

        Console.WriteLine("== boot: ramdisk fstab 교체");
        var boot = BootImage.PatchFstab(File.ReadAllBytes(Path.Combine(backup, "boot.img")), fstab);
        File.WriteAllBytes(Path.Combine(output, "boot.img"), boot);
        Console.WriteLine($"boot: fstab 만 교체 ({fstab.Length} B), 나머지 동일. sha256 {Common.Sha256(boot)}");

        Console.WriteLine("== vbmeta: 검증 끔 (flags=2)");
        var (vbmeta, pem) = Avb.MakeDisabled(2, 1 << 20, $"tf {Common.Version}");
        Avb.Check(vbmeta, pem, 2, 1 << 20);
        File.WriteAllBytes(Path.Combine(output, "vbmeta.img"), vbmeta);
        Common.WriteText(Path.Combine(output, "vbmeta-public.pem"), pem);

        Console.WriteLine("== 결과를 다시 풀어 입력과 비교");
        Lp.Check(super, layout, images);
        var manifest = new StringBuilder($"super.img {SuperSize} {Common.Sha256File(super)}\n");
        foreach (var (name, path) in images)
            manifest.Append($"  {name} {new FileInfo(path).Length} {Common.Sha256File(path)}\n");
        manifest.Append($"stock_vendor {stockVendor}\nstock_odm {Common.Sha256File(odm)}\nfstab {Common.Sha256(fstab)}\n" +
                        $"gsi {Gsi}\ntool tf {Common.Version}\n");
        Common.WriteText(Path.Combine(output, "manifest.txt"), manifest.ToString());
    }

    /// <summary>vendor 의 /etc/fstab.rk30board 를 같은 inode·같은 블록 자리에서 fstab 으로 바꾼다. 바꾸는 것은
    /// 파일 내용과 inode 의 크기 칸뿐이다. 블록 수가 같을 때만 고치고, 고친 뒤 순정과 비교해 그 밖의 바이트가
    /// 바뀌지 않았는지 확인한다. (예전 도구는 debugfs 로 지우고 새로 쓴 뒤 e2fsck 로 정리했다.)</summary>
    internal static void ReplaceFstab(string vendor, byte[] fstab)
    {
        Ext4.Inode inode;
        List<long> blocks;
        int bs;
        using (var fs = new Ext4(vendor))
        {
            if (fs.MetadataCsum)
                throw new ToolExit("vendor 에 metadata_csum 이 켜져 있어 그 자리에서 고칠 수 없습니다.");
            inode = fs.Find(FstabPath);
            CheckFstabInode(fs, inode);
            blocks = fs.Blocks(inode);
            bs = fs.BlockSize;
        }
        if ((fstab.Length + bs - 1) / bs != blocks.Count)
            throw new ToolExit($"{FstabPath} 의 블록 수가 바꿀 파일과 달라 그 자리에서 고칠 수 없습니다.");
        var stock = vendor + ".stock";
        File.Copy(vendor, stock);
        using (var w = new FileStream(vendor, FileMode.Open, FileAccess.ReadWrite))
        {
            var data = new byte[blocks.Count * bs];
            fstab.CopyTo(data, 0);
            for (var i = 0; i < blocks.Count; i++)
            {
                w.Seek(blocks[i] * bs, SeekOrigin.Begin);
                w.Write(data, i * bs, bs);
            }
            var size = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(size, (ulong)fstab.Length);
            w.Seek(inode.Offset + 4, SeekOrigin.Begin);                       // i_size_lo
            w.Write(size, 0, 4);
            w.Seek(inode.Offset + 108, SeekOrigin.Begin);                     // i_size_high
            w.Write(size, 4, 4);
        }
        using (var fs = new Ext4(vendor))
        {
            var again = fs.Find(FstabPath);
            if (again.Number != inode.Number || !fs.Read(again).AsSpan().SequenceEqual(fstab))
                throw new ToolExit("고친 fstab 이 파일시스템에서 보이지 않습니다.");
            CheckFstabInode(fs, again);
        }
        var allowed = blocks.Select(b => (b * bs, (long)bs)).Append((inode.Offset + 4, 4L)).Append((inode.Offset + 108, 4L)).ToList();
        OnlyChanged(stock, vendor, allowed);
        File.Delete(stock);
        Console.WriteLine($"  {FstabPath}: inode {inode.Number}, {blocks.Count} 블록, {fstab.Length} B");
    }

    static void CheckFstabInode(Ext4 fs, Ext4.Inode inode)
    {
        if (!inode.IsFile || (inode.Mode & 0xFFF) != 0x1A4 || inode.Uid != 0 || inode.Gid != 0 || fs.SelinuxLabel(inode) != FstabLabel)
            throw new ToolExit("vendor 의 fstab.rk30board 권한·소유자·SELinux 표시가 예상(0644, root, vendor_configs_file)과 다릅니다.");
    }

    /// <summary>두 파일이 allowed 범위 밖에서는 바이트까지 같은지 본다.</summary>
    internal static void OnlyChanged(string before, string after, List<(long Start, long Length)> allowed)
    {
        using var a = File.OpenRead(before);
        using var b = File.OpenRead(after);
        if (a.Length != b.Length)
            throw new ToolExit($"{Path.GetFileName(after)} 크기가 바뀌었습니다.");
        var x = new byte[1 << 20];
        var y = new byte[1 << 20];
        for (long pos = 0; pos < a.Length; pos += x.Length)
        {
            var n = a.ReadAtLeast(x, x.Length, throwOnEndOfStream: false);
            b.ReadExactly(y, 0, n);
            if (x.AsSpan(0, n).SequenceEqual(y.AsSpan(0, n)))
                continue;
            for (var i = 0; i < n; i++)
                if (x[i] != y[i] && !allowed.Any(r => pos + i >= r.Start && pos + i < r.Start + r.Length))
                    throw new ToolExit($"{Path.GetFileName(after)} 의 {pos + i} 바이트가 예상하지 않게 바뀌었습니다.");
        }
    }

    /// <summary>순정 백업으로 LineageOS 18.1 을 올릴 이미지 네 개를 out/ 에 만든다. 기기에는 연결하지 않는다.
    ///
    /// 순정 빌드 799 기준이다. 799 U-Boot 는 고친 boot 를 거부하고 토스 화면으로 돌아가서(공개 가이드 기록),
    /// 공개된 799 빌더와 같은 조합을 쓴다. Google 앱은 넣지 않는다.
    ///   super:  system 은 LineageOS 18.1 GSI, vendor 는 /etc/fstab.rk30board 한 파일만 교체, odm 은 순정
    ///   boot:   순정에서 ramdisk 의 fstab.rk30board 한 파일만 교체
    ///   vbmeta: 검증을 끈(flags=2) 빈 vbmeta. 빌드마다 새 키로 서명하고 개인키는 버린다
    ///   uboot:  제조사 서명이 그대로인 빌드 673 U-Boot. 이 기기의 초기 로더 키로 서명을 확인한 뒤 쓴다
    /// 다른 영역(초기 로더, trust, security, GPT 등)은 그대로 둔다.</summary>
    public static void Build(string backup)
    {
        var rows = ReadTable(backup);
        Console.WriteLine("== 입력 확인");
        foreach (var name in Parts)
            if (!rows.TryGetValue(name, out var row) || Common.Sha256File(Path.Combine(backup, name + ".img")) != row.Sha)
                throw new ToolExit($"백업의 {name}.img 가 table.txt 의 해시와 다릅니다: {backup}");
        var cache = Paths.Gen1Cache;
        Common.Download(GsiUrl, Path.Combine(cache, Gsi), GsiSha);
        Common.Download(UbootUrl, Path.Combine(cache, Uboot), UbootSha);
        VerifyUboot.Run(backup, Path.Combine(cache, Uboot));

        var work = Paths.Gen1Work;
        var output = Paths.Gen1Out;
        if (Directory.Exists(work))
            Directory.Delete(work, true);
        if (Directory.Exists(output))
            Directory.Delete(output, true);
        Directory.CreateDirectory(work);
        Directory.CreateDirectory(output);
        Assemble(backup, Path.Combine(cache, Gsi), work, output);
        Directory.Delete(work, true);
        File.Copy(Path.Combine(cache, Uboot), Path.Combine(output, "uboot.img"));

        // 쓰기 계획: 파티션, 시작 섹터, 섹터 수, 파일 SHA-256. 파일은 파티션 크기와 정확히 같아야 한다.
        var plan = new List<string>();
        foreach (var name in Parts)
        {
            var (start, count, _) = rows[name];
            var image = Path.Combine(output, name + ".img");
            if (new FileInfo(image).Length != count * Sector)
                throw new ToolExit($"{name}.img 크기가 파티션({count} 섹터)과 다릅니다");
            plan.Add($"{name} {start} {count} {Common.Sha256File(image)}\n");
        }
        Common.WriteText(Path.Combine(output, "plan.txt"), string.Concat(plan));
        Common.AppendText(Path.Combine(output, "manifest.txt"),
                          $"stock_super {rows["super"].Sha}\nuboot {Uboot} {UbootSha}\nbackup {Path.GetFileName(backup)}\n");
        Console.WriteLine();
        Console.Write(File.ReadAllText(Path.Combine(output, "manifest.txt")));
        Console.WriteLine("== 쓰기 계획 (파티션 시작섹터 섹터수 SHA-256)");
        Console.Write(string.Concat(plan));
        Console.WriteLine($"\n완료: {output}");
    }

    // ----------------------------------------------------------------------- install / restore

    /// <summary>chunks 를 start 부터 쓰고, 같은 영역을 다시 읽어 SHA-256 이 want 와 같은지 본다.</summary>
    static void WriteChecked(Rockusb rk, string name, long start, long count, IEnumerable<byte[]> chunks, string want)
    {
        Console.WriteLine($"{Common.Now()} {name}: LBA {start} 부터 {count} 섹터 ({count / 2048} MiB) 쓰는 중");
        long pos = 0;
        foreach (var data in chunks)
        {
            rk.Write(start + pos / Sector, data);
            pos += data.Length;
            if (pos % (256 << 20) == 0 && pos < count * Sector)
                Console.WriteLine($"  {pos >> 20}/{(count * Sector) >> 20} MiB");
        }
        if (pos != count * Sector)
            throw new ToolExit($"  {name}: 쓴 크기가 계획과 다릅니다. 여기서 멈춥니다.");
        if (ReadHash(rk, start, count) != want)
            throw new ToolExit($"  {name}: 다시 읽은 내용이 다릅니다. 여기서 멈춥니다.");
        Console.WriteLine($"  {name}: 다시 읽어 일치");
    }

    static IEnumerable<byte[]> FileChunks(string path, int size = 4 << 20)
    {
        using var f = File.OpenRead(path);
        while (true)
        {
            var buf = new byte[size];
            var n = f.ReadAtLeast(buf, size, throwOnEndOfStream: false);
            if (n == 0)
                yield break;
            yield return n == size ? buf : buf[..n];
        }
    }

    /// <summary>out/manifest.txt 가 가리키는 백업 이름. 없으면 null.</summary>
    public static string? OutBackupName()
    {
        var manifest = Path.Combine(Paths.Gen1Out, "manifest.txt");
        if (!File.Exists(manifest))
            return null;
        return File.ReadAllText(manifest).Replace("\r", "").Split('\n')
                   .FirstOrDefault(l => l.StartsWith("backup "))?.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1];
    }

    /// <summary>install: out/ 의 uboot·vbmeta·boot·super 를 쓰고 userdata 를 초기화한다.
    /// restore: 백업의 순정 uboot·vbmeta·boot·super 로 되돌린다(erase 면 userdata 도 초기화).
    /// 연결된 기기의 시리얼과 파티션 표가 백업과 같을 때만 쓴다. 초기 로더(_head), security, trust,
    /// misc, GPT 는 쓰지 않는다.</summary>
    public static void Flash(string mode, string backup, bool erase, bool yes)
    {
        var rows = ReadTable(backup);
        var backupName = Path.GetFileName(backup);
        // 중간에 끊기면 새것과 순정이 섞인 상태가 남는다. 799 U-Boot 는 고친 boot 를 거부하므로,
        // 섞인 상태에서는 부트로더가 673 쪽이 되도록 install 은 uboot 를 먼저, restore 는 마지막에 쓴다.
        Dictionary<string, (long Start, long Count, string Sha)> plan;
        string images;
        string[] order;
        if (mode == "install")
        {
            if (OutBackupName() != backupName)
                throw new ToolExit($"out/ 이 이 백업으로 만든 것이 아닙니다. 먼저 {Common.Cli} gen1 build backups/{backupName} 를 실행하세요.");
            plan = [];
            foreach (var line in File.ReadAllText(Path.Combine(Paths.Gen1Out, "plan.txt")).Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var c = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                plan[c[0]] = (long.Parse(c[1]), long.Parse(c[2]), c[3]);
            }
            (images, order, erase) = (Paths.Gen1Out, Parts, true);
        }
        else
        {
            plan = Parts.Where(rows.ContainsKey).ToDictionary(n => n, n => rows[n]);
            (images, order) = (backup, Parts.Reverse().ToArray());
        }

        // 기기에 붙기 전에 파일부터 확인한다: 네 영역이 모두 있고, 위치·크기가 백업과 같고, 해시가 계획과 같아야 한다.
        if (!plan.Keys.Order().SequenceEqual(Parts.Order()))
            throw new ToolExit("계획에 uboot·vbmeta·boot·super 외의 항목이 있거나 빠진 것이 있습니다.");
        Console.WriteLine("== 파일 확인");
        foreach (var (name, (start, count, want)) in plan)
        {
            if ((rows[name].Start, rows[name].Count) != (start, count))
                throw new ToolExit($"{name} 의 위치가 백업과 다릅니다.");
            var path = Path.Combine(images, name + ".img");
            if (new FileInfo(path).Length != count * Sector || Common.Sha256File(path) != want)
                throw new ToolExit($"{name}.img 의 크기나 해시가 계획과 다릅니다.");
        }

        var (rk, _, serial) = Connect(yes);
        using var _rk = rk;
        var expected = "";
        foreach (var line in File.ReadAllText(Path.Combine(backup, "device.txt")).Replace("\r", "").Split('\n'))
            if (line.StartsWith("serial: "))
                expected = line["serial: ".Length..].TrimEnd('\0');   // 예전 Python 백업은 NUL 까지 적었다
        if (serial.Length == 0 || serial != expected)
            throw new ToolExit("연결된 기기가 이 백업의 기기가 아닙니다. 아무것도 쓰지 않았습니다.");
        var gpt = Rk.ReadGpt(rk);
        if (!gpt.SequenceEqual(Rk.ParsePpt(File.ReadAllText(Path.Combine(backup, "ppt.txt")))))
            throw new ToolExit("기기의 파티션 표가 백업과 다릅니다. 아무것도 쓰지 않았습니다.");
        Console.WriteLine("  기기 시리얼·파티션 표가 백업과 같습니다.");

        var lines = new List<string> { $"{(mode == "install" ? "설치" : "되돌리기")}: 아래 영역을 기기에 씁니다." };
        lines.AddRange(order.Select(n => $"  {n,-7} {(plan[n].Count * Sector) >> 20,5} MiB  ({Path.GetFileName(images)}/{n}.img)"));
        if (erase)
            lines.Add("  userdata 앞 129 MiB 를 0 으로 지웁니다 (기기의 앱·설정이 모두 지워집니다).");
        Common.Confirm(lines, yes);

        foreach (var name in order)
        {
            var (start, count, want) = plan[name];
            WriteChecked(rk, name, start, count, FileChunks(Path.Combine(images, name + ".img")), want);
        }

        // Android 11 은 /data 의 첫 슈퍼블록이 깨지면 백업 슈퍼블록(블록 크기 1K/2K/4K 별로 8 MiB, 32 MiB,
        // 128 MiB 위치)을 찾아 fsck 로 옛 파일시스템을 되살린다(fs_mgr.cpp read_ext4_superblock). 그래서 앞 129 MiB 를
        // 0 으로 쓴다. 그러면 마운트가 실패하고, 앞 4 KiB 가 0 이므로 fstab 의 formattable 에 따라 새로 포맷한다.
        if (erase)
        {
            var start = gpt.First(p => p.Name == "userdata").Start;
            var zero = new byte[1 << 20];
            using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (var i = 0; i < 129; i++)
                h.AppendData(zero);
            WriteChecked(rk, "userdata", start, 129 * 2048, Enumerable.Repeat(zero, 129), Common.Hex(h.GetHashAndReset()));
        }

        Console.WriteLine($"{Common.Now()} 완료. 기기를 다시 시작합니다.");
        rk.Reset();
    }
}
