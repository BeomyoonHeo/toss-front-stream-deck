"""1·1.5세대(PLF00WH·PLF02WH, RK3399) 순정 백업, LineageOS 18.1 이미지 만들기, 설치, 되돌리기.

    python tf.py gen1 backup
    python tf.py gen1 build   backups/<시각>
    python tf.py gen1 install backups/<시각>
    python tf.py gen1 restore backups/<시각> [--erase-userdata]

기기는 MaskROM(또는 Loader 모드)으로 연결돼 있어야 한다. MaskROM 이면 로더를 기기 RAM 에 먼저 올린다.
"""
import hashlib
import os
import platform
import shutil
import subprocess
import sys
import time
from contextlib import closing
from pathlib import Path

import common
import rockusb
from common import HERE, sha256_file

RKBIN = HERE / 'tools/src/rkbin/bin/rk33'
BACKUPS = HERE / 'backups'
OUT = HERE / 'out'
CACHE = HERE / 'cache'
SECTOR = rockusb.SECTOR
PARTS = ('uboot', 'vbmeta', 'boot', 'super')

# 공개 799 빌더(kei9327/toss-front-lineageos-builder, 799 브랜치)가 실기에서 쓴 것과 같은 GSI.
GSI = 'lineage-18.1-20240121-UNOFFICIAL-arm64_bvS.img.xz'
GSI_URL = f'https://sourceforge.net/projects/andyyan-gsi/files/lineage-18.x/{GSI}/download'
GSI_SHA = 'ee126763ee3a03518d829c9ae08204a535342c062936b3124bd0e93e623ff941'
# 공개 가이드(gist luftaquila/f15c2db7…, 4절)가 PLF00WH 빌드 673 순정 백업에서 꺼낸 원본 U-Boot.
UBOOT = 'uboot-673-signed.img'
UBOOT_URL = ('https://gist.githubusercontent.com/luftaquila/f15c2db7a4a81bde3f6d7ba9b983d71c/raw/'
             f'2c108d5e389ac922c474a178f95e1f9ea367062e/{UBOOT}')
UBOOT_SHA = '73002a889406dcb9876d1b978dbd76fcb9fd7cdf32a3b6810a06f4b9b1280555'


# --------------------------------------------------------------------------- #
# 연결 진단
# --------------------------------------------------------------------------- #
def windows_usb_connections():
    script = r"""
    $devices = Get-PnpDevice -PresentOnly -InstanceId 'USB\VID_2207&PID_330C\*' -ErrorAction Stop
    foreach ($device in $devices) {
        $properties = Get-PnpDeviceProperty -InstanceId $device.InstanceId `
            -KeyName DEVPKEY_Device_Service, DEVPKEY_Device_LocationPaths -ErrorAction Stop
        $service = ($properties | Where-Object KeyName -eq 'DEVPKEY_Device_Service').Data
        $paths = ($properties | Where-Object KeyName -eq 'DEVPKEY_Device_LocationPaths').Data
        $path = $paths | Where-Object { $_ -like 'PCIROOT*' } | Select-Object -First 1
        Write-Output "$service`t$path"
    }
    """
    result = subprocess.run(['powershell.exe', '-NoProfile', '-NonInteractive', '-Command', script],
                            check=True, capture_output=True, text=True, errors='replace', timeout=10)
    connections = []
    for line in result.stdout.splitlines():
        service, _, path = line.partition('\t')
        connections.append((service, path))
    return connections


