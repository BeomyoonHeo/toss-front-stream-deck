// Windows 에서 1·1.5세대 MaskROM(2207:330C)에는 libusb-win32(libusb0.sys), 2세대 EDL(05C6:9008)에는 WinUSB 드라이버를 붙인다.
// MaskROM 에 WinUSB 를 쓰지 않는 까닭: WinUSB 는 장치를 시작할 때 GET_STATUS 를 보내는데 MaskROM 이 답하지 않아 굳고,
// 그 뒤 로더 전송이 시간 초과된다. libusb-win32 는 시작할 때 아무 요청도 보내지 않는다(빌드 PC 의 USB 추적·실기 백업).
// Zadig(libwdi)와 같은 방식이다: INF 를 만들고, 이 PC 에서 새로 만든 인증서로 카탈로그(.cat)에 서명한 뒤,
// 인증서를 이 PC 의 신뢰 목록(루트, 신뢰할 수 있는 게시자)에 넣고 드라이버 저장소에 넣는다.
// 개인 키는 서명 뒤 버려서 이 인증서로 다른 것에 서명할 수 없다.
// 기기를 꽂기 전에 넣어 두면 꽂자마자 드라이버가 붙는다. 꽂혀 있는 기기에는 바로 붙인다.
using System.ComponentModel;
using System.Diagnostics;
using System.Formats.Asn1;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using SharpCompress.Archives.SevenZip;

namespace Tf;

public static class WinUsbDriver
{
    /// <summary>Driver 는 안내에 쓰는 이름, Service 는 기기에 붙었을 때 Windows 가 보여 주는 서비스 이름.</summary>
    public sealed record Target(string Key, ushort Vid, ushort Pid, string Name, string InterfaceGuid, string Driver, string Service)
    {
        public string HardwareId => $@"USB\VID_{Vid:X4}&PID_{Pid:X4}";
        // 드라이버 저장소(C:\Windows\INF\oem*.inf)에 이 줄이 있으면 이미 넣은 것으로 본다. INF 를 바꾸면 Revision 을 올린다.
        public string Marker => $"; tf-winusb: {Key} {Revision}";
    }

    const int Revision = 2;

    public static readonly Target Rockchip = new("rockchip-maskrom", 0x2207, 0x330C, "1·1.5세대 MaskROM",
                                                 "{0B407E1E-5961-4238-84E8-1D458188614E}", "libusb-win32", "libusb0");
    public static readonly Target Qualcomm = new("qualcomm-edl", 0x05C6, 0x9008, "2세대 EDL",
                                                 "{DBA48C61-2051-4A2C-B665-7978629505DB}", "WinUSB", "WinUSB");
    static readonly Target[] All = [Rockchip, Qualcomm];

    // libusb-win32 1.4.0.0(Zadig 2.9 가 넣는 판과 같은 파일, 드라이버 GPL-3)의 libusb0.sys 와 libusbK 3.1.0.0(BSD)의 libusbK.dll.
    // libusb-1.0 은 libusb0 기기를 libusbK.dll 로 연다. Zadig 처럼 INF 가 libusbK.dll 을 system32 에 복사한다.
    // setup 이 GitHub 공식 배포본을 받아 tools/libusb-win32 에 풀어 둔다. 실행 파일에는 넣지 않는다.
    static readonly (string Name, string Url, string ArchiveSha, string Entry, string Sha)[] DriverFiles =
    [
        ("libusb0.sys", "https://github.com/mcuee/libusb-win32/releases/download/release_1.4.0.0/libusb-win32-bin-1.4.0.0.zip",
         "9950b7a226e3ea387365c046d13b68bd0b0b18c015c034363601ff601c5b5585", "libusb-win32-bin-1.4.0.0/bin/amd64/libusb0.sys",
         "2e73f53ac43a337a122f3d055a7bcda1fee58ba75a7b0f168a66a3ee2e71a8b1"),
        ("libusbk.dll", "https://github.com/mcuee/libusbk/releases/download/V3.1.0.0/libusbK-3.1.0.0-bin.7z",
         "38605d8d5a86f408a4b7bec60f6d4a096050eee72f89a63a8d5be125252d3fe7", "libusbK-3.1.0.0-bin/bin/dll/amd64/libusbK.dll",
         "0690cd87d0069edac3a867e0b51f379afa77159eda3b45cd02740fc6afb546d8"),
    ];

