#!/usr/bin/env python3
"""2세대(PLF20WH) LineageOS 23.2 GAPPS 설치 이미지를 오프라인으로 만든다. 기기에는 연결하지 않는다.

    python tf.py gen2 build gen2/backups/<시각>

결과는 gen2/out/<시각>/ 에 남는다. GSI(약 1.3 GB)는 처음 한 번 내려받아 gen2/cache/gsi/ 에 둔다.
  super.img     LUN0 super 전체(5 GiB, raw). system_b = GAPPS GSI,
                vendor_b = 순정 + 세 파일 수정, odm_b·vendor_dlkm_b·system_dlkm_b = 순정
  vbmeta_b.img  순정 vbmeta_b 에서 flags 만 0 → 3 (AVB 검증·hashtree 끔, 서명은 그대로)
  smraw-0.img   순정 smraw 첫 4096 B 에 SYSDEBUGMODE=true(0x300)·APPDEBUGMODE=true(0x400)
  plan.json     파일별 LUN·시작 섹터·섹터 수·sha256. 기록 도구가 이 파일만 읽는다.

smraw 를 쓰는 이유: 이 기기 ABL(abl_a = abl_b, 빌드 날짜 May 9 2025)은 smraw 0x300 의
SYSDEBUGMODE=true 를 읽으면 IsUnlocked·IsUnlockCritical 을 참으로 돌려 기기를 잠금 해제 상태로
다룬다. 빌드 475 ABL 처럼 읽은 직후 false 로 덮어쓰는 코드는 이 ABL 에 없다(역어셈블로 확인).
그래서 ABL 해시를 고정해 두고, 다르면 멈춘다.

vendor 수정(공개 사례 gugu9999gu/toss-front-custom docs/lineage-second-device.md 와 같은 세 곳):
  etc/vintf/manifest/qfp-daemon.xml  응답하지 않는 AIDL 지문 HAL 선언 제거 (부팅 중 system_server 대기 해소)
  bin/init.qcom.usb.sh               초기 USB 조합 diag,adb,serial_cdev,acm_tty → adb
  build.prop                         vendor.usb.use_gadget_hal=1 → 0
파일 크기를 바꾸지 않고 이미지 안 데이터 블록만 고친다. vendor 는 shared_blocks(중복 블록 공유)
파일시스템이라, 고치는 블록이 다른 파일과 공유되지 않는지 먼저 확인한다.
"""
import hashlib
import json
import shutil
import struct
import time
import xml.etree.ElementTree as ET
from pathlib import Path

import common

HERE = Path(__file__).resolve().parent
SECTOR = 4096

GSI_7Z = HERE / 'cache/gsi/LineageOS-23.2-20260524-GAPPS-EXT4-GSI.7z'
GSI_URL = ('https://sourceforge.net/projects/misterztr-gsi/files/LineageOS/Android%2016/'
           'LineageOS-23.2-20260524-GAPPS-EXT4-GSI.7z/download')
GSI_7Z_MD5 = '8d5a503a0793c1498e23fde4528db62f'          # SourceForge RSS 공개값
GSI_IMG = HERE / 'cache/gsi/x/LineageOS-23.2-20260524-GAPPS-EXT4-GSI.img'
GSI_IMG_SHA256 = '321ff2fc3a498109bec94a38b515f3c709cc1534320c897cddb587f6aa4303d4'
ABL_SHA256 = 'c0c7df80786ce25c94d5c96ed37952e371f873c28eb61a2d490e62b0503c7edd'   # 분석한 ABL (A·B 같음)

SUPER_SIZE = 5 * 1024 ** 3
GROUP = 'qti_dynamic_partitions_b'
GROUP_MAX = 5364514816                                    # 순정 super 메타데이터 값
STOCK_PARTS = ('vendor_b', 'odm_b', 'vendor_dlkm_b', 'system_dlkm_b')

USB_OLD = b'diag,adb,serial_cdev,acm_tty'
VENDOR_EDITS = {
    'etc/vintf/manifest/qfp-daemon.xml': 'qfp',
    'bin/init.qcom.usb.sh': 'usb',
    'build.prop': 'prop',
}


def sha(path, length=None):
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


