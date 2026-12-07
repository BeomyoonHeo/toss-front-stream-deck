#!/usr/bin/env python3
"""토스 프론트 → 스트림덱 설치 도구. Windows·macOS 에서 같은 명령으로 쓴다. (builder 폴더에서 실행)

  python tf.py setup                         필요한 도구를 내려받는다 (처음 한 번)
  python tf.py setup gen1                    1·1.5세대 백업에 필요한 도구만 내려받는다
  python tf.py check                         연결된 기기와 상태를 본다 (읽기만)

  1·1.5세대 (PLF00WH·PLF02WH)
  python tf.py gen1 diagnose [--probe-loader]  USB·로더 진단 (옵션은 RAM 전송까지 시험)
  python tf.py gen1 backup                   순정 펌웨어 백업 (기기: MaskROM)
  python tf.py gen1 build   [백업 폴더]       설치 이미지 만들기 (Docker, 기기 불필요)
  python tf.py gen1 install [백업 폴더]       LineageOS 18.1 설치 (기기: MaskROM)
  python tf.py gen1 restore [백업 폴더] [--erase-userdata]   순정으로 되돌리기

  2세대 (PLF20WH)
  python tf.py gen2 backup [--resume 백업 폴더]   순정 UFS 전체 백업 (기기: EDL)
  python tf.py gen2 build   [백업 폴더]           설치 이미지 만들기 (Docker, 기기 불필요)
  python tf.py gen2 install [설치 폴더]           LineageOS 23.2 설치 (기기: EDL)
  python tf.py gen2 restore [설치 폴더] [--with-userdata]   순정으로 되돌리기

  python tf.py kiosk [APK 경로]               덱 앱 설치 + 기기 소유자 지정 (기기: adb)
                                             APK 를 빼면 직접 만든 것, 없으면 GitHub 에 배포된 것을 받아 쓴다
  python tf.py --version                     이 도구의 버전

폴더를 빼면 가장 최근 것을 쓴다. 기기에 쓰는 명령은 쓰기 전에 무엇을 쓸지 보여 주고 yes 를 입력받는다.
"""
import json
import os
import shutil
import subprocess
import sys
import traceback
import urllib.request
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
VERSION = (HERE / 'VERSION').read_text(encoding='utf-8').strip()   # 버전은 builder/VERSION 한 곳에 적는다
sys.path[:0] = [str(HERE), str(HERE / 'gen2')]
import common  # noqa: E402

USB_REQUIREMENTS = ['pyusb==1.3.1', 'libusb-package==1.0.30.1']
REQUIREMENTS = USB_REQUIREMENTS + ['pyserial==3.5', 'docopt==0.6.2',
                'pycryptodome==3.23.0', 'colorama==0.4.6']
RKBIN_URL = 'https://raw.githubusercontent.com/rockchip-linux/rkbin/3e288fe814e059dd06833495f845cab04ac20a5c/bin/rk33/'
EDL_COMMIT = '01f84bf99a21ba4d378e17444a1dba7f7edb0c49'      # 공개 가이드와 2세대 선행 사례가 쓴 커밋
EDL_DIR = HERE / 'gen2/tools/src/edl'
# EDL 에서 기기 RAM 에 올리는 프로그램. 공개 가이드 13-2절이 쓰는 파일로, 커뮤니티가 다른 기기(Lenovo "Elm")
# 펌웨어에서 꺼낸 것이다. 출처: https://gall.dcinside.com/mgallery/board/view/?id=sff&no=1722361
FIREHOSE_URL = ('https://drive.usercontent.google.com/download?id=1SVRrSF0qJrDX45HycvVSFWgLfy8GTQYJ'
                '&export=download&confirm=t')
PLATFORM_TOOLS = {'win32': 'windows', 'darwin': 'darwin'}
# 경로를 주지 않으면 배포용(release)을 쓰고, 서명 키가 없어 release 를 못 만든 PC 에서는 debug 를 쓴다
KIOSK_APKS = [HERE.parent / 'kiosk/app/build/outputs/apk/release/app-release.apk',
              HERE.parent / 'kiosk/app/build/outputs/apk/debug/app-debug.apk']
KIOSK_ADMIN = 'dev.tfdeck.kiosk/.lockdown.AdminReceiver'
# 직접 만든 APK 가 없으면 여기에 배포된 덱 앱(태그 deck-v…)을 받는다
RELEASES_URL = 'https://api.github.com/repos/BeomyoonHeo/toss-front-stream-deck/releases?per_page=50'
EDL = (0x05C6, 0x9008)