def diagnose(probe_loader=False, yes=False):
    import libusb_package
    import usb
    import usb.core
    import usb.util

    print(f'{platform.system()} {platform.release()}, Python {platform.python_version()}, '
          f'PyUSB {usb.__version__}, libusb-package {libusb_package.__version__}', flush=True)
    found = rockusb.find(common.usb_backend())
    if len(found) != 1:
        raise SystemExit(f'현재 인식된 Rockchip 2207:330C 는 {len(found)}대입니다. 한 대만 연결하세요.')
    item = found[0]
    dev = item.dev
    port = '.'.join(map(str, dev.port_numbers or ())) or '미확인'
    print(f'2207:330C {item.describe()}, USB 버스 {dev.bus}, 포트 {port}, '
          f'USB 0x{dev.bcdUSB:04x}, 기기 버전 0x{dev.bcdDevice:04x}', flush=True)
    connections = []
    if common.WINDOWS:
        try:
            connections = windows_usb_connections()
        except (OSError, subprocess.SubprocessError):
            pass
        if not connections:
            print('Windows 드라이버 서비스 및 연결 경로: 미확인', flush=True)
        for service, path in connections:
            print(f'Windows 드라이버 서비스: {service or "미확인"}', flush=True)
            print(f'Windows USB 연결 경로: {path or "미확인"}', flush=True)

    # 로더와 무관한 표준 요청으로 USB 제어 전송 경로를 먼저 확인한다.
    # MaskROM 은 GET_CONFIGURATION·GET_STATUS 에 답하지 않고 굳어서 그 뒤 로더 전송이 실패한다(Mac 실기). 보내지 않는다.
    probes = [('GET_DESCRIPTOR', 6, 0x0100, 18)]
    control_ok = False
    try:
        for label, request, value, length in probes:
            try:
                result = dev.ctrl_transfer(0x80, request, value, 0, length, timeout=2000)
            except (usb.core.USBError, NotImplementedError) as exc:
                code = getattr(exc, 'backend_error_code', None)
                print(f'{label}: 실패 ({exc}, libusb {code if code is not None else "코드 없음"})', flush=True)
                continue
            ok = len(result) == length
            print(f'{label}: {"정상" if ok else "응답 길이 오류"} ({len(result)}/{length} 바이트)', flush=True)
            control_ok |= ok
    finally:
        usb.util.dispose_resources(dev)

    try:
        for (_, name, _, _, digest), (_, payload, _) in zip(rockusb.LOADER, rockusb.loader_payloads(RKBIN)):
            print(f'{name}: {len(payload)} 바이트, RAM 전송 데이터 SHA-256 {digest}', flush=True)
    except FileNotFoundError:
        raise SystemExit('로더 파일이 없습니다. python tf.py setup gen1 을 실행하세요.') from None

    if not control_ok and any(service.casefold() == 'rockusb' for service, _ in connections):
        raise SystemExit('현재 포트는 Rockusb 서비스로 동작하고 있습니다. 이 연결에 WinUSB 를 적용한 뒤 다시 확인하세요.')
    if probe_loader:
        rk, info, _serial = connect(yes)
        with closing(rk):
            print(f'로더 연결 및 저장장치 정보 읽기 정상: {info["sectors"]} 섹터', flush=True)
    elif not control_ok:
        raise SystemExit('USB 표준 제어 요청을 완료하지 못했습니다.')


# --------------------------------------------------------------------------- #
# 기기 연결
# --------------------------------------------------------------------------- #
def connect(yes):
    """로더가 뜬 기기를 연다. MaskROM 이면 로더를 RAM 에 올린다(eMMC 에는 쓰지 않는다)."""
    import usb.core
    import usb.util
    backend = common.usb_backend()
    found = rockusb.find(backend)
    if not found:
        raise SystemExit('1·1.5세대 기기(Rockchip 2207:330c)가 없습니다. docs/install.md 의 "MaskROM 으로 연결" 을 보세요.')
    if len(found) > 1:
        raise SystemExit('Rockchip 기기가 여러 대 연결돼 있습니다. 한 대만 연결하세요.')
    dev = found[0]
    if not dev.ready:
        print('== MaskROM 기기를 찾았습니다. 로더를 기기 RAM 에 올립니다 (eMMC 에는 쓰지 않습니다).', flush=True)
        if not yes:
            input('쇼트를 뗐으면 Enter 를 누르세요. (쇼트가 걸린 채 올리면 저장장치 크기가 0 으로 읽힙니다) ')
        payloads = rockusb.loader_payloads(RKBIN)
        try:
            rockusb.download_boot(dev.dev, payloads)
        except rockusb.RockusbError as e:
            cause = e.__cause__
            driver_error = isinstance(cause, NotImplementedError) or getattr(cause, 'backend_error_code', None) in (-3, -12)
            hint = '\n' + common.ZADIG_HINT if common.WINDOWS and driver_error else ''
            raise SystemExit(f'로더를 올리지 못했습니다: {e}\n'
                             f'전원선과 micro-USB 를 모두 뽑고 5초 뒤 MaskROM 으로 다시 연결하세요.{hint}') from e
        finally:
            usb.util.dispose_resources(dev.dev)
        # 로더가 뜨면서 USB 가 끊겼다가 이름(USB-MSC)이 바뀌어 다시 붙는다.
        for _ in range(40):
            time.sleep(0.5)
            ready = [d for d in rockusb.find(backend) if d.ready]
            if ready:
                dev = ready[0]
                break
        else:
            raise SystemExit('로더가 뜨지 않았습니다. 전원을 다시 넣고 MaskROM 부터 다시 하세요. ' + common.ZADIG_HINT)
        print('  로더 올라감', flush=True)
    try:
        rk = rockusb.Rockusb(dev.dev)
        info = rk.flash_info()
    except (usb.core.USBError, NotImplementedError) as e:
        raise SystemExit(f'기기를 열지 못했습니다: {e}\n{common.ZADIG_HINT}')
    if info['sectors'] == 0:
        raise SystemExit('저장장치 크기가 0 으로 읽힙니다. 쇼트를 뗀 뒤 전원을 다시 넣고 MaskROM 부터 다시 하세요.')
    try:
        serial = dev.dev.serial_number or ''
    except Exception:
        serial = ''
    return rk, info, serial