# 컨테이너 안에서 돈다. 고칠 블록과 내용이 같은 블록을 가진 다른 파일을 찾는다.
SHARED_CHECK = '''import hashlib, os, sys
want = {}
for line in open(sys.argv[1], encoding='utf-8'):
    h, rel, b = line.rstrip('\\n').split('\\t')
    want[h] = (rel, b)
tree, seen = sys.argv[2], set()
for root, _, files in os.walk(tree):
    for fn in files:
        p = os.path.join(root, fn)
        if os.path.islink(p):
            continue
        rel = os.path.relpath(p, tree)
        with open(p, 'rb') as f:
            while True:
                blk = f.read(4096)
                if not blk:
                    break
                hit = want.get(hashlib.sha256(blk.ljust(4096, b'\\0')).hexdigest())
                if hit and hit[0] != rel:
                    print('\\t'.join((hit[0], hit[1], rel)))
                    sys.exit(0)
                if hit:
                    seen.add(hit[0])
missing = sorted(set(r for r, _ in want.values()) - seen)
if missing:
    sys.exit('풀어낸 파일에서 고칠 파일을 찾지 못했습니다: ' + ', '.join(missing))
print('checked', len(want))
'''


def docker(mounts, cmd):
    return common.docker_run(mounts, ['sh', '-euc', cmd])


def table(backup):
    rows = {}
    for line in (backup / 'table.txt').read_text().splitlines():
        name, lun, start, count, digest = line.split()
        rows[name] = dict(lun=int(lun), start=int(start), count=int(count), sha=digest)
    return rows


def part(manifest, lun, name):
    e = next(e for e in manifest['luns'] if e['lun'] == lun)
    return next(p for p in e['partitions'] if p['name'] == name)


def checked_bin(backup, rows, name):
    """백업의 파티션 파일을 table.txt 해시와 대조한 뒤 내용을 돌려준다."""
    path = backup / name
    if sha(path) != rows[name]['sha']:
        raise RuntimeError(f'{name} 이 table.txt 해시와 다릅니다.')
    return path.read_bytes()


def read_lp_slot(f, base, slot):
    """super 의 LP 메타데이터 한 슬롯을 읽고 체크섬을 확인한다."""
    f.seek(base + 4096)
    geo = f.read(4096)
    magic, gsize = struct.unpack_from('<II', geo, 0)
    if magic != 0x616C4467:
        raise RuntimeError('super geometry 가 없습니다.')
    meta_max, slots = struct.unpack_from('<II', geo, 40)
    f.seek(base + 3 * 4096 + slot * meta_max)
    h = f.read(meta_max)
    magic, major, minor, hsize = struct.unpack_from('<IHHI', h, 0)
    if magic != 0x414C5030:
        raise RuntimeError(f'LP 메타데이터 슬롯 {slot} 이 없습니다.')
    hdr = bytearray(h[:hsize])
    want = bytes(hdr[12:44])
    hdr[12:44] = bytes(32)
    if hashlib.sha256(hdr).digest() != want:
        raise RuntimeError('LP 헤더 체크섬 불일치')
    tsize, = struct.unpack_from('<I', h, 44)
    tables = h[hsize:hsize + tsize]
    if hashlib.sha256(tables).digest() != h[48:80]:
        raise RuntimeError('LP 테이블 체크섬 불일치')
    desc = [struct.unpack_from('<III', h, 80 + 12 * i) for i in range(4)]

    def entries(i):
        off, n, es = desc[i]
        return [tables[off + k * es: off + (k + 1) * es] for k in range(n)]
    extents = [struct.unpack_from('<QIQI', e) for e in entries(1)]
    parts = {}
    for e in entries(0):
        name = e[:36].split(b'\0')[0].decode()
        _, first, count, _ = struct.unpack_from('<IIII', e, 36)
        parts[name] = [extents[first + k] for k in range(count)]
    return dict(meta_max=meta_max, slots=slots, version=(major, minor), parts=parts)


def extract_stock(backup, manifest, work):
    sp = part(manifest, 0, 'super')
    base = sp['start'] * SECTOR
    out = {}
    with open(backup / 'lun0.raw', 'rb') as f:
        lp = read_lp_slot(f, base, 1)                       # 활성 슬롯 B 의 메타데이터
        if (lp['meta_max'], lp['slots']) != (65536, 3):
            raise RuntimeError(f'super 메타데이터 형식이 예상과 다릅니다: {lp["meta_max"]}, {lp["slots"]}')
        for name in STOCK_PARTS:
            dest = work / f'{name}.img'
            with open(dest, 'wb') as o:
                for nsec, ttype, tdata, _ in lp['parts'][name]:
                    if ttype != 0:
                        raise RuntimeError(f'{name}: 선형이 아닌 extent')
                    f.seek(base + tdata * 512)
                    left = nsec * 512
                    while left:
                        b = f.read(min(left, 64 << 20))
                        o.write(b)
                        left -= len(b)
            out[name] = dest
            print(f'  {name}: {dest.stat().st_size // 1024 // 1024} MiB', flush=True)
    return out