def in_venv():
    return Path(sys.prefix).resolve() == common.VENV.resolve()


# --------------------------------------------------------------------------- #
# setup
# --------------------------------------------------------------------------- #
def setup(gen1_only=False):
    print('== Python 패키지 (builder/tools/venv)', flush=True)
    py = common.venv_python()
    if not py.exists():
        subprocess.run([sys.executable, '-m', 'venv', str(common.VENV)], check=True)
    marker = common.VENV / 'requirements.txt'
    requirements = USB_REQUIREMENTS if gen1_only else REQUIREMENTS
    installed = marker.read_text(encoding='utf-8').split() if marker.exists() else []
    if not set(requirements).issubset(installed):
        subprocess.run([str(py), '-m', 'pip', 'install', '--disable-pip-version-check', '-q', *requirements],
                       check=True)
        marker.write_text('\n'.join(requirements) + '\n', encoding='utf-8')
    print('  준비됨', flush=True)

    print('== 1·1.5세대 로더 (Rockchip rkbin)', flush=True)
    import rockusb
    for _req, name, sha, _delay, _payload in rockusb.LOADER:
        common.download(RKBIN_URL + name, HERE / 'tools/src/rkbin/bin/rk33' / name, sha256=sha)
    rockusb.loader_payloads(HERE / 'tools/src/rkbin/bin/rk33')
    print('  준비됨', flush=True)

    if not gen1_only:
        setup_remaining_tools()
    print('\n준비 완료. 기기를 연결한 뒤 python tf.py check 로 확인하세요.')
    if common.WINDOWS:
        print('Windows: 기기를 처음 연결하면 Zadig 로 WinUSB 드라이버를 한 번 설치해야 합니다 (docs/install.md 참고).')


def setup_remaining_tools():
    print('== 2세대 EDL 도구 (bkerler/edl) 와 Firehose', flush=True)
    if not (EDL_DIR / 'edl/Library/firehose.py').exists():
        archive = common.download(f'https://github.com/bkerler/edl/archive/{EDL_COMMIT}.zip', common.TOOLS / 'edl.zip')
        shutil.rmtree(EDL_DIR, ignore_errors=True)
        with zipfile.ZipFile(archive) as z:
            z.extractall(EDL_DIR.parent)
        (EDL_DIR.parent / f'edl-{EDL_COMMIT}').rename(EDL_DIR)
        archive.unlink()
    import backup as gen2_backup
    common.download(FIREHOSE_URL, HERE / 'gen2/cache/firehose.elf', sha256=gen2_backup.FIREHOSE_SHA256)
    print('  준비됨', flush=True)

    print('== adb (Android platform-tools)', flush=True)
    adb = common.TOOLS / 'platform-tools' / ('adb.exe' if common.WINDOWS else 'adb')
    if not adb.exists():
        system = PLATFORM_TOOLS.get(sys.platform, 'linux')
        archive = common.download(f'https://dl.google.com/android/repository/platform-tools-latest-{system}.zip',
                                  common.TOOLS / 'platform-tools.zip')
        with zipfile.ZipFile(archive) as z:
            z.extractall(common.TOOLS)
        archive.unlink()
        if not common.WINDOWS:
            for tool in ('adb', 'fastboot'):
                os.chmod(common.TOOLS / 'platform-tools' / tool, 0o755)
    print('  준비됨', flush=True)

    print('== Docker (설치 이미지를 만들 때만 필요)', flush=True)
    if not shutil.which('docker'):
        print('  없음: Docker Desktop 을 설치하세요. (백업·설치에는 필요 없습니다)')
    elif subprocess.run(['docker', 'version'], capture_output=True).returncode:
        print('  설치돼 있지만 꺼져 있습니다. build 전에 Docker Desktop 을 켜 주세요.')
    else:
        print('  준비됨')
# --------------------------------------------------------------------------- #
# check
# --------------------------------------------------------------------------- #
def adb_devices(adb):
    out = subprocess.run([adb, 'devices', '-l'], capture_output=True, text=True).stdout
    result = []
    for line in out.splitlines()[1:]:
        cols = line.split()
        if len(cols) >= 2:
            model = next((c[6:] for c in cols if c.startswith('model:')), '?')
            result.append((cols[0], cols[1], model))
    return result