def read_table(backup):
    rows = {}
    for line in (backup / 'table.txt').read_text(encoding='utf-8').splitlines():
        name, start, count, digest = line.split()
        rows[name] = (int(start), int(count), digest)
    return rows


def is_complete_backup(folder):
    if folder.name.endswith('.partial') or not (folder / 'table.txt').is_file():
        return False
    ppt = folder / 'ppt.txt'
    if not ppt.exists():
        # 예전 수동 백업에서 build 에 필요한 이미지만 가져온 형식도 있다.
        return True
    try:
        parts = rockusb.parse_ppt(ppt.read_text(encoding='utf-8'))
        rows = read_table(folder)
        if not parts or parts[-1][2] != 'userdata' or len(rows) != len(parts):
            return False
        bounds = [(0, '_head')] + [(start, name) for _, start, name in parts]
        for (start, name), (end, _) in zip(bounds, bounds[1:]):
            count = end - start
            if count <= 0 or name not in rows or rows[name][:2] != (start, count):
                return False
            if (folder / f'{name}.img').stat().st_size != count * SECTOR:
                return False
    except (OSError, ValueError):
        return False
    return True


def read_hash(rk, start, count):
    h = hashlib.sha256()
    rk.read(start, count, sink=h.update)
    return h.hexdigest()


# --------------------------------------------------------------------------- #
# backup
# --------------------------------------------------------------------------- #
def backup(yes):
    """순정 펌웨어를 영역별로 두 번 읽어 같을 때만 저장한다. 기기에는 아무것도 쓰지 않는다.
    _head 는 첫 파티션 앞(GPT + 부트로더 + 시리얼·MAC 저장 영역), userdata 는 건너뛴다."""
    rk, info, serial = connect(yes)
    out = BACKUPS / common.timestamp()
    pending = out.with_suffix('.partial')
    with closing(rk):
        if out.exists():
            raise SystemExit(f'이미 백업 폴더가 있습니다: {out}')
        pending.mkdir(parents=True)
        print(f'  저장 중: {pending}', flush=True)
        save_backup(rk, info, serial, pending, out.name)
    pending.rename(out)
    print(f'{time.strftime("%H:%M:%S")} 완료: {out}')


