// 토스 프론트 → 스트림덱 설치 도구. Windows(tf.exe)·macOS(tf) 에서 같은 명령으로 쓴다. Python 이 없어도 돈다.
using System.IO.Compression;
using System.Text;

namespace Tf;

public static class Program
{
    const string RkbinUrl = "https://raw.githubusercontent.com/rockchip-linux/rkbin/3e288fe814e059dd06833495f845cab04ac20a5c/bin/rk33/";
    // EDL 에서 기기 RAM 에 올리는 프로그램. 공개 가이드 13-2절이 쓰는 파일로, 커뮤니티가 다른 기기(Lenovo "Elm")
    // 펌웨어에서 꺼낸 것이다. 출처: https://gall.dcinside.com/mgallery/board/view/?id=sff&no=1722361
    const string FirehoseUrl = "https://drive.usercontent.google.com/download?id=1SVRrSF0qJrDX45HycvVSFWgLfy8GTQYJ&export=download&confirm=t";

    static string Usage()
    {
        var c = Common.Cli;
        return $"""
            토스 프론트 → 스트림덱 설치 도구. Windows·macOS 에서 같은 명령으로 쓴다. (이 파일이 있는 폴더에서 실행)

              {c} setup                         필요한 도구를 내려받는다 (처음 한 번)
              {c} setup gen1                    1·1.5세대 백업에 필요한 도구만 내려받는다
              {c} check                         연결된 기기와 상태를 본다 (읽기만)

              1·1.5세대 (PLF00WH·PLF02WH)
              {c} gen1 diagnose [--probe-loader]  USB·로더 진단 (옵션은 RAM 전송까지 시험)
              {c} gen1 trace <추적 파일.etl>      Windows USB 추적에서 로더 전송 결과 요약
              {c} gen1 backup                   순정 펌웨어 백업 (기기: MaskROM)
              {c} gen1 build   [백업 폴더]       설치 이미지 만들기 (기기 불필요)
              {c} gen1 install [백업 폴더]       LineageOS 18.1 설치 (기기: MaskROM)
              {c} gen1 restore [백업 폴더] [--erase-userdata]   순정으로 되돌리기

              2세대 (PLF20WH)
              {c} gen2 backup [--resume 백업 폴더]   순정 UFS 전체 백업 (기기: EDL)
              {c} gen2 build   [백업 폴더]           설치 이미지 만들기 (기기 불필요)
              {c} gen2 install [설치 폴더]           LineageOS 23.2 설치 (기기: EDL)
              {c} gen2 restore [설치 폴더] [--with-userdata]   순정으로 되돌리기

              {c} kiosk [APK 경로]               덱 앱 설치 + 기기 소유자 지정 (기기: adb)
                                             APK 를 빼면 직접 만든 것, 없으면 GitHub 에 배포된 것을 받아 쓴다
              {c} --version                     이 도구의 버전

            폴더를 빼면 가장 최근 것을 쓴다. 기기에 쓰는 명령은 쓰기 전에 무엇을 쓸지 보여 주고 yes 를 입력받는다.
            """.Replace("\r", "");
    }