def check():
    import rockusb
    found = False
    for dev in rockusb.find(common.usb_backend()):
        found = True
        print(f'1·1.5세대 (Rockchip): {dev.describe()}')
        print('  → USB 인식 확인. 실제 로더 전송과 저장장치 읽기는 python tf.py gen1 backup 에서 확인합니다.')
    edl = common.usb_find(*EDL)
    if edl:
        found = True
        print(f'2세대 EDL (05c6:9008): {len(edl)}대')
        print('  → python tf.py gen2 backup / install / restore 를 쓸 수 있습니다.')
        print('    한 번 연결한 프로그램이 끝나면 기기가 USB 에서 사라집니다. 명령마다 EDL 로 다시 넣어야 합니다.')
    try:
        adb = common.adb_path()
    except SystemExit:
        adb = None
    for serial, state, model in (adb_devices(adb) if adb else []):
        found = True
        print(f'adb 기기: {model} ({state})')
        if state == 'unauthorized':
            print('  → 기기 화면의 "USB 디버깅을 허용하시겠습니까?" 에서 허용을 누르세요.')
        elif state == 'device':
            props = {}
            for key in ('ro.product.model', 'ro.build.version.release', 'ro.lineage.version', 'sys.boot_completed'):
                props[key] = subprocess.run([adb, '-s', serial, 'shell', 'getprop', key],
                                            capture_output=True, text=True).stdout.strip()
            print(f"  Android {props['ro.build.version.release']}, LineageOS {props['ro.lineage.version'] or '아님'}, "
                  f"부팅 {'완료' if props['sys.boot_completed'] == '1' else '중'}")
            print('  → python tf.py kiosk 로 덱 앱을 설치할 수 있습니다.')
    if not found:
        print('연결된 기기가 없습니다. docs/install.md 의 "기기 연결" 을 보세요.')
        if common.WINDOWS:
            print(common.ZADIG_HINT)


# --------------------------------------------------------------------------- #
# kiosk
# --------------------------------------------------------------------------- #
def kiosk(args, yes):
    adb = common.adb_path()
    apk = Path(args[0]) if args else next((p for p in KIOSK_APKS if p.exists()), None)
    if args and not apk.exists() and (HERE / args[0]).exists():
        apk = HERE / args[0]
    if apk is not None and not apk.exists():
        raise SystemExit(f'APK 가 없습니다: {apk}\n'
                         'Android Studio 로 kiosk 폴더를 열고 APK 를 만드세요 (docs/install.md 의 "APK 만들기").')
    ready = [d for d in adb_devices(adb) if d[1] == 'device']
    if not ready:
        states = ', '.join(state for _, state, _ in adb_devices(adb)) or '없음'
        raise SystemExit(f'adb 로 쓸 수 있는 기기가 없습니다 (현재: {states}).\n'
                         '기기에서 설정 > 휴대전화 정보 > 빌드 번호를 7번 눌러 개발자 옵션을 켜고, '
                         '개발자 옵션에서 USB 디버깅을 켠 뒤 허용 창에서 허용하세요.')
    if len(ready) > 1:
        raise SystemExit('adb 기기가 여러 대입니다. 한 대만 연결하세요.')
    serial = ready[0][0]

    def shell(*cmd):
        r = subprocess.run([adb, '-s', serial, *cmd], capture_output=True, text=True, encoding='utf-8', errors='replace')
        return (r.stdout + r.stderr).strip()

    policy = shell('shell', 'dumpsys', 'device_policy')
    owner = policy[policy.find('Device Owner'):][:400] if 'Device Owner' in policy else ''
    already = 'dev.tfdeck.kiosk' in owner
    if owner and not already:
        raise SystemExit('다른 앱이 이미 기기 소유자입니다. 덱 앱을 기기 소유자로 지정할 수 없습니다.')
    if apk is None:
        apk = released_apk()
    if not already:
        common.confirm([
            '덱 앱을 설치하고 기기 소유자(Device Owner)로 지정합니다.',
            '  - 지정하면 홈·최근 앱 버튼이 막히고 덱 앱만 화면에 뜹니다.',
            '  - Google 계정이 있으면 지정이 거부됩니다. 계정은 지정한 뒤에 추가하세요.',
            f'  - 되돌리기: debug 빌드는 adb shell dpm remove-active-admin {KIOSK_ADMIN}',
            '    release 빌드는 공장 초기화로만 풀립니다.',
        ], yes)
    print(f'== 설치 ({apk.name})', flush=True)
    result = shell('install', '-t', '-r', str(apk))
    if 'Success' not in result:
        hint = ('\n덱에 깔린 덱 앱과 서명 키가 다릅니다. 같은 키로 서명한 APK 를 쓰세요 (docs/install.md 의 "APK 만들기").'
                if 'INSTALL_FAILED_UPDATE_INCOMPATIBLE' in result else '')
        raise SystemExit(f'설치 실패:\n{result}{hint}')
    if not already:
        print('== 기기 소유자 지정', flush=True)
        result = shell('shell', 'dpm', 'set-device-owner', KIOSK_ADMIN)
        if 'Success' not in result:
            raise SystemExit(f'기기 소유자 지정 실패:\n{result}\n'
                             '설정 > 계정 에 계정이 있으면 모두 지운 뒤 다시 실행하세요.')
    # 다시 설치하면 그 순간 잠금이 풀린다. 앱을 띄우면 앱이 스스로 홈 지정과 화면 고정을 다시 한다.
    shell('shell', 'am', 'start', '-n', 'dev.tfdeck.kiosk/.MainActivity')
    print('완료. 기기 화면에 덱 앱이 떠 있어야 합니다. PC 쪽 연결은 docs/pc.md 를 보세요.')


