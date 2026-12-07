"""builder 명령들이 같이 쓰는 것: 경로, 해시, 내려받기, USB, Docker, 확인 질문. Windows·macOS 공용."""
import hashlib
import os
import shutil
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

HERE = Path(__file__).resolve().parent                    # builder/
TOOLS = HERE / 'tools'
VENV = TOOLS / 'venv'
WINDOWS = sys.platform == 'win32'

DOCKER_IMAGE = 'toss-front-builder'
DOCKERFILE = 'FROM alpine:3.22\nRUN apk add --no-cache android-tools e2fsprogs e2fsprogs-extra xz openssl 7zip\n'

ZADIG_HINT = ('Windows 라면 Zadig 로 이 기기에 WinUSB 드라이버를 설치했는지 확인하세요 '
              '(docs/install.md 의 "USB 드라이버 설치").')


def venv_python():
    return VENV / ('Scripts/python.exe' if WINDOWS else 'bin/python')


def sha256_file(path, length=None):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        left = length
        while left is None or left:
            b = f.read(8 << 20 if left is None else min(8 << 20, left))
            if not b:
                break
            h.update(b)
            if left is not None:
                left -= len(b)
    return h.hexdigest()


def md5_file(path):
    h = hashlib.md5()
    with open(path, 'rb') as f:
        for b in iter(lambda: f.read(8 << 20), b''):
            h.update(b)
    return h.hexdigest()


def _matches(path, sha256, md5):
    return (sha256 is None or sha256_file(path) == sha256) and (md5 is None or md5_file(path) == md5)


def download(url, dest, sha256=None, md5=None):
    """url 을 dest 로 받는다. 이미 있고 해시가 맞으면 건너뛴다. 해시가 다르면 지우고 멈춘다."""
    dest = Path(dest)
    if dest.exists() and _matches(dest, sha256, md5):
        return dest
    dest.parent.mkdir(parents=True, exist_ok=True)
    part = dest.with_name(dest.name + '.part')
    # SourceForge 는 브라우저가 아닌 클라이언트에만 파일을 바로 준다.
    req = urllib.request.Request(url, headers={'User-Agent': 'Wget/1.21.4'})
    print(f'  내려받는 중: {dest.name}', flush=True)
    with urllib.request.urlopen(req, timeout=60) as r, open(part, 'wb') as f:
        total = int(r.headers.get('Content-Length') or 0)
        done, shown = 0, time.time()
        for b in iter(lambda: r.read(1 << 20), b''):
            f.write(b)
            done += len(b)
            if time.time() - shown > 10:
                print(f'    {done >> 20} MiB' + (f' / {total >> 20} MiB' if total else ''), flush=True)
                shown = time.time()
    if not _matches(part, sha256, md5):
        part.unlink()
        raise SystemExit(f'{dest.name} 의 해시가 고정한 값과 다릅니다. 내려받은 파일을 지웠습니다: {url}')
    os.replace(part, dest)
    return dest


def usb_backend():
    """pip 의 libusb-package 에 든 libusb 를 쓴다. (Homebrew·시스템 libusb 를 따로 깔지 않아도 된다)"""
    import libusb_package
    backend = libusb_package.get_libusb1_backend()
    if backend is None:
        raise SystemExit('libusb 를 불러오지 못했습니다. python tf.py setup 을 다시 실행하세요.')
    return backend


def usb_find(vid, pid=None):
    import usb.core
    kw = dict(idVendor=vid) if pid is None else dict(idVendor=vid, idProduct=pid)
    return list(usb.core.find(find_all=True, backend=usb_backend(), **kw))


def wait_steady(vid, pid, label, seconds=30, limit=180):
    """기기가 seconds 초 동안 끊기지 않고 USB 에 붙어 있을 때까지 기다린다.
    2세대는 버튼으로 EDL 에 들어간 직후 15~22초에 USB 를 저절로 끊었다 다시 붙는 일이 있었다."""
    def ids():
        return [(d.bus, d.address) for d in usb_find(vid, pid)]

    found = ids()
    if not found:
        raise SystemExit(f'{label} 기기가 없습니다. docs/install.md 의 "기기 연결" 을 보세요.')
    if len(found) > 1:
        raise SystemExit(f'{label} 기기가 여러 대 연결돼 있습니다. 한 대만 연결하세요.')
    print(f'== 기기가 {seconds}초 동안 USB 에 그대로 있는지 확인 (버튼은 놓아 두세요)', flush=True)
    current, steady, start = found, 0, time.time()
    while steady < seconds * 2:
        time.sleep(0.5)
        now = ids()
        if now == current and len(now) == 1:
            steady += 1
            continue
        if now != current:
            print(f'  {time.strftime("%H:%M:%S")} USB 연결이 바뀌었습니다'
                  f'({"다시 연결" if now else "끊김"}). 처음부터 다시 셉니다.', flush=True)
        current, steady = now, 0
        if time.time() - start > limit:
            raise SystemExit('3분 안에 안정되지 않았습니다. 버튼을 놓은 채 다시 연결해 주세요.')


def docker_ready():
    if not shutil.which('docker'):
        raise SystemExit('Docker 가 없습니다. Docker Desktop 을 설치하고 실행한 뒤 다시 시도하세요.')
    if subprocess.run(['docker', 'version', '--format', '{{.Server.Version}}'], capture_output=True).returncode:
        raise SystemExit('Docker 가 실행 중이 아닙니다. Docker Desktop 을 켠 뒤 다시 시도하세요.')
    print('  Docker 이미지 준비 (처음 한 번은 몇 분 걸립니다)', flush=True)
    subprocess.run(['docker', 'build', '-q', '-t', DOCKER_IMAGE, '-'], input=DOCKERFILE, text=True,
                   check=True, stdout=subprocess.DEVNULL)


def docker_run(mounts, command, env=None, capture=True):
    """mounts: [(호스트 경로, 컨테이너 경로, 'ro'|'rw')]. command: 컨테이너 안에서 실행할 인자 목록."""
    args = ['docker', 'run', '--rm']
    for host, ctr, mode in mounts:
        args += ['-v', f'{Path(host).resolve()}:{ctr}:{mode}']
    for key, value in (env or {}).items():
        args += ['-e', f'{key}={value}']
    r = subprocess.run(args + [DOCKER_IMAGE] + command, capture_output=capture, text=True,
                       encoding='utf-8', errors='replace')
    if r.returncode:
        detail = (r.stderr or '')[-2000:] if capture else ''
        raise RuntimeError(f'컨테이너 명령 실패({r.returncode}): {" ".join(command)[:100]}\n{detail}')
    return r.stdout


def adb_path():
    bundled = TOOLS / 'platform-tools' / ('adb.exe' if WINDOWS else 'adb')
    if bundled.exists():
        return str(bundled)
    found = shutil.which('adb')
    if found:
        return found
    raise SystemExit('adb 가 없습니다. 먼저 python tf.py setup 을 실행하세요.')


def confirm(lines, yes):
    """되돌리기 어려운 작업 전에 무엇을 하는지 보여 주고 yes 를 입력받는다."""
    print()
    for line in lines:
        print(line)
    if yes:
        print('(--yes 로 확인을 건너뜁니다)')
        return
    if input('계속하려면 yes 를 입력하세요: ').strip().lower() != 'yes':
        raise SystemExit('취소했습니다. 기기에는 아무것도 쓰지 않았습니다.')


def timestamp():
    return time.strftime('%Y%m%d-%H%M%S')