    public static int Main(string[] argv)
    {
        if (Common.Windows)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.InputEncoding = new UTF8Encoding(false);
        }
        int code;
        try
        {
            code = Run(argv);
        }
        catch (ToolExit e)
        {
            Console.Out.Flush();
            Console.Error.WriteLine(e.Message);
            code = 1;
        }
        catch (Exception e) when (e is EdlException or RockusbException or UsbException or IOException
                                      or UnauthorizedAccessException or InvalidOperationException or HttpRequestException)
        {
            Console.Out.Flush();
            Console.Error.WriteLine($"오류: {e.Message}");
            code = 1;
        }
        Console.Out.Flush();
        // libusb 정리(libusb_exit)는 기기가 막 다시 연결되는 순간 멈출 수 있어(1.5세대 실기에서 rkdeveloptool 로 겪음),
        // 정리하지 않고 끝낸다. 열어 둔 파일은 위에서 모두 닫혔다.
        Environment.Exit(code);
        return code;
    }

    public static int Run(string[] argv)
    {
        var yes = argv.Contains("--yes");
        var args = argv.Where(a => a != "--yes").ToList();
        if (args.Count == 0 || args[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine($"TF 설치 도구 {Common.Version}");
            Console.WriteLine(Usage());
            return 0;
        }
        var cmd = args[0];
        if (cmd == "--version")
        {
            Console.WriteLine(Common.Version);
            return 0;
        }
        Console.WriteLine($"TF 설치 도구 {Common.Version}");
        switch (cmd)
        {
            case "setup":
                if (args.Count > 2 || (args.Count == 2 && args[1] != "gen1"))
                    throw new ToolExit($"사용법: {Common.Cli} setup [gen1]");
                Setup(gen1Only: args.Count == 2);
                return 0;
            case "check":
                Check();
                return 0;
            case "_winusb" when OperatingSystem.IsWindows() && args.Count >= 3:
                WinUsbDriver.Elevated(args[1..]);   // setup 이 관리자 권한으로 다시 띄운 것
                return 0;
            case "kiosk":
                Kiosk.Run(args[1..], yes);
                return 0;
            case "gen1" when args.Count > 1:
                Gen1Command(args[1..], yes);
                return 0;
            case "gen2" when args.Count > 1:
                Gen2Command(args[1..], yes);
                return 0;
            default:
                Console.WriteLine(Usage());
                return 1;
        }
    }

    // ----------------------------------------------------------------------- setup

    static void Setup(bool gen1Only)
    {
        Console.WriteLine("== 1·1.5세대 로더 (Rockchip rkbin)");
        foreach (var loader in Rk.Loader)
            Common.Download(RkbinUrl + loader.Name, Path.Combine(Paths.Rkbin, loader.Name), loader.FileSha);
        Rk.LoaderPayloads(Paths.Rkbin);
        Console.WriteLine("  준비됨");

        if (!gen1Only)
        {
            Console.WriteLine("== 2세대 Firehose");
            Common.Download(FirehoseUrl, Paths.Firehose, Gen2.FirehoseSha);
            Console.WriteLine("  준비됨");

            Console.WriteLine("== adb (Android platform-tools)");
            var tools = Path.Combine(Paths.Tools, "platform-tools");
            if (!File.Exists(Path.Combine(tools, Common.Windows ? "adb.exe" : "adb")))
            {
                var system = Common.Windows ? "windows" : OperatingSystem.IsMacOS() ? "darwin" : "linux";
                var archive = Common.Download($"https://dl.google.com/android/repository/platform-tools-latest-{system}.zip",
                                              Path.Combine(Paths.Tools, "platform-tools.zip"));
                ZipFile.ExtractToDirectory(archive, Paths.Tools, overwriteFiles: true);
                File.Delete(archive);
                if (!OperatingSystem.IsWindows())
                    foreach (var tool in new[] { "adb", "fastboot" })
                        File.SetUnixFileMode(Path.Combine(tools, tool), (UnixFileMode)0b111_101_101);
            }
            Console.WriteLine("  준비됨");
        }
        if (OperatingSystem.IsWindows())
            WinUsbDriver.Setup(gen1Only);
        Console.WriteLine($"\n준비 완료. 기기를 연결한 뒤 {Common.Cli} check 로 확인하세요.");
    }

    // ----------------------------------------------------------------------- check

    static void Check()
    {
        var found = false;
        foreach (var dev in Rk.Find())
        {
            found = true;
            Console.WriteLine($"1·1.5세대 (Rockchip): {dev.Describe()}");
            Console.WriteLine($"  → USB 인식 확인. 실제 로더 전송과 저장장치 읽기는 {Common.Cli} gen1 backup 에서 확인합니다.");
            dev.Dispose();
        }
        var edl = Usb.Host.Find(Edl.Vid, Edl.Pid);
        if (edl.Count > 0)
        {
            found = true;
            Console.WriteLine($"2세대 EDL (05c6:9008): {edl.Count}대");
            Console.WriteLine($"  → {Common.Cli} gen2 backup / install / restore 를 쓸 수 있습니다.");
            Console.WriteLine("    한 번 연결한 프로그램이 끝나면 기기가 USB 에서 사라집니다. 명령마다 EDL 로 다시 넣어야 합니다.");
        }
        foreach (var d in edl)
            d.Dispose();
        var adb = true;
        try
        {
            Common.AdbPath();
        }
        catch (ToolExit)
        {
            adb = false;
        }
        foreach (var (serial, state, model) in adb ? Kiosk.Devices() : [])
        {
            found = true;
            Console.WriteLine($"adb 기기: {model} ({state})");
            if (state == "unauthorized")
                Console.WriteLine("  → 기기 화면의 \"USB 디버깅을 허용하시겠습니까?\" 에서 허용을 누르세요.");
            else if (state == "device")
            {
                string Prop(string key) => Kiosk.Adb(["-s", serial, "shell", "getprop", key]).Out.Trim();
                var lineage = Prop("ro.lineage.version");
                Console.WriteLine($"  Android {Prop("ro.build.version.release")}, LineageOS {(lineage.Length > 0 ? lineage : "아님")}, " +
                                  $"부팅 {(Prop("sys.boot_completed") == "1" ? "완료" : "중")}");
                Console.WriteLine($"  → {Common.Cli} kiosk 로 덱 앱을 설치할 수 있습니다.");
            }
        }
        if (!found)
        {
            Console.WriteLine("연결된 기기가 없습니다. docs/install.md 의 \"기기 연결\" 을 보세요.");
            if (Common.Windows)
                Console.WriteLine(Common.DriverHint);
        }
    }

    // ----------------------------------------------------------------------- gen1 / gen2

    static void Gen1Command(List<string> args, bool yes)
    {
        var (cmd, rest) = (args[0], args[1..]);
        if (cmd == "diagnose")
        {
            if (rest.Count > 1 || (rest.Count == 1 && rest[0] != "--probe-loader"))
                throw new ToolExit($"사용법: {Common.Cli} gen1 diagnose [--probe-loader]");
            Gen1.Diagnose(rest.Count == 1, yes);
            return;
        }
        if (cmd == "trace")
        {
            if (rest.Count != 1)
                throw new ToolExit($"사용법: {Common.Cli} gen1 trace <추적 파일.etl>");
            UsbTrace.Run(rest[0]);
            return;
        }
        if (cmd is not ("backup" or "build" or "install" or "restore"))
            throw new ToolExit(Usage());
        var erase = rest.Contains("--erase-userdata");
        rest = rest.Where(a => a != "--erase-userdata").ToList();
        if (cmd == "backup")
        {
            Gen1.Backup(yes);
            return;
        }
        if (cmd == "install" && rest.Count == 0 && Gen1.OutBackupName() is { } name)
            rest = [Path.Combine(Paths.Gen1Backups, name)];
        var backup = rest.Count > 0 ? Paths.Arg(rest[0]) : Paths.Latest(Paths.Gen1Backups, Gen1.IsCompleteBackup, "완료된 백업 폴더");
        if (backup.EndsWith(".partial"))
            throw new ToolExit($"완료된 백업 폴더가 아닙니다: {backup}");
        if (cmd == "build")
            Gen1.Build(backup);
        else
            Gen1.Flash(cmd, backup, erase, yes);
    }

    static bool Complete(string folder)
    {
        var manifest = Path.Combine(folder, "manifest.json");
        return File.Exists(manifest) && Gen2.ReadJson(manifest)["full_backup_complete"]?.GetValue<bool>() == true;
    }

    static void Gen2Command(List<string> args, bool yes)
    {
        var (cmd, rest) = (args[0], args[1..]);
        if (cmd is not ("backup" or "build" or "install" or "restore"))
            throw new ToolExit(Usage());
        if (cmd == "backup")
        {
            string output;
            var resume = rest.FirstOrDefault() == "--resume";
            if (resume)
                output = rest.Count > 1 ? Paths.Arg(rest[1])
                                        : Paths.Latest(Paths.Gen2Backups, p => File.Exists(Path.Combine(p, "manifest.json")), "백업 폴더");
            else
                output = Path.Combine(Paths.Gen2Backups, Common.Timestamp());
            Common.WaitSteady(Edl.Vid, Edl.Pid, Edl.Label);
            Gen2.Backup(output, resume);
            return;
        }
        if (cmd == "build")
        {
            Gen2Build.Build(rest.Count > 0 ? Paths.Arg(rest[0]) : Paths.Latest(Paths.Gen2Backups, Complete, "완료된 백업 폴더"));
            return;
        }
        var withUserdata = rest.Contains("--with-userdata");
        rest = rest.Where(a => a != "--with-userdata").ToList();
        var target = rest.Count > 0
            ? Paths.Arg(rest[0])
            : Paths.Latest(Paths.Gen2Out, p => !Path.GetFileName(p).StartsWith("restore-") && File.Exists(Path.Combine(p, "plan.json")), "설치 폴더");
        if (cmd == "restore")
        {
            Console.WriteLine("== 백업에서 되돌릴 내용 꺼내기");
            target = Gen2Flash.MakeRestore(target, withUserdata);
        }
        var plan = Gen2.ReadJson(Path.Combine(target, "plan.json"));
        var lines = new List<string> { $"{(cmd == "install" ? "설치" : "되돌리기")}: 아래 영역을 기기에 씁니다. ({Path.GetFileName(target)})" };
        foreach (var w in Gen2Flash.Writes(plan))
        {
            var how = w.Erase is not null ? "0 으로 지움" : w.File;
            lines.Add($"  LUN{w.Lun} {w.Name,-9} {(w.Sectors * 4096) >> 20,5} MiB  {how}");
        }
        lines.Add("  userdata 를 지우므로 기기의 앱·설정이 모두 지워집니다.");
        Common.Confirm(lines, yes);
        Common.WaitSteady(Edl.Vid, Edl.Pid, Edl.Label);
        Gen2Flash.Flash(target);
    }
}