def released_apk():
    """GitHub 에 배포된 가장 최근 덱 앱(태그 deck-v…)을 cache/kiosk/<버전>/ 에 받는다. 받아 둔 것이 있으면 그대로 쓴다."""
    req = urllib.request.Request(RELEASES_URL, headers={'Accept': 'application/vnd.github+json',
                                                        'User-Agent': f'tf.py/{VERSION}'})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            releases = json.load(r)
    except OSError as e:
        raise SystemExit(f'배포된 덱 앱을 찾지 못했습니다 ({e}).\n'
                         '인터넷 연결을 확인하거나, APK 경로를 주세요: python tf.py kiosk <APK 경로>')
    for release in releases:
        if release['draft'] or release['prerelease'] or not release['tag_name'].startswith('deck-v'):
            continue
        asset = next((a for a in release['assets'] if a['name'].endswith('.apk')), None)
        if asset:
            break
    else:
        raise SystemExit('배포된 덱 앱이 없습니다.\n'
                         'Android Studio 로 kiosk 폴더를 열고 APK 를 만드세요 (docs/install.md 의 "APK 만들기").')
    version = release['tag_name'][len('deck-v'):]
    digest = asset.get('digest') or ''
    print(f'== 배포된 덱 앱 {version}', flush=True)
    return common.download(asset['browser_download_url'], HERE / 'cache/kiosk' / version / asset['name'],
                           sha256=digest[len('sha256:'):] if digest.startswith('sha256:') else None)


# --------------------------------------------------------------------------- #
# gen1 / gen2
# --------------------------------------------------------------------------- #
def arg_path(text):
    """현재 폴더 기준으로 없으면 builder 폴더 기준으로 찾는다."""
    path = Path(text)
    if not path.exists() and (HERE / text).exists():
        path = HERE / text
    if not path.exists():
        raise SystemExit(f'폴더가 없습니다: {text}')
    return path.resolve()


def latest(folder, accept, what):
    candidates = sorted(p for p in folder.glob('*') if p.is_dir() and accept(p)) if folder.exists() else []
    if not candidates:
        raise SystemExit(f'{what} 이(가) 없습니다: {folder}')
    print(f'(가장 최근 {what}: {candidates[-1].relative_to(HERE)})', flush=True)
    return candidates[-1]


def gen1(args, yes):
    import gen1 as g
    cmd, rest = args[0], args[1:]
    if cmd == 'diagnose':
        if rest not in ([], ['--probe-loader']):
            raise SystemExit('사용법: python tf.py gen1 diagnose [--probe-loader]')
        return g.diagnose(probe_loader=bool(rest), yes=yes)
    if cmd not in ('backup', 'build', 'install', 'restore'):
        raise SystemExit(__doc__)
    erase = '--erase-userdata' in rest
    rest = [a for a in rest if a != '--erase-userdata']
    if cmd == 'backup':
        return g.backup(yes)
    if cmd == 'install' and not rest and (g.OUT / 'manifest.txt').exists():
        name = next((l.split()[1] for l in (g.OUT / 'manifest.txt').read_text(encoding='utf-8').splitlines()
                     if l.startswith('backup ')), None)
        rest = [str(g.BACKUPS / name)] if name else []
    backup = arg_path(rest[0]) if rest else latest(g.BACKUPS, g.is_complete_backup, '완료된 백업 폴더')
    if backup.name.endswith('.partial'):
        raise SystemExit(f'완료된 백업 폴더가 아닙니다: {backup}')
    if cmd == 'build':
        return g.build(backup)
    return g.flash(cmd, backup, erase, yes)