def edit_qfp(data):
    root = ET.fromstring(data)
    hals = [h for h in root.findall('hal') if h.findtext('name') == 'android.hardware.biometrics.fingerprint']
    if len(hals) != 1 or hals[0].get('format') != 'aidl':
        raise RuntimeError('qfp-daemon.xml 의 AIDL 지문 HAL 선언이 예상과 다릅니다.')
    start = data.index(b'<hal format="aidl">')
    end = data.index(b'</hal>', start) + len(b'</hal>')
    if b'biometrics.fingerprint' not in data[start:end]:
        raise RuntimeError('qfp-daemon.xml 블록 위치가 예상과 다릅니다.')
    new = data[:start] + bytes(c if c == 0x0a else 0x20 for c in data[start:end]) + data[end:]
    root = ET.fromstring(new)                              # 여전히 올바른 XML 인지
    if any(h.findtext('name') == 'android.hardware.biometrics.fingerprint' for h in root.findall('hal')):
        raise RuntimeError('지문 HAL 선언이 남았습니다.')
    return new


def edit_usb(data):
    lines = data.split(b'\n')
    hits = 0
    for i, line in enumerate(lines):
        for key in (b'setprop persist.sys.usb.config ', b'setprop persist.vendor.usb.config '):
            if line == key + USB_OLD:                         # 들여쓰기 없는 무조건 실행 줄만
                lines[i] = (key + b'adb').ljust(len(line), b' ')
                hits += 1
    if hits != 2:
        raise RuntimeError(f'init.qcom.usb.sh 에서 바꿀 줄이 2개가 아니라 {hits}개입니다.')
    return b'\n'.join(lines)


def edit_prop(data):
    old, new = b'\nvendor.usb.use_gadget_hal=1\n', b'\nvendor.usb.use_gadget_hal=0\n'
    if data.count(old) != 1:
        raise RuntimeError('build.prop 에 vendor.usb.use_gadget_hal=1 이 한 번 있어야 합니다.')
    return data.replace(old, new)


def check_shared(vendor, work, blocks):
    """shared_blocks: 고칠 블록과 같은 내용의 블록을 가진 다른 파일이 없어야 한다. vendor 는 work/vendor_b.img.
    파일을 컨테이너 안(/tmp)에 풀어 대조한다. Windows 폴더에 풀면 링크·대소문자만 다른 이름이 빠질 수 있다."""
    mounts = [(work, '/w', 'rw')]
    with open(vendor, 'rb') as img:
        want = {}
        for rel, bl in blocks.items():
            for b in bl:
                img.seek(b * SECTOR)
                want[hashlib.sha256(img.read(SECTOR)).hexdigest()] = (rel, b)
    with open(work / 'shared_want.txt', 'w', encoding='utf-8', newline='\n') as f:
        f.write(''.join(f'{h}\t{rel}\t{b}\n' for h, (rel, b) in want.items()))
    with open(work / 'shared_check.py', 'w', encoding='utf-8', newline='\n') as f:
        f.write(SHARED_CHECK)
    found = docker(mounts, 'mkdir /tmp/tree && debugfs -R "rdump / /tmp/tree" /w/vendor_b.img >/dev/null 2>&1 || true; '
                           'python3 /w/shared_check.py /w/shared_want.txt /tmp/tree').split('\n')
    (work / 'shared_want.txt').unlink()
    (work / 'shared_check.py').unlink()
    if found[0] != f'checked {len(want)}':
        rel, b, other = found[0].split('\t')
        raise RuntimeError(f'{rel} 의 블록 {b} 을 {other} 도 쓰고 있어 고칠 수 없습니다.')