    static string DriverDir => Path.Combine(Paths.Tools, "libusb-win32");

    internal static string Inf(Target t) => t == Rockchip ? Libusb0Inf(t) : WinUsbInf(t);

    /// <summary>libusb-win32 INF. Zadig(libwdi)의 libusb0 틀에서 x64 만 남기고 libusb0.dll 은 뺐다(libusb-1.0 은 쓰지 않는다).</summary>
    static string Libusb0Inf(Target t) => $$"""
        ; libusb-win32 driver made by the TF installer tool (libusb-win32 1.4.0.0, libusbK 3.1.0.0).
        {{t.Marker}}

        [Version]
        Signature   = "$Windows NT$"
        Class       = "libusb-win32 devices"
        ClassGuid   = {EB781AAF-9C70-4523-A5DF-642A87ECA567}
        Provider    = %Provider%
        CatalogFile = tf-{{t.Key}}.cat
        DriverVer   = 12/10/2026,1.0.0.{{Revision}}

        [ClassInstall32]
        AddReg = Class_AddReg

        [Class_AddReg]
        HKR,,,0,"libusb-win32 devices"
        HKR,,Icon,,-20

        [Manufacturer]
        %Provider% = Devices,NTamd64

        [Devices.NTamd64]
        %DeviceName% = USB_Install, {{t.HardwareId}}

        [SourceDisksNames]
        1 = "TF Deck"

        [SourceDisksFiles]
        libusb0.sys = 1
        libusbk.dll = 1

        [DestinationDirs]
        Sys_Files = 10,system32\drivers
        Dll_Files = 10,system32

        [Sys_Files]
        libusb0.sys

        [Dll_Files]
        libusbk.dll

        [USB_Install]
        CopyFiles = Sys_Files, Dll_Files

        [USB_Install.HW]
        AddReg = Dev_AddReg

        [USB_Install.Services]
        AddService = libusb0, 0x00000002, Service_Install

        [Dev_AddReg]
        HKR,,SurpriseRemovalOK,0x00010001,1
        HKR,,DeviceInterfaceGUIDs,0x10000,"{{t.InterfaceGuid}}"

        [Service_Install]
        DisplayName   = "libusb-win32 - Kernel Driver 02/22/2024 1.4.0.0"
        ServiceType   = 1
        StartType     = 3
        ErrorControl  = 0
        ServiceBinary = %12%\libusb0.sys

        [Strings]
        Provider   = "TF Deck"
        DeviceName = "Rockchip MaskROM (TF Deck)"

        """.ReplaceLineEndings("\r\n");

    /// <summary>Windows 에 든 winusb.inf 의 WINUSB.NT 를 쓰는 INF (Windows 8 이후는 별도 파일이 필요 없다).</summary>
    static string WinUsbInf(Target t)
    {
        var devices = string.Concat(new[] { "NTamd64", "NTarm64", "NTx86" }.Select(a =>
            $"[Devices.{a}]\n%DeviceName% = USB_Install, {t.HardwareId}\n\n"));
        return $$"""
            ; WinUSB driver made by the TF installer tool. It uses the in-box winusb.inf.
            {{t.Marker}}

            [Version]
            Signature   = "$Windows NT$"
            Class       = USBDevice
            ClassGuid   = {88BAE032-5A81-49f0-BC3D-A4FF138216D6}
            Provider    = %Provider%
            CatalogFile = tf-{{t.Key}}.cat
            DriverVer   = 12/10/2026,1.0.0.{{Revision}}
            PnpLockdown = 1

            [Manufacturer]
            %Provider% = Devices,NTamd64,NTarm64,NTx86

            {{devices}}[USB_Install]
            Include = winusb.inf
            Needs   = WINUSB.NT

            [USB_Install.Services]
            Include = winusb.inf
            Needs   = WINUSB.NT.Services

            [USB_Install.HW]
            AddReg = Dev_AddReg

            [Dev_AddReg]
            HKR,,DeviceInterfaceGUIDs,0x10000,"{{t.InterfaceGuid}}"

            [Strings]
            Provider   = "TF Deck"
            DeviceName = "Qualcomm EDL 9008 (TF Deck)"

            """.ReplaceLineEndings("\r\n");
    }