def gen2(args, yes):
    import backup as g2_backup
    import build as g2_build
    import flash as g2_flash
    import make_restore
    cmd, rest = args[0], args[1:]
    if cmd not in ('backup', 'build', 'install', 'restore'):
        raise SystemExit(__doc__)
    backups, outs = HERE / 'gen2/backups', HERE / 'gen2/out'
    if cmd == 'backup':
        if rest[:1] == ['--resume']:
            out = arg_path(rest[1]) if len(rest) > 1 else latest(backups, lambda p: (p / 'manifest.json').exists(), '백업 폴더')
            resume = True
        else:
            out, resume = backups / common.timestamp(), False
        common.wait_steady(*EDL, '2세대 EDL(05c6:9008)')
        return g2_backup.run(out, resume)
    if cmd == 'build':
        complete = lambda p: (p / 'manifest.json').exists() and json.loads(
            (p / 'manifest.json').read_text(encoding='utf-8')).get('full_backup_complete')
        return g2_build.main(arg_path(rest[0]) if rest else latest(backups, complete, '완료된 백업 폴더'))
    if cmd in ('install', 'restore'):
        with_userdata = '--with-userdata' in rest
        rest = [a for a in rest if a != '--with-userdata']
        install = lambda p: not p.name.startswith('restore-') and (p / 'plan.json').exists()
        target = arg_path(rest[0]) if rest else latest(outs, install, '설치 폴더')
        if cmd == 'restore':
            print('== 백업에서 되돌릴 내용 꺼내기', flush=True)
            target = make_restore.main(target, with_userdata)
        plan = json.loads((target / 'plan.json').read_text(encoding='utf-8'))
        lines = [f'{"설치" if cmd == "install" else "되돌리기"}: 아래 영역을 기기에 씁니다. ({target.name})']
        for w in plan['writes']:
            what = w.get('partition') or w['erase']
            how = '0 으로 지움' if 'erase' in w else w['file']
            lines.append(f'  LUN{w["lun"]} {what:9s} {w["sectors"] * 4096 >> 20:5d} MiB  {how}')
        lines.append('  userdata 를 지우므로 기기의 앱·설정이 모두 지워집니다.')
        common.confirm(lines, yes)
        common.wait_steady(*EDL, '2세대 EDL(05c6:9008)')
        return g2_flash.main(target)


def main(argv):
    yes = '--yes' in argv
    args = [a for a in argv if a != '--yes']
    if not args or args[0] in ('-h', '--help', 'help'):
        print(f'TF 설치 도구 {VERSION}')
        print(__doc__)
        return 0
    cmd = args[0]
    if cmd == '--version':
        print(VERSION)
        return 0
    # 가상 환경으로 다시 띄우는 명령은 안쪽에서 한 번만 찍는다
    if cmd == 'setup' or in_venv():
        print(f'TF 설치 도구 {VERSION}', flush=True)
    if cmd == 'setup':
        if args[1:] not in ([], ['gen1']):
            raise SystemExit('사용법: python tf.py setup [gen1]')
        setup(gen1_only=args[1:] == ['gen1'])
        return 0
    if not in_venv():
        py = common.venv_python()
        if not py.exists():
            raise SystemExit('먼저 python tf.py setup 을 실행하세요.')
        return subprocess.run([str(py), '-I', str(Path(__file__).resolve()), *argv]).returncode
    if cmd == 'check':
        check()
    elif cmd == 'kiosk':
        kiosk(args[1:], yes)
    elif cmd == 'gen1' and len(args) > 1:
        gen1(args[1:], yes)
    elif cmd == 'gen2' and len(args) > 1:
        gen2(args[1:], yes)
    else:
        print(__doc__)
        return 1
    return 0


if __name__ == '__main__':
    if sys.flags.optimize:
        raise SystemExit('python -O 로 실행하지 마세요. 검증 일부가 assert 로 되어 있습니다.')
    if sys.version_info < (3, 9):
        raise SystemExit('Python 3.9 이상이 필요합니다.')
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding='utf-8', errors='replace')
    try:
        code = main(sys.argv[1:])
    except KeyboardInterrupt:
        code = 130
    except Exception:
        traceback.print_exc()
        code = 1
    except SystemExit as e:
        if isinstance(e.code, str):
            print(e.code, file=sys.stderr)
        code = e.code if isinstance(e.code, int) else 1
    sys.stdout.flush()
    sys.stderr.flush()
    # libusb 정리(libusb_exit)는 기기가 막 다시 연결되는 순간 멈출 수 있어(1.5세대 실기에서 rkdeveloptool 로 겪음),
    # 정리를 건너뛰고 끝낸다. 열어 둔 파일은 위에서 모두 닫혔다.
    os._exit(code)