def patch_vendor(vendor, work):
    mounts = [(work, '/w', 'rw')]
    info = docker(mounts, 'dumpe2fs -h /w/vendor_b.img 2>/dev/null')
    if 'Block size:               4096' not in info:
        raise RuntimeError('vendor 블록 크기가 4096 이 아닙니다.')
    blocks = {}
    for rel in VENDOR_EDITS:
        out = docker(mounts, f'debugfs -R "blocks /{rel}" /w/vendor_b.img 2>/dev/null')
        blocks[rel] = [int(x) for x in out.split()]

    check_shared(vendor, work, blocks)

    changed = 0
    with open(vendor, 'r+b') as img:
        for rel, kind in VENDOR_EDITS.items():
            bl = blocks[rel]
            size = int(docker(mounts, f'debugfs -R "stat /{rel}" /w/vendor_b.img 2>/dev/null | sed -n "s/.*Size: \\([0-9]*\\)$/\\1/p" | head -1'))
            if not 0 < size <= len(bl) * SECTOR:
                raise RuntimeError(f'{rel}: 크기를 읽지 못했습니다.')
            data = b''
            for b in bl:
                img.seek(b * SECTOR)
                data += img.read(SECTOR)
            data = data[:size]
            new = {'qfp': edit_qfp, 'usb': edit_usb, 'prop': edit_prop}[kind](data)
            assert len(new) == len(data)
            changed += sum(a != b for a, b in zip(data, new))
            for i, b in enumerate(bl):
                chunk = new[i * SECTOR:(i + 1) * SECTOR]
                if chunk:
                    img.seek(b * SECTOR)
                    img.write(chunk)
            print(f'  {rel}: {sum(a != b for a, b in zip(data, new))} 바이트 변경', flush=True)
    docker(mounts, 'e2fsck -fn /w/vendor_b.img >/dev/null')
    # 고친 내용을 파일시스템을 거쳐 다시 읽어 확인한다.
    for rel, kind in VENDOR_EDITS.items():
        got = docker(mounts, f'debugfs -R "cat /{rel}" /w/vendor_b.img 2>/dev/null')
        ok = {'qfp': 'biometrics.fingerprint' not in got,
              'usb': 'setprop persist.sys.usb.config adb ' in got,
              'prop': 'vendor.usb.use_gadget_hal=0' in got}[kind]
        if not ok:
            raise RuntimeError(f'{rel}: 고친 내용이 파일시스템에서 보이지 않습니다.')
    return changed


def build_super(work, images, out):
    total = 0
    args = ['lpmake', '--metadata-size', '65536', '--metadata-slots', '3', '--virtual-ab',
            '--super-name', 'super', '--device', f'super:{SUPER_SIZE}:524288:0',   # 순정과 같은 정렬
            '--group', f'{GROUP}:{GROUP_MAX}', '--output', '/out/super.img']
    for name, path in images.items():
        size = path.stat().st_size
        if size % SECTOR:
            raise RuntimeError(f'{name}: 크기가 4096 의 배수가 아닙니다.')
        total += size
        args += ['--partition', f'{name}:readonly:{size}:{GROUP}', '--image', f'{name}=/w/{path.name}']
    if total > GROUP_MAX - 64 * 1024 * 1024:
        raise RuntimeError(f'super 에 들어가지 않습니다: {total} > {GROUP_MAX}')
    print(f'  합계 {total / 2 ** 30:.2f} GiB / 그룹 한도 {GROUP_MAX / 2 ** 30:.2f} GiB', flush=True)
    mounts = [(work, '/w', 'ro'), (out, '/out', 'rw')]
    docker(mounts, ' '.join(args) + ' >/dev/null')
    if (out / 'super.img').stat().st_size != SUPER_SIZE:
        raise RuntimeError('super.img 크기가 5 GiB 가 아닙니다.')
    # 다시 풀어 각 파티션이 입력과 같은지 확인한다.
    chk = work / 'check'
    chk.mkdir()
    docker([(out, '/out', 'ro'), (work, '/w', 'rw')], 'lpunpack /out/super.img /w/check >/dev/null')
    for name, path in images.items():
        if sha(chk / f'{name}.img') != sha(path):
            raise RuntimeError(f'super.img 안의 {name} 이 입력과 다릅니다.')
    shutil.rmtree(chk)
    dump = docker([(out, '/out', 'ro')], 'lpdump /out/super.img')
    (out / 'lpdump.txt').write_text(dump)
    return total


def make_vbmeta(data):
    if data[:4] != b'AVB0':
        raise RuntimeError('vbmeta_b 가 AVB 이미지가 아닙니다.')
    flags, = struct.unpack_from('>I', data, 120)
    if flags != 0:
        raise RuntimeError(f'vbmeta_b flags 가 이미 {flags} 입니다.')
    new = bytearray(data)
    struct.pack_into('>I', new, 120, 3)
    return bytes(new)