def save_backup(rk, info, serial, out, backup_name):
    cap = rk.capability()
    (out / 'rcb.txt').write_text(rockusb.capability_text(cap), encoding='utf-8')
    # Read LBA 가 꺼진 로더는 32 MiB 이후를 0xCC 로 채워서 "성공"으로 돌려준다.
    if not cap[0] & 8:
        raise SystemExit(f'이 로더는 Read LBA 가 꺼져 있어 백업할 수 없습니다. {out / "rcb.txt"} 를 확인하세요.')
    chip = ' '.join(f'{b:X}' for b in rk.chip_info())
    (out / 'device.txt').write_text(f'serial: {serial or "읽지 못함"}\nChip Info: {chip}\n'
                                    + rockusb.flash_text(info), encoding='utf-8')

    parts = rockusb.read_gpt(rk)
    (out / 'ppt.txt').write_text(rockusb.ppt_text(parts), encoding='utf-8')
    names = ['_head'] + [name for _, _, name in parts]
    starts = [0] + [start for _, start, _ in parts]
    if len(names) < 2 or names[-1] != 'userdata':
        raise SystemExit(f'파티션 표가 예상과 다릅니다 (마지막이 userdata 가 아님). {out / "ppt.txt"} 를 확인하세요.')

    for i in range(len(names) - 1):
        name, start, count = names[i], starts[i], starts[i + 1] - starts[i]
        print(f'{time.strftime("%H:%M:%S")} {name}: LBA {start}, {count} 섹터 ({count // 2048} MiB)', flush=True)
        h = hashlib.sha256()
        image = out / f'{name}.img'
        with image.open('wb') as f:
            def sink(data, f=f):
                f.write(data)
                h.update(data)
            rk.read(start, count, sink=sink)
        digest = h.hexdigest()
        if read_hash(rk, start, count) != digest:
            raise SystemExit('  두 번 읽은 내용이 다릅니다. 케이블·포트를 바꿔 다시 실행하세요.')
        if image.stat().st_size != count * SECTOR or sha256_file(image) != digest:
            raise SystemExit(f'저장한 {image.name} 의 크기 또는 SHA-256 이 읽은 내용과 다릅니다: {out}')
        with image.open('rb') as f:
            f.seek(-4096, os.SEEK_END)
            if set(f.read()) == {0xCC}:
                raise SystemExit('  끝부분이 전부 0xCC 입니다. 로더가 읽기를 막은 것으로 보여 멈춥니다.')
        with open(out / 'table.txt', 'a', encoding='utf-8') as t:
            t.write(f'{name} {start} {count} {digest}\n')

    (out / 'README.md').write_text(f"""# 토스 프론트 순정 펌웨어 백업

- 기기 시리얼: {serial or '읽지 못함'}
- 백업 시각: {backup_name}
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

    python tf.py gen1 restore backups/{backup_name}                    userdata 는 그대로
    python tf.py gen1 restore backups/{backup_name} --erase-userdata   userdata 도 초기화

userdata 는 백업에 없다. 다른 OS 를 쓰던 기기를 순정으로 되돌리면 공장 초기화가 필요할 수 있다.
""", encoding='utf-8')