    internal static bool Staged(Target t, string infDir)
    {
        if (!Directory.Exists(infDir))
            return false;
        foreach (var file in Directory.EnumerateFiles(infDir, "oem*.inf"))
        {
            try
            {
                if (File.ReadAllText(file).Contains(t.Marker))
                    return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return false;
    }

    /// <summary>지금 연결된 기기마다 붙은 드라이버 서비스 이름(없으면 빈 문자열).</summary>
    static List<string> PresentServices(Target t)
    {
        var script = $$"""
            foreach ($d in Get-PnpDevice -PresentOnly -InstanceId '{{t.HardwareId}}\*' -ErrorAction SilentlyContinue) {
                $s = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_Service -ErrorAction SilentlyContinue).Data
                Write-Output "service=$s"
            }
            """;
        var r = Common.Run("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script]);
        return r.Out.Replace("\r", "").Split('\n').Where(l => l.StartsWith("service=")).Select(l => l["service=".Length..]).ToList();
    }

    static bool Attached(Target t, List<string> services) =>
        services.Count > 0 && services.All(s => s.Equals(t.Service, StringComparison.OrdinalIgnoreCase));

    /// <summary>setup 에서 부른다. 연결된 기기에 맞는 드라이버가 이미 붙어 있거나(Zadig 로 붙인 것 포함),
    /// 기기가 없고 이 드라이버가 저장소에 있으면 아무것도 하지 않는다. 드라이버가 없는 기기에는 그대로 붙지만,
    /// 다른 드라이버(MaskROM 의 WinUSB 등)가 붙은 기기는 바꾸는 동안 다시 연결되어 MaskROM 이 풀린다(빌드 PC 에서 확인).</summary>
    [SupportedOSPlatform("windows")]
    public static void Setup(bool gen1Only)
    {
        Console.WriteLine("== USB 드라이버");
        var infDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF");
        var need = new List<Target>();
        var before = new Dictionary<Target, List<string>>();
        foreach (var t in gen1Only ? [Rockchip] : All)
        {
            var services = before[t] = PresentServices(t);
            if (Attached(t, services))
                Console.WriteLine($"  {t.Name} ({t.HardwareId}): 연결된 기기에 {t.Driver} 가 붙어 있음");
            else if (services.Count == 0 && Staged(t, infDir))
                Console.WriteLine($"  {t.Name} ({t.HardwareId}): 설치돼 있음");
            else
                need.Add(t);
        }
        if (need.Count == 0)
            return;
        if (need.Contains(Rockchip))
        {
            if (RuntimeInformation.OSArchitecture != Architecture.X64)
                throw new ToolExit("1·1.5세대 USB 드라이버(libusb-win32)는 x64 Windows 에만 설치할 수 있습니다.");
            FetchDriverFiles();
        }
        Console.WriteLine("  아래 기기에 USB 드라이버를 붙입니다 (Zadig 와 같은 방식).");
        foreach (var t in need)
            Console.WriteLine($"    {t.Name} ({t.HardwareId}): {t.Driver}");
        Console.WriteLine("  드라이버 서명용 인증서를 이 PC 에서 새로 만들어 신뢰 목록에 넣습니다. 개인 키는 서명 뒤 바로 버립니다.");
        foreach (var t in need)
            if (before[t].FirstOrDefault(s => s != "") is { } other)
                Console.WriteLine($"  연결된 {t.Name} 기기의 드라이버({other})를 바꿉니다. 바꾸는 동안 기기가 다시 연결되어 연결이 끊길 수 있습니다.");
        if (Environment.IsPrivilegedProcess)
            Install(need);
        else
            RunElevated(need);

        foreach (var t in need)
        {
            if (!Staged(t, infDir))
                throw new ToolExit($"{t.Name} 드라이버가 드라이버 저장소에 없습니다. USB 드라이버를 설치하지 못했습니다.");
            if (Attached(t, PresentServices(t)))
                Console.WriteLine($"  {t.Name}: 연결된 기기에 {t.Driver} 가 붙었습니다");
            else if (before[t].Count == 0)
                Console.WriteLine($"  {t.Name}: 준비됨 (기기를 연결하면 {t.Driver} 가 붙습니다)");
            else
                Console.WriteLine($"  {t.Name}: 기기 연결이 끊겼습니다. 전원선과 micro-USB 를 모두 뽑고 5초 뒤 " +
                                  $"{(t == Rockchip ? "MaskROM" : "EDL")} 으로 다시 연결하세요.");
        }
    }

    /// <summary>관리자 권한이 없으면 tf.exe 를 관리자 권한으로 다시 띄워 설치한다. 그 출력은 임시 파일로 받아 보여 준다.</summary>
    [SupportedOSPlatform("windows")]
    static void RunElevated(List<Target> targets)
    {
        var log = Path.Combine(Path.GetTempPath(), $"tf-winusb-{Environment.ProcessId}.log");
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            Arguments = $"_winusb \"{log}\" {string.Join(' ', targets.Select(t => t.Key))}",
        };
        Console.WriteLine("  관리자 권한이 필요합니다. 사용자 계정 컨트롤 창이 뜨면 \"예\" 를 누르세요.");
        Process process;
        try
        {
            process = Process.Start(start)!;
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            throw new ToolExit("관리자 권한을 허락하지 않아 USB 드라이버를 설치하지 못했습니다. 다시 실행해 \"예\" 를 누르세요.");
        }
        process.WaitForExit();
        if (File.Exists(log))
        {
            foreach (var line in File.ReadAllLines(log))
                Console.WriteLine(line);
            File.Delete(log);
        }
        if (process.ExitCode != 0)
            throw new ToolExit("USB 드라이버를 설치하지 못했습니다.");
    }

    /// <summary>관리자 권한으로 다시 띄운 tf.exe 가 하는 일(숨은 명령 _winusb). 출력은 부른 쪽이 읽을 파일로 보낸다.</summary>
    [SupportedOSPlatform("windows")]
    public static void Elevated(List<string> args)
    {
        var log = new StreamWriter(args[0], false, new UTF8Encoding(false)) { AutoFlush = true };
        Console.SetOut(log);
        Console.SetError(log);
        Install(args[1..].Select(key => All.FirstOrDefault(t => t.Key == key)
                                       ?? throw new ToolExit($"모르는 기기: {key}")).ToList());
    }

    /// <summary>libusb0.sys·libusbK.dll 을 tools/libusb-win32 에 둔다. 이미 있고 해시가 맞으면 받지 않는다.
    /// 관리자 권한으로 다시 띄운 쪽은 받지 않고 이 폴더에서 읽기만 한다.</summary>
    static void FetchDriverFiles()
    {
        foreach (var f in DriverFiles)
        {
            var path = Path.Combine(DriverDir, f.Name);
            if (File.Exists(path) && Common.Sha256File(path) == f.Sha)
                continue;
            var archive = Common.Download(f.Url, Path.Combine(DriverDir, Path.GetFileName(f.Url)), f.ArchiveSha);
            if (archive.EndsWith(".zip"))
            {
                using var zip = ZipFile.OpenRead(archive);
                (zip.GetEntry(f.Entry) ?? throw new ToolExit($"{Path.GetFileName(archive)} 안에 {f.Entry} 가 없습니다."))
                    .ExtractToFile(path, overwrite: true);
            }
            else
            {
                using var x = SevenZipArchive.OpenArchive(archive);
                var entry = x.Entries.FirstOrDefault(e => e.Key?.Replace('\\', '/') == f.Entry)
                            ?? throw new ToolExit($"{Path.GetFileName(archive)} 안에 {f.Entry} 가 없습니다.");
                using var src = entry.OpenEntryStream();
                using var dst = File.Create(path);
                src.CopyTo(dst);
            }
            File.Delete(archive);
            if (Common.Sha256File(path) != f.Sha)
                throw new ToolExit($"{f.Name} 의 해시가 고정한 값과 다릅니다: {f.Url}");
        }
    }

    [SupportedOSPlatform("windows")]
    static void Install(List<Target> targets)
    {
        var dir = Path.Combine(Path.GetTempPath(), "tf-winusb-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        using var key = RSA.Create(2048);
        var subject = new X500DistinguishedNameBuilder();
        subject.AddCommonName("TF Deck USB driver (autogenerated, private key discarded)");
        var request = new CertificateRequest(subject.Build(), key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.3")], false));
        var now = DateTimeOffset.UtcNow;
        using var cert = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(30));
        using var pub = X509CertificateLoader.LoadCertificate(cert.RawData);
        pub.FriendlyName = "TF Deck USB driver";
        StoreName[] stores = [StoreName.Root, StoreName.TrustedPublisher];
        foreach (var name in stores)
        {
            using var store = new X509Store(name, StoreLocation.LocalMachine);
            store.Open(OpenFlags.ReadWrite);
            store.Add(pub);
        }

        var installed = 0;
        try
        {
            foreach (var t in targets)
            {
                var inf = Path.Combine(dir, $"tf-{t.Key}.inf");
                var cat = Path.Combine(dir, $"tf-{t.Key}.cat");
                File.WriteAllText(inf, Inf(t), Encoding.ASCII);
                var files = new List<string> { inf };
                if (t == Rockchip)
                    foreach (var f in DriverFiles)
                    {
                        files.Add(Path.Combine(dir, f.Name));
                        File.Copy(Path.Combine(DriverDir, f.Name), files[^1]);
                    }
                MakeCatalog(cat, files, t);
                File.WriteAllBytes(cat, Sign(File.ReadAllBytes(cat), cert, key));
                if (!DiInstallDriverW(IntPtr.Zero, inf, DiirflagForceInf, out var reboot))
                    throw new ToolExit($"{t.Name} 드라이버를 넣지 못했습니다: {Error(Marshal.GetLastWin32Error())}");
                installed++;
                Console.WriteLine($"  {t.Name}: 드라이버 저장소에 넣었습니다{(reboot ? " (PC 를 다시 시작해야 합니다)" : "")}");
            }
        }
        finally
        {
            // 하나도 넣지 못했으면 인증서도 남기지 않는다.
            if (installed == 0)
                foreach (var name in stores)
                {
                    using var store = new X509Store(name, StoreLocation.LocalMachine);
                    store.Open(OpenFlags.ReadWrite);
                    store.Remove(pub);
                }
            try
            {
                Directory.Delete(dir, true);
            }
            catch (IOException)
            {
            }
        }
    }

    static string Error(int code) => $"0x{code:X8} {new Win32Exception(code).Message}";

    // ----------------------------------------------------------------------- 카탈로그

    /// <summary>드라이버 꾸러미 파일(INF, 드라이버 파일)을 담은 서명 전 카탈로그를 Windows API(CryptCAT)로 만든다.
    /// Zadig(libwdi)와 같은 형식이다: 카탈로그 1판, 구성원 해시는 SHA-1.
    /// (2판·SHA-256 으로 만든 것은 Windows 11 이 INF 를 찾지 못했다, 0x800B0100.)</summary>
    [SupportedOSPlatform("windows")]
    static void MakeCatalog(string cat, List<string> files, Target t)
    {
        const uint CreateNew = 1, Version1 = 0x100, CertVersion = 0x200;
        const string OsAttr = "2:6.1,2:6.2,2:6.3,2:10.0";
        var h = CryptCATOpen(cat, CreateNew, IntPtr.Zero, Version1, 0);
        if (h == IntPtr.Zero || h == new IntPtr(-1))
            throw Fail("CryptCATOpen");
        var buffers = new List<IntPtr>();
        try
        {
            PutCatAttr(h, "OSAttr", OsAttr);
            PutCatAttr(h, "HWID1", t.HardwareId.ToLowerInvariant());
            foreach (var file in files)
            {
                if (!CryptSIPRetrieveSubjectGuidForCatalogFile(file, IntPtr.Zero, out var subject))
                    throw Fail("CryptSIPRetrieveSubjectGuidForCatalogFile");
                var (indirect, size) = IndirectData(file, subject);
                buffers.Add(indirect);
                var member = CryptCATPutMemberInfo(h, null, FileHash(file), ref subject, CertVersion, size, indirect);
                if (member == IntPtr.Zero)
                    throw Fail("CryptCATPutMemberInfo");
                PutMemberAttr(h, member, "File", Path.GetFileName(file));
                PutMemberAttr(h, member, "OSAttr", OsAttr);
            }
            if (!CryptCATPersistStore(h))
                throw Fail("CryptCATPersistStore");
        }
        finally
        {
            CryptCATClose(h);
            buffers.ForEach(Marshal.FreeHGlobal);
        }
    }

    /// <summary>구성원 이름: Windows 가 카탈로그에서 파일을 찾는 해시(SHA-1)의 16진수.
    /// INF 같은 평평한 파일은 파일 전체, .sys·.dll 은 Authenticode 이미지 해시다.</summary>
    [SupportedOSPlatform("windows")]
    static string FileHash(string path)
    {
        using var file = File.OpenRead(path);
        var hash = new byte[20];
        var size = (uint)hash.Length;
        if (!CryptCATAdminCalcHashFromFileHandle(file.SafeFileHandle.DangerousGetHandle(), ref size, hash, 0))
            throw Fail("CryptCATAdminCalcHashFromFileHandle");
        return Convert.ToHexString(hash, 0, (int)size);
    }

    const uint AttrFlags = 0x10000000 | 0x00010000 | 0x00000001;   // AUTHENTICATED | DATAASCII | NAMEASCII

    static byte[] Utf16z(string s) => Encoding.Unicode.GetBytes(s + "\0");

    [SupportedOSPlatform("windows")]
    static void PutCatAttr(IntPtr h, string name, string value)
    {
        var data = Utf16z(value);
        if (CryptCATPutCatAttrInfo(h, name, AttrFlags, (uint)data.Length, data) == IntPtr.Zero)
            throw Fail("CryptCATPutCatAttrInfo " + name);
    }

    [SupportedOSPlatform("windows")]
    static void PutMemberAttr(IntPtr h, IntPtr member, string name, string value)
    {
        var data = Utf16z(value);
        if (CryptCATPutAttrInfo(h, member, name, AttrFlags, (uint)data.Length, data) == IntPtr.Zero)
            throw Fail("CryptCATPutAttrInfo " + name);
    }

    [SupportedOSPlatform("windows")]
    static (IntPtr Buffer, uint Size) IndirectData(string path, Guid subject)
    {
        using var file = File.OpenRead(path);
        var guid = Marshal.AllocHGlobal(16);
        var name = Marshal.StringToHGlobalUni(path);
        var oid = Marshal.StringToHGlobalAnsi("1.3.14.3.2.26");   // SHA-1
        try
        {
            Marshal.StructureToPtr(subject, guid, false);
            var info = new SipSubjectInfo
            {
                Size = (uint)Marshal.SizeOf<SipSubjectInfo>(),
                SubjectType = guid,
                File = file.SafeFileHandle.DangerousGetHandle(),
                FileName = name,
                DigestOid = oid,
                EncodingType = 0x00010001,   // X509_ASN_ENCODING | PKCS_7_ASN_ENCODING
            };
            uint size = 0;
            if (!CryptSIPCreateIndirectData(ref info, ref size, IntPtr.Zero))
                throw Fail("CryptSIPCreateIndirectData");
            var buffer = Marshal.AllocHGlobal((int)size);
            if (!CryptSIPCreateIndirectData(ref info, ref size, buffer))
            {
                Marshal.FreeHGlobal(buffer);
                throw Fail("CryptSIPCreateIndirectData");
            }
            return (buffer, size);
        }
        finally
        {
            Marshal.FreeHGlobal(guid);
            Marshal.FreeHGlobal(name);
            Marshal.FreeHGlobal(oid);
        }
    }

    static ToolExit Fail(string what) => new($"USB 드라이버 카탈로그를 만들지 못했습니다 ({what}): {Error(Marshal.GetLastWin32Error())}");

    const string OidSignedData = "1.2.840.113549.1.7.2", OidSha256 = "2.16.840.1.101.3.4.2.1", OidRsa = "1.2.840.113549.1.1.1";
    static readonly Asn1Tag Context0 = new(TagClass.ContextSpecific, 0, isConstructed: true);

    /// <summary>서명 없는 카탈로그(PKCS#7 SignedData, 내용은 CTL)에 서명자 하나를 넣는다. PKCS#7 규칙대로 해시는
    /// CTL 의 태그·길이를 뺀 내용 바이트에 대해 계산하고, 서명은 인증 속성에 한다. 속성은 signtool·libwdi 와 같다
    /// (SpcSpOpusInfo, contentType, SpcStatementType 개인 코드 서명, messageDigest).</summary>
    internal static byte[] Sign(byte[] unsignedCatalog, X509Certificate2 cert, RSA key)
    {
        var outer = new AsnReader(unsignedCatalog, AsnEncodingRules.DER).ReadSequence();
        if (outer.ReadObjectIdentifier() != OidSignedData)
            throw new ToolExit("카탈로그 형식이 예상과 다릅니다.");
        var signedData = outer.ReadSequence(Context0).ReadSequence();
        signedData.ReadInteger();
        signedData.ReadSetOf();
        var inner = signedData.ReadSequence();
        var contentType = inner.ReadObjectIdentifier();
        var ctl = inner.ReadSequence(Context0).ReadEncodedValue().ToArray();
        AsnDecoder.ReadEncodedValue(ctl, AsnEncodingRules.DER, out var contentOffset, out var contentLength, out _);
        var digest = SHA256.HashData(ctl.AsSpan(contentOffset, contentLength));

        var attributes = new AsnWriter(AsnEncodingRules.DER);
        attributes.PushSetOf();
        attributes.PushSequence();
        attributes.WriteObjectIdentifier("1.3.6.1.4.1.311.2.1.12");
        attributes.PushSetOf();
        attributes.PushSequence();
        attributes.PopSequence();
        attributes.PopSetOf();
        attributes.PopSequence();
        attributes.PushSequence();
        attributes.WriteObjectIdentifier("1.3.6.1.4.1.311.2.1.11");
        attributes.PushSetOf();
        attributes.PushSequence();
        attributes.WriteObjectIdentifier("1.3.6.1.4.1.311.2.1.21");
        attributes.PopSequence();
        attributes.PopSetOf();
        attributes.PopSequence();
        attributes.PushSequence();
        attributes.WriteObjectIdentifier("1.2.840.113549.1.9.3");
        attributes.PushSetOf();
        attributes.WriteObjectIdentifier(contentType);
        attributes.PopSetOf();
        attributes.PopSequence();
        attributes.PushSequence();
        attributes.WriteObjectIdentifier("1.2.840.113549.1.9.4");
        attributes.PushSetOf();
        attributes.WriteOctetString(digest);
        attributes.PopSetOf();
        attributes.PopSequence();
        attributes.PopSetOf();
        var signedAttributes = attributes.Encode();
        var signature = key.SignData(signedAttributes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        signedAttributes[0] = 0xA0;   // SignerInfo 안에서는 [0] IMPLICIT SET

        static void Algorithm(AsnWriter w, string oid)
        {
            w.PushSequence();
            w.WriteObjectIdentifier(oid);
            w.WriteNull();
            w.PopSequence();
        }

        var w = new AsnWriter(AsnEncodingRules.DER);
        w.PushSequence();
        w.WriteObjectIdentifier(OidSignedData);
        w.PushSequence(Context0);
        w.PushSequence();
        w.WriteInteger(1);
        w.PushSetOf();
        Algorithm(w, OidSha256);
        w.PopSetOf();
        w.PushSequence();
        w.WriteObjectIdentifier(contentType);
        w.PushSequence(Context0);
        w.WriteEncodedValue(ctl);
        w.PopSequence(Context0);
        w.PopSequence();
        w.PushSetOf(Context0);
        w.WriteEncodedValue(cert.RawData);
        w.PopSetOf(Context0);
        w.PushSetOf();
        w.PushSequence();
        w.WriteInteger(1);
        w.PushSequence();
        w.WriteEncodedValue(cert.IssuerName.RawData);
        w.WriteInteger(cert.SerialNumberBytes.Span);
        w.PopSequence();
        Algorithm(w, OidSha256);
        w.WriteEncodedValue(signedAttributes);
        Algorithm(w, OidRsa);
        w.WriteOctetString(signature);
        w.PopSequence();
        w.PopSetOf();
        w.PopSequence();
        w.PopSequence(Context0);
        w.PopSequence();
        return w.Encode();
    }

    // ----------------------------------------------------------------------- Windows API

    const uint DiirflagForceInf = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    struct SipSubjectInfo
    {
        public uint Size;
        public IntPtr SubjectType;
        public IntPtr File;
        public IntPtr FileName;
        public IntPtr DisplayName;
        public uint Reserved1;
        public uint IntVersion;
        public IntPtr Prov;
        public IntPtr DigestOid;
        public uint DigestParametersSize;
        public IntPtr DigestParameters;
        public uint Flags;
        public uint EncodingType;
        public uint Reserved2;
        public uint CapiSettings;
        public uint SecuritySettings;
        public uint Index;
        public uint UnionChoice;
        public IntPtr Union;
        public IntPtr ClientData;
    }

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CryptCATOpen(string fileName, uint openFlags, IntPtr prov, uint publicVersion, uint encodingType);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CryptCATPutCatAttrInfo(IntPtr catalog, string referenceTag, uint attrTypeAndAction, uint cbData, byte[] data);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CryptCATPutMemberInfo(IntPtr catalog, string? fileName, string referenceTag, ref Guid subjectType,
                                               uint certVersion, uint cbIndirectData, IntPtr indirectData);

    [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CryptCATPutAttrInfo(IntPtr catalog, IntPtr member, string referenceTag, uint attrTypeAndAction,
                                             uint cbData, byte[] data);

    [DllImport("wintrust.dll", SetLastError = true)]
    static extern bool CryptCATPersistStore(IntPtr catalog);

    [DllImport("wintrust.dll", SetLastError = true)]
    static extern bool CryptCATAdminCalcHashFromFileHandle(IntPtr file, ref uint cbHash, byte[] hash, uint flags);

    [DllImport("wintrust.dll", SetLastError = true)]
    static extern bool CryptCATClose(IntPtr catalog);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CryptSIPRetrieveSubjectGuidForCatalogFile(string fileName, IntPtr file, out Guid subject);

    [DllImport("crypt32.dll", SetLastError = true)]
    static extern bool CryptSIPCreateIndirectData(ref SipSubjectInfo subjectInfo, ref uint cbIndirectData, IntPtr indirectData);

    [DllImport("newdev.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool DiInstallDriverW(IntPtr parent, string infPath, uint flags, out bool needReboot);
}