def make_smraw(data):
    sector = bytearray(data[:SECTOR])
    for off, text in ((0x300, b'SYSDEBUGMODE=true'), (0x400, b'APPDEBUGMODE=true')):
        if any(sector[off:off + 0x40]):
            raise RuntimeError(f'smraw {off:#x} 필드가 비어 있지 않습니다.')
        sector[off:off + len(text)] = text
    return bytes(sector)


def main(backup):
    backup = Path(backup).resolve()
    manifest = json.loads((backup / 'manifest.json').read_text())
    if not manifest.get('full_backup_complete'):
        raise SystemExit('완료된 전체 백업이 아닙니다.')
    rows = table(backup)

    print('== 입력 확인', flush=True)
    for name in ('abl_a.4.bin', 'abl_b.4.bin'):
        if checked_bin(backup, rows, name) and rows[name]['sha'] != ABL_SHA256:
            raise SystemExit(f'{name} 이 분석한 ABL 과 다릅니다. smraw 경로가 맞는지 다시 분석해야 합니다.')
    common.docker_ready()
    if not GSI_IMG.exists() or sha(GSI_IMG) != GSI_IMG_SHA256:
        common.download(GSI_URL, GSI_7Z, md5=GSI_7Z_MD5)
        print('  GSI 압축 풀기 (몇 분 걸립니다)', flush=True)
        shutil.rmtree(GSI_IMG.parent, ignore_errors=True)
        GSI_IMG.parent.mkdir(parents=True)
        common.docker_run([(GSI_7Z.parent, '/c', 'ro'), (GSI_IMG.parent, '/x', 'rw')],
                          ['7zz', 'x', '-y', '-o/x', f'/c/{GSI_7Z.name}'])
        if sha(GSI_IMG) != GSI_IMG_SHA256:
            raise SystemExit('풀어낸 GSI 이미지 해시가 다릅니다.')
    print('  ABL·GSI 해시 일치', flush=True)

    out = HERE / 'out' / time.strftime('%Y%m%d-%H%M%S')
    work = out / 'work'
    work.mkdir(parents=True)

    print('== 순정 동적 파티션 꺼내기 (슬롯 B)', flush=True)
    stock = extract_stock(backup, manifest, work)

    print('== vendor 세 파일 수정', flush=True)
    changed = patch_vendor(stock['vendor_b'], work)

    print('== super 조립', flush=True)
    shutil.copyfile(GSI_IMG, work / 'system_b.img')
    images = {'system_b': work / 'system_b.img', **stock}
    used = build_super(work, images, out)

    print('== vbmeta_b·smraw', flush=True)
    (out / 'vbmeta_b.img').write_bytes(make_vbmeta(checked_bin(backup, rows, 'vbmeta_b.4.bin')))
    (out / 'smraw-0.img').write_bytes(make_smraw(checked_bin(backup, rows, 'smraw.0.bin')))

    plan = []
    for fname, lun, pname in (('smraw-0.img', 0, 'smraw'), ('vbmeta_b.img', 4, 'vbmeta_b'), ('super.img', 0, 'super')):
        p = part(manifest, lun, pname)
        size = (out / fname).stat().st_size
        if size % SECTOR or size // SECTOR > p['sectors']:
            raise RuntimeError(f'{fname} 이 {pname} 파티션보다 큽니다.')
        if pname != 'smraw' and size // SECTOR != p['sectors']:
            raise RuntimeError(f'{fname} 크기가 {pname} 파티션과 다릅니다.')
        plan.append(dict(file=fname, partition=pname, lun=lun, start=p['start'], sectors=size // SECTOR,
                         sha256=sha(out / fname),
                         stock_sha256=sha(backup / f'{pname}.{lun}.bin', size) if (backup / f'{pname}.{lun}.bin').exists() else None))
    for pname in ('metadata', 'userdata'):
        p = part(manifest, 0, pname)
        plan.append(dict(erase=pname, lun=0, start=p['start'], sectors=min(p['sectors'], 16384)))
    (out / 'plan.json').write_text(json.dumps(dict(
        model='PLF20WH', backup=str(backup), gsi=GSI_IMG.name, gsi_sha256=GSI_IMG_SHA256,
        abl_sha256=ABL_SHA256, vendor_bytes_changed=changed, super_used=used, writes=plan), indent=2) + '\n')
    shutil.rmtree(work)
    print(f'완료: {out}')
    return out