# --------------------------------------------------------------------------- #
# build
# --------------------------------------------------------------------------- #
# 컨테이너(Linux) 안에서 실행한다. 순정 super 를 풀어 system 을 GSI 로, vendor 의 fstab 한 파일을 바꿔 다시 묶는다.
ASSEMBLE = r'''group=rockchip_dynamic_partitions

echo "== 순정 super 풀기"
lpunpack /in/super.img /w/stock >/dev/null
prop="$(debugfs -R 'cat /build.prop' /w/stock/vendor.img 2>/dev/null)"
if ! echo "$prop" | grep -q '^ro.product.vendor.device=TOSS_Front$' ||
  ! echo "$prop" | grep -q '^ro.vendor.build.fingerprint=SUNMI/p681x/p681x:11/'; then
  echo "순정 vendor 가 예상한 기기(SUNMI p681x, Android 11)가 아닙니다."
  exit 1
fi
echo "$prop" | grep '^ro.vendor.build.fingerprint='

echo "== system: LineageOS GSI"
xz -dc "/cache/$GSI" >/w/gsi.img
simg2img /w/gsi.img /w/system.img
rm /w/gsi.img
# 이미지 뒤에는 검증용 해시 트리가 붙어 있는데, 그것까지 넣으면 super 한도를 넘는다.
# 파일시스템 부분만 남긴다. (공개 빌더의 system 도 해시 트리가 없는 상태다)
blocks="$(dumpe2fs -h /w/system.img 2>/dev/null | awk '/^Block count:/ {print $3}')"
bsize="$(dumpe2fs -h /w/system.img 2>/dev/null | awk '/^Block size:/ {print $3}')"
truncate -s $((blocks * bsize)) /w/system.img
e2fsck -fn /w/system.img >/dev/null

echo "== vendor: fstab 교체"
cp /w/stock/vendor.img /w/vendor.img
cat >/w/vendor.cmds <<'CMDS'
cd /etc
rm fstab.rk30board
write /patches/fstab.rk30board fstab.rk30board
sif fstab.rk30board mode 0100644
sif fstab.rk30board uid 0
sif fstab.rk30board gid 0
ea_set fstab.rk30board security.selinux u:object_r:vendor_configs_file:s0
CMDS
debugfs -w -f /w/vendor.cmds /w/vendor.img >/dev/null 2>&1
debugfs -R 'dump /etc/fstab.rk30board /w/fstab.check' /w/vendor.img >/dev/null 2>&1
cmp /w/fstab.check /patches/fstab.rk30board
debugfs -R 'stat /etc/fstab.rk30board' /w/vendor.img 2>/dev/null | grep -q 'u:object_r:vendor_configs_file:s0'
e2fsck -fy /w/vendor.img >/dev/null || [ $? -le 2 ]
e2fsck -fn /w/vendor.img >/dev/null

echo "== super 조립"
size() { stat -c %s "$1"; }
lpmake --metadata-size 65536 --super-name super --metadata-slots 2 \
  --device super:2147483648 --group "$group:2143289344" \
  --partition "system:readonly:$(size /w/system.img):$group" --image system=/w/system.img \
  --partition "vendor:readonly:$(size /w/vendor.img):$group" --image vendor=/w/vendor.img \
  --partition "odm:readonly:$(size /w/stock/odm.img):$group" --image odm=/w/stock/odm.img \
  --output /out/super.img
[ "$(size /out/super.img)" -eq 2147483648 ]

echo "== boot: ramdisk fstab 교체"
mkdir /w/boot
python3 /tools/patch_boot.py /in/boot.img /patches/fstab.rk30board /out/boot.img /w/boot

echo "== vbmeta: 검증 끔 (flags=2)"
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:4096 -out /w/vbmeta-key.pem 2>/dev/null
avbtool make_vbmeta_image --output /out/vbmeta.img --algorithm SHA256_RSA4096 \
  --key /w/vbmeta-key.pem --flags 2 --rollback_index 0 --padding_size 1048576
openssl pkey -in /w/vbmeta-key.pem -pubout -out /out/vbmeta-public.pem
rm /w/vbmeta-key.pem
avbtool verify_image --image /out/vbmeta.img --key /out/vbmeta-public.pem >/dev/null
avbtool info_image --image /out/vbmeta.img | grep -q '^Flags: *2$'
[ "$(stat -c %s /out/vbmeta.img)" -eq 1048576 ]

echo "== 결과를 다시 풀어 입력과 비교"
lpunpack /out/super.img /w/check >/dev/null
sum() { sha256sum "$1" | cut -d' ' -f1; }
{
  echo "super.img $(size /out/super.img) $(sum /out/super.img)"
  for p in system vendor odm; do
    src=/w/$p.img
    [ -f "$src" ] || src=/w/stock/$p.img
    cmp "$src" "/w/check/$p.img"
    e2fsck -fn "/w/check/$p.img" >/dev/null
    echo "  $p $(size "$src") $(sum "$src")"
  done
  echo "stock_vendor $(sum /w/stock/vendor.img)"
  echo "stock_odm $(sum /w/stock/odm.img)"
  echo "fstab $(sum /patches/fstab.rk30board)"
  echo "gsi $GSI"
  apk info -v 2>/dev/null | grep -E '^(android-tools|e2fsprogs)-[0-9]' | sed 's/^/tool /'
} >/out/manifest.txt
'''


def build(backup):
    """순정 백업으로 LineageOS 18.1 을 올릴 이미지 네 개를 out/ 에 만든다. 기기에는 연결하지 않는다.

    순정 빌드 799 기준이다. 799 U-Boot 는 고친 boot 를 거부하고 토스 화면으로 돌아가서(공개 가이드 기록),
    공개된 799 빌더와 같은 조합을 쓴다. Google 앱은 넣지 않는다.
      super:  system 은 LineageOS 18.1 GSI, vendor 는 /etc/fstab.rk30board 한 파일만 교체, odm 은 순정
      boot:   순정에서 ramdisk 의 fstab.rk30board 한 파일만 교체
      vbmeta: 검증을 끈(flags=2) 빈 vbmeta. 빌드마다 새 키로 서명하고 개인키는 버린다
      uboot:  제조사 서명이 그대로인 빌드 673 U-Boot. 이 기기의 초기 로더 키로 서명을 확인한 뒤 쓴다
    다른 영역(초기 로더, trust, security, GPT 등)은 그대로 둔다."""
    backup = Path(backup).resolve()
    rows = read_table(backup)
    print('== 입력 확인', flush=True)
    for name in PARTS:
        if name not in rows or sha256_file(backup / f'{name}.img') != rows[name][2]:
            raise SystemExit(f'백업의 {name}.img 가 table.txt 의 해시와 다릅니다: {backup}')
    common.download(GSI_URL, CACHE / GSI, sha256=GSI_SHA)
    common.download(UBOOT_URL, CACHE / UBOOT, sha256=UBOOT_SHA)
    subprocess.run([sys.executable, '-I', str(HERE / 'verify_uboot.py'), str(backup), str(CACHE / UBOOT)], check=True)

    common.docker_ready()
    work = HERE / 'work'
    shutil.rmtree(work, ignore_errors=True)
    shutil.rmtree(OUT, ignore_errors=True)
    work.mkdir()
    OUT.mkdir()
    with open(work / 'assemble.sh', 'w', encoding='utf-8', newline='\n') as f:
        f.write(ASSEMBLE)
    common.docker_run([(backup, '/in', 'ro'), (CACHE, '/cache', 'ro'), (HERE / 'patches', '/patches', 'ro'),
                       (HERE / 'patch_boot.py', '/tools/patch_boot.py', 'ro'), (work, '/w', 'rw'), (OUT, '/out', 'rw')],
                      ['sh', '-eu', '/w/assemble.sh'], env={'GSI': GSI}, capture=False)
    shutil.rmtree(work)
    shutil.copyfile(CACHE / UBOOT, OUT / 'uboot.img')

    # 쓰기 계획: 파티션, 시작 섹터, 섹터 수, 파일 SHA-256. 파일은 파티션 크기와 정확히 같아야 한다.
    plan = []
    for name in PARTS:
        start, count, _ = rows[name]
        if (OUT / f'{name}.img').stat().st_size != count * SECTOR:
            raise SystemExit(f'{name}.img 크기가 파티션({count} 섹터)과 다릅니다')
        plan.append(f'{name} {start} {count} {sha256_file(OUT / f"{name}.img")}\n')
    (OUT / 'plan.txt').write_text(''.join(plan), encoding='utf-8')
    with open(OUT / 'manifest.txt', 'a', encoding='utf-8') as f:
        f.write(f'stock_super {rows["super"][2]}\nuboot {UBOOT} {UBOOT_SHA}\nbackup {backup.name}\n')
    print()
    print((OUT / 'manifest.txt').read_text(encoding='utf-8'), end='')
    print('== 쓰기 계획 (파티션 시작섹터 섹터수 SHA-256)')
    print(''.join(plan), end='')
    print(f'\n완료: {OUT}')


# --------------------------------------------------------------------------- #
# install / restore
# --------------------------------------------------------------------------- #
def write_checked(rk, name, start, count, chunks, want):
    """chunks 를 start 부터 쓰고, 같은 영역을 다시 읽어 SHA-256 이 want 와 같은지 본다."""
    print(f'{time.strftime("%H:%M:%S")} {name}: LBA {start} 부터 {count} 섹터 ({count // 2048} MiB) 쓰는 중', flush=True)
    pos = 0
    for data in chunks:
        rk.write(start + pos // SECTOR, data)
        pos += len(data)
        if pos % (256 << 20) == 0 and pos < count * SECTOR:
            print(f'  {pos >> 20}/{count * SECTOR >> 20} MiB', flush=True)
    if pos != count * SECTOR:
        raise SystemExit(f'  {name}: 쓴 크기가 계획과 다릅니다. 여기서 멈춥니다.')
    if read_hash(rk, start, count) != want:
        raise SystemExit(f'  {name}: 다시 읽은 내용이 다릅니다. 여기서 멈춥니다.')
    print(f'  {name}: 다시 읽어 일치', flush=True)


def file_chunks(path, size=4 << 20):
    with open(path, 'rb') as f:
        yield from iter(lambda: f.read(size), b'')


def flash(mode, backup, erase, yes):
    """install: out/ 의 uboot·vbmeta·boot·super 를 쓰고 userdata 를 초기화한다.
    restore: 백업의 순정 uboot·vbmeta·boot·super 로 되돌린다(erase 면 userdata 도 초기화).
    연결된 기기의 시리얼과 파티션 표가 백업과 같을 때만 쓴다. 초기 로더(_head), security, trust,
    misc, GPT 는 쓰지 않는다."""
    backup = Path(backup).resolve()
    rows = read_table(backup)
    # 중간에 끊기면 새것과 순정이 섞인 상태가 남는다. 799 U-Boot 는 고친 boot 를 거부하므로,
    # 섞인 상태에서는 부트로더가 673 쪽이 되도록 install 은 uboot 를 먼저, restore 는 마지막에 쓴다.
    if mode == 'install':
        manifest = (OUT / 'manifest.txt').read_text(encoding='utf-8') if (OUT / 'manifest.txt').exists() else ''
        if f'\nbackup {backup.name}\n' not in '\n' + manifest:
            raise SystemExit(f'out/ 이 이 백업으로 만든 것이 아닙니다. 먼저 python tf.py gen1 build backups/{backup.name} 를 실행하세요.')
        plan = {}
        for line in (OUT / 'plan.txt').read_text(encoding='utf-8').splitlines():
            name, start, count, digest = line.split()
            plan[name] = (int(start), int(count), digest)
        images, order, erase = OUT, PARTS, True
    else:
        plan = {name: rows[name] for name in PARTS}
        images, order = backup, tuple(reversed(PARTS))

    # 기기에 붙기 전에 파일부터 확인한다: 네 영역이 모두 있고, 위치·크기가 백업과 같고, 해시가 계획과 같아야 한다.
    if sorted(plan) != sorted(PARTS):
        raise SystemExit('계획에 uboot·vbmeta·boot·super 외의 항목이 있거나 빠진 것이 있습니다.')
    print('== 파일 확인', flush=True)
    for name, (start, count, want) in plan.items():
        if rows[name][:2] != (start, count):
            raise SystemExit(f'{name} 의 위치가 백업과 다릅니다.')
        path = images / f'{name}.img'
        if path.stat().st_size != count * SECTOR or sha256_file(path) != want:
            raise SystemExit(f'{name}.img 의 크기나 해시가 계획과 다릅니다.')

    rk, _info, serial = connect(yes)
    expected = ''
    for line in (backup / 'device.txt').read_text(encoding='utf-8').splitlines():
        if line.startswith('serial: '):
            expected = line[len('serial: '):]
    if not serial or serial != expected:
        raise SystemExit('연결된 기기가 이 백업의 기기가 아닙니다. 아무것도 쓰지 않았습니다.')
    gpt = rockusb.read_gpt(rk)
    if gpt != rockusb.parse_ppt((backup / 'ppt.txt').read_text(encoding='utf-8')):
        raise SystemExit('기기의 파티션 표가 백업과 다릅니다. 아무것도 쓰지 않았습니다.')
    print('  기기 시리얼·파티션 표가 백업과 같습니다.', flush=True)

    lines = [f'{"설치" if mode == "install" else "되돌리기"}: 아래 영역을 기기에 씁니다.']
    lines += [f'  {name:7s} {plan[name][1] * SECTOR >> 20:5d} MiB  ({images.name}/{name}.img)' for name in order]
    if erase:
        lines.append('  userdata 앞 129 MiB 를 0 으로 지웁니다 (기기의 앱·설정이 모두 지워집니다).')
    common.confirm(lines, yes)

    for name in order:
        start, count, want = plan[name]
        write_checked(rk, name, start, count, file_chunks(images / f'{name}.img'), want)

    # Android 11 은 /data 의 첫 슈퍼블록이 깨지면 백업 슈퍼블록(블록 크기 1K/2K/4K 별로 8 MiB, 32 MiB,
    # 128 MiB 위치)을 찾아 fsck 로 옛 파일시스템을 되살린다(fs_mgr.cpp read_ext4_superblock). 그래서 앞 129 MiB 를
    # 0 으로 쓴다. 그러면 마운트가 실패하고, 앞 4 KiB 가 0 이므로 fstab 의 formattable 에 따라 새로 포맷한다.
    if erase:
        start = next(s for _, s, n in gpt if n == 'userdata')
        zero = bytes(1 << 20)
        h = hashlib.sha256()
        for _ in range(129):
            h.update(zero)
        write_checked(rk, 'userdata', start, 129 * 2048, (zero for _ in range(129)), h.hexdigest())

    print(f'{time.strftime("%H:%M:%S")} 완료. 기기를 다시 시작합니다.', flush=True)
    rk.reset()
