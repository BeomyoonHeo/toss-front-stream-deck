#!/usr/bin/env python3
"""2세대(PLF20WH, Qualcomm) UFS 전체 백업. 기기 저장소에는 아무것도 쓰지 않는다.

    python tf.py gen2 backup                      # 6개 LUN 전체를 읽어 저장 + 검증
    python tf.py gen2 backup --resume <백업 폴더>  # USB 가 끊겨 멈춘 백업을 EDL 재진입 뒤 이어서 읽기

기기는 EDL(05c6:9008)로 연결돼 있어야 한다. 이 스크립트가 같은 프로세스 안에서 Sahara 로
cache/firehose.elf 를 기기 RAM 에 올린 뒤 바로 읽는다. (edl.py 가 끝나면 기기가 USB 에서 사라진
사례가 있어, 적재와 읽기를 한 프로세스에서 끊지 않고 한다.)
Firehose 가 올라간 뒤에는 전송 계층에서 read / configure / nop / getstorageinfo 외의 모든 명령을
막아 쓰기 명령이 나가지 않도록 한다.

검증(독립적):
  - 각 LUN 의 주 GPT 와 백업 GPT 를 둘 다 읽어 헤더 CRC·엔트리 CRC·상호 일치를 확인한다.
  - super·userdata 를 뺀(≤256 MiB) 모든 파티션을 전체 LUN 과 별개로 다시 읽어
    전체 LUN 덤프의 같은 구간과 바이트 단위로 같은지 확인한다.
  - table.txt 에 "이름 LUN 시작섹터 섹터수 SHA-256" 을 남긴다(해시는 10진 섹터 = 4096 B).
기기 시리얼은 로컬 manifest.json 에만 기록하고 화면에는 출력하지 않는다.
"""
import hashlib
import json
import logging
import os
import re
import shutil
import struct
import sys
import time
import uuid
import xml.etree.ElementTree as ET
import zlib
from pathlib import Path

SECTOR = 4096
CHUNK = 64 * 1024 * 1024          # 한 번의 read 명령으로 요청할 최대 바이트
REREAD_MAX = 256 * 1024 * 1024    # 독립 재검증 대상 파티션의 최대 크기 (super·userdata 제외)
VERIFY_NAMES = {'boot_b', 'vbmeta_b', 'abl_a', 'abl_b', 'misc'}  # 설치 경로가 꼭 쓰는 영역
FIREHOSE_SHA256 = '5f37d7a49275728f4d58c8b972e1e273efad9178e6c49e20cac49114a0b7a217'  # tf.py setup 과 같은 값


def sha_file(path):
    with Path(path).open('rb') as f:
        return sha_stream(f, Path(path).stat().st_size)


def parse_table(path):
    rows = []
    for line in Path(path).read_text().splitlines():
        name, lun, start, count, digest = line.split()
        rows.append((name, int(lun), int(start), int(count), digest))
    return rows


# --------------------------------------------------------------------------- #
# --verify: 기기 없이 저장된 파일만으로 다시 확인한다.
# --------------------------------------------------------------------------- #
def verify(out):
    rows = parse_table(out / 'table.txt')
    luns = {}
    for name, lun, start, count, digest in rows:
        p = out / name
        assert p.stat().st_size == count * SECTOR, f'{name}: 크기가 table 과 다름'
        assert sha_file(p) == digest, f'{name}: SHA 가 table 과 다름'
        m = re.fullmatch(r'lun(\d+)\.raw', name)
        if m:
            luns[int(m.group(1))] = (p, count)
        print('VERIFIED', name, flush=True)
    # 독립 재읽기 파일을 다시 전체 LUN 과 대조한다.
    for name, lun, start, count, digest in rows:
        if re.fullmatch(r'lun\d+\.raw', name) or name.endswith('.gpt'):
            continue
        p, lun_sectors = luns[lun]
        with p.open('rb') as f:
            f.seek(start * SECTOR)
            if sha_stream(f, count * SECTOR) != digest:
                raise SystemExit(f'{name}: 전체 LUN{lun} 의 같은 구간과 다릅니다')
    assert len(luns) == 6, f'전체 LUN 이 6개가 아닙니다: {sorted(luns)}'
    print('ALL_BACKUP_FILES_VERIFIED', flush=True)


def sha_stream(f, length):
    h = hashlib.sha256()
    sha_into(h, f, length)
    return h.hexdigest()


# --------------------------------------------------------------------------- #
# 기기에서 읽기
# --------------------------------------------------------------------------- #
def connect(out, writes=None):
    """EDL 기기에 Firehose 를 올리고(이미 올라가 있으면 그대로 쓰고) 붙는다. 그 뒤로는 읽기 외 명령을 막는다.

    writes: flash.py 만 넘긴다. [(lun, 시작 섹터, 섹터 수), ...] 범위 안의 program 명령과
    그 명령이 선언한 만큼의 데이터만 추가로 허용한다. erase·patch·power 등은 계속 막는다.
    """
    here = Path(__file__).resolve().parent
    sys.path.insert(0, str(here / 'tools/src/edl'))
    from edl.Library.usblib import UsbClass
    from edl.Library.sahara import sahara
    from edl.Library.firehose import firehose
    from edl.Library.xmlparser import xmlparser

    loader = here / 'cache/firehose.elf'
    if sha_file(loader) != FIREHOSE_SHA256:
        raise RuntimeError(f'Firehose 해시가 다릅니다: {loader}')

    import common
    cdc = UsbClass(portconfig=[[0x05c6, 0x9008, -1]], loglevel=logging.INFO)
    cdc.backend = common.usb_backend()  # edl 은 macOS 에서 libusb 를 직접 못 찾고, Windows 는 UsbDk 를 먼저 찾는다
    try:
        connected = cdc.connect()
    except (NotImplementedError, OSError) as e:          # usb.core.USBError 는 OSError 다
        raise RuntimeError(f'EDL 기기를 열지 못했습니다: {e}\n{common.ZADIG_HINT}')
    if not connected:
        raise RuntimeError('EDL 기기를 찾지 못했습니다 (05c6:9008).')
    product = cdc.device.product or ''
    m = re.search(r'SN:([0-9A-Fa-f]{8})', product)
    if not m:
        raise RuntimeError('USB product 에서 칩 시리얼(SN:)을 읽지 못했습니다.')
    chip = m.group(1).lower()

    # Sahara: edl.py 와 같은 순서(hello → 정보 조회 → hello → 프로그래머 전송)로 RAM 에만 올린다.
    sh = sahara(cdc, loglevel=logging.INFO)
    sh.programmer = str(loader)
    cdc.timeout = 100
    mode, resp = sh.connect()
    if mode == 'sahara' and resp and 'mode' in resp and resp['mode'] != sh.sahara_mode.SAHARA_MODE_MEMORY_DEBUG:
        cdc.timeout = None
        if not sh.cmd_info():
            raise RuntimeError('Sahara 정보 조회에 실패했습니다.')
        mode, resp = sh.connect()
        if mode == 'sahara':
            mode = sh.upload_loader()
        if mode != 'firehose':
            raise RuntimeError(f'Firehose 적재에 실패했습니다 (mode={mode!r}).')
        print('Firehose 적재 완료', flush=True)
    elif mode == 'firehose':
        print('이미 올라가 있는 Firehose 를 씁니다.', flush=True)
    else:
        raise RuntimeError(f'기기가 예상하지 못한 상태입니다 (mode={mode!r}). '
                           '전원을 모두 뺐다가 EDL 로 다시 들어가세요.')

    original_write = cdc.write
    pending = [0]                       # 허용된 program 명령 뒤에 아직 보내도 되는 데이터 바이트

    def guarded_write(data):
        data = data.encode() if isinstance(data, str) else bytes(data)
        if pending[0]:
            if len(data) > pending[0]:
                raise RuntimeError('program 이 선언한 것보다 많은 데이터를 보내려 했습니다.')
            pending[0] -= len(data)
            return original_write(data)
        if not data:                    # 데이터 끝 표시(빈 패킷)
            return original_write(data)
        root = ET.fromstring(data)
        cmd = root[0] if root.tag == 'data' and len(root) == 1 else None
        if cmd is not None and cmd.tag in {'configure', 'nop', 'read', 'getstorageinfo'}:
            return original_write(data)
        if cmd is not None and cmd.tag == 'program' and writes:
            lun = int(cmd.get('physical_partition_number'))
            start = int(cmd.get('start_sector'))
            count = int(cmd.get('num_partition_sectors'))
            if int(cmd.get('SECTOR_SIZE_IN_BYTES')) == SECTOR and count > 0 and any(
                    lun == w_lun and w_start <= start and start + count <= w_start + w_count
                    for w_lun, w_start, w_count in writes):
                pending[0] = count * SECTOR
                return original_write(data)
        raise RuntimeError('허용되지 않은 명령이 차단됐습니다: ' + data[:160].decode('latin1'))

    cdc.write = guarded_write

    cfg = firehose.cfg()
    cfg.MemoryName = 'ufs'
    cfg.SkipWrite = 0
    cfg.SECTOR_SIZE_IN_BYTES = SECTOR
    fh = firehose(cdc, xmlparser(), cfg, logging.INFO, '', int(chip, 16), False,
                  list(range(6)), {'--memory': 'ufs', '--lun': None})
    fh.connect()
    if not fh.configure(0) or cfg.MemoryName.lower() != 'ufs' or cfg.SECTOR_SIZE_IN_BYTES != SECTOR:
        raise RuntimeError('Firehose 구성에 실패했습니다.')
    cdc.timeout = 10000
    return cdc, fh, chip


def read_to(cdc, fh, lun, sector, count, sink):
    cmd = (f'<?xml version="1.0"?><data><read SECTOR_SIZE_IN_BYTES="{SECTOR}" '
           f'physical_partition_number="{lun}" start_sector="{sector}" '
           f'num_partition_sectors="{count}"/></data>')
    resp = fh.xmlsend(cmd)
    if not resp[0] or resp[1].get('value') != 'ACK':
        raise RuntimeError(f'read 거부됨: {resp!r}')
    left = count * SECTOR
    empty = 0
    while left:
        data = bytes(cdc.EP_IN.read(min(1048576, left), timeout=10000))
        if not data:
            empty += 1
            if empty > 32:
                raise RuntimeError('USB 빈 패킷이 반복됩니다.')
            continue
        empty = 0
        if len(data) > left:
            raise RuntimeError(f'read 길이 이상: {len(data)} > {left}')
        sink(data)
        left -= len(data)
    done = fh.xml.getresponse(fh.wait_for_data())
    if done.get('value') != 'ACK':
        raise RuntimeError(f'read 완료 ACK 없음: {done!r}')


def read_bytes(cdc, fh, lun, sector, count):
    buf = bytearray()
    read_to(cdc, fh, lun, sector, count, buf.extend)
    return bytes(buf)


def read_range(cdc, fh, lun, start, sectors, dest):
    """start 섹터부터 sectors 만큼 dest 로 읽으며 SHA 를 계산한다.

    dest 가 이미 있으면(앞 실행이 USB 끊김으로 멈춘 경우) 마지막으로 끝까지 받은 CHUNK 경계까지만 남기고,
    그 마지막 CHUNK 를 기기에서 다시 읽어 파일과 같으면 이어서 읽고, 다르면 그 파일을 처음부터 다시 읽는다.
    """
    dest = Path(dest)
    total = sectors * SECTOR
    have = 0
    existed = dest.exists()
    if existed:
        have = min(dest.stat().st_size // CHUNK * CHUNK, total)
        with dest.open('r+b') as f:
            f.truncate(have)
        if have:
            n = min(CHUNK, have)
            again = read_bytes(cdc, fh, lun, start + (have - n) // SECTOR, n // SECTOR)
            with dest.open('rb') as f:
                f.seek(have - n)
                same = f.read(n) == again
            if same:
                print(f'  {dest.name}: {have // 1024 ** 2} MiB 부터 이어 읽기 (직전 64 MiB 재대조 일치)', flush=True)
            else:
                # 기기 확인(칩 시리얼·GPT)은 이미 통과했다. 그 사이 기기가 고쳐 쓴 영역일 수 있으니 이 파일만 처음부터 다시 읽는다.
                print(f'  {dest.name}: 직전 64 MiB 가 지금 기기와 달라 이 파일을 처음부터 다시 읽습니다.', flush=True)
                with dest.open('r+b') as f:
                    f.truncate(0)
                have = 0
    h = hashlib.sha256()
    with dest.open('ab' if existed else 'xb') as f:
        with dest.open('rb') as prev:
            sha_into(h, prev, have)
        def sink(data):
            f.write(data)
            h.update(data)
        done = have // SECTOR
        while done < sectors:
            n = min(CHUNK // SECTOR, sectors - done)
            read_to(cdc, fh, lun, start + done, n, sink)
            done += n
            f.flush()
            os.fsync(f.fileno())
            if total >= 1024 ** 3 and (done * SECTOR) % 1024 ** 3 == 0:
                print(f'  {dest.name}: {done * SECTOR // 1024 ** 3}/{total / 1024 ** 3:.1f} GiB', flush=True)
        assert f.tell() == total, '크기 불일치'
    return h.hexdigest()


def sha_into(h, f, length):
    while length:
        b = f.read(min(8 * 1024 * 1024, length))
        assert b
        h.update(b)
        length -= len(b)


def parse_gpt(data, expected_lba):
    hdr = data[:SECTOR]
    (sig, _rev, size, crc, _r, cur, other, first, last, guid,
     table_lba, n, esize, ecrc) = struct.unpack_from('<8sIIIIQQQQ16sQIII', hdr)
    if sig != b'EFI PART' or cur != expected_lba or not 92 <= size <= SECTOR:
        raise RuntimeError('GPT 헤더가 올바르지 않음')
    check = bytearray(hdr[:size])
    check[16:20] = bytes(4)
    if zlib.crc32(check) != crc:
        raise RuntimeError('GPT 헤더 CRC 불일치')
    return dict(current=cur, other=other, first=first, last=last,
                guid=str(uuid.UUID(bytes_le=guid)), table_lba=table_lba,
                count=n, esize=esize, ecrc=ecrc)


def read_gpt(cdc, fh, lun):
    head = read_bytes(cdc, fh, lun, 0, 32)
    g = parse_gpt(head[SECTOR:], 1)
    if g['count'] > 4096 or g['esize'] < 128:
        raise RuntimeError('GPT 엔트리 수/크기가 이상함')
    tbytes = g['count'] * g['esize']
    entries = read_bytes(cdc, fh, lun, g['table_lba'], (tbytes + SECTOR - 1) // SECTOR)[:tbytes]
    if zlib.crc32(entries) != g['ecrc']:
        raise RuntimeError('주 GPT 엔트리 CRC 불일치')
    end = g['other']
    gb = parse_gpt(read_bytes(cdc, fh, lun, end, 1), end)
    eb = read_bytes(cdc, fh, lun, gb['table_lba'], (tbytes + SECTOR - 1) // SECTOR)[:tbytes]
    if eb != entries or gb['other'] != 1 or gb['guid'] != g['guid'] or zlib.crc32(eb) != gb['ecrc']:
        raise RuntimeError('주 GPT 와 백업 GPT 가 다름')
    parts = []
    for i in range(g['count']):
        raw = entries[i * g['esize']:(i + 1) * g['esize']]
        if raw[:16] == bytes(16):
            continue
        start, plast, attrs = struct.unpack_from('<QQQ', raw, 32)
        name = raw[56:128].decode('utf-16le').split('\0')[0]
        if not g['first'] <= start <= plast <= g['last']:
            raise RuntimeError(f'파티션이 GPT 범위 밖: {name}')
        parts.append(dict(name=name, start=start, sectors=plast - start + 1, attrs=hex(attrs)))
    return end + 1, parts


def backup(out, resume=False):
    """resume=True 면 같은 폴더의 manifest·table 을 이어받아 끝나지 않은 파일만 읽는다."""
    cdc, fh, chip = connect(out)
    table = out / 'table.txt'
    try:
        luns = []
        for lun in range(6):
            sectors, parts = read_gpt(cdc, fh, lun)
            luns.append(dict(lun=lun, sectors=sectors, partitions=parts))
            print(f'GPT LUN{lun}: {sectors} 섹터, 파티션 {len(parts)}개', flush=True)

        if resume:
            manifest = json.loads((out / 'manifest.json').read_text())
            if manifest['chip_serial'] != chip:
                raise RuntimeError('이 폴더는 다른 기기의 백업입니다. 이어서 쓸 수 없습니다.')
            if manifest['luns'] != luns:
                raise RuntimeError('GPT 가 이 폴더를 만들 때와 다릅니다. 이어서 쓸 수 없습니다.')
            done = {row[0] for row in parse_table(table)} if table.exists() else set()
            print(f'이어서 백업: 끝난 파일 {len(done)}개', flush=True)
        else:
            assert not table.exists()
            manifest = dict(model='PLF20WH', chip_serial=chip, storage_writes=False,
                            sector_size=SECTOR, luns=luns, time=time.time())
            try:
                manifest['storage_info'] = fh.cmd_getstorageinfo()
            except Exception as e:                      # 정보 조회 실패는 백업을 막지 않는다
                manifest['storage_info_error'] = str(e)
            write_manifest(out, manifest)
            done = set()
        lun_sectors = {e['lun']: e['sectors'] for e in luns}

        need = sum(lun_sectors.values()) * SECTOR - sum(
            (out / f'lun{lun}.raw').stat().st_size for lun in range(6) if (out / f'lun{lun}.raw').exists())
        if shutil.disk_usage(out).free < need + 2 * 1024 ** 3:
            raise RuntimeError('디스크 여유 공간이 부족합니다.')

        def dump_lun(lun):
            name = f'lun{lun}.raw'
            print(f'{time.strftime("%H:%M:%S")} {name} 읽기 '
                  f'({lun_sectors[lun] * SECTOR // 1024 // 1024} MiB)', flush=True)
            # 앞 진입에서 받은 앞부분을 이어 읽었다면 이번 진입에서 다 읽은 것이 아니다.
            resumed = (out / name).exists() and (out / name).stat().st_size >= CHUNK
            digest = read_range(cdc, fh, lun, 0, lun_sectors[lun], out / name)
            append_table(table, (name, lun, 0, lun_sectors[lun], digest))
            if not resumed:
                dumped_now.add(lun)

        # 작은 LUN 먼저, userdata 가 든 LUN0 을 마지막에.
        dumped_now = set()
        for lun in (1, 2, 3, 5, 4, 0):
            if f'lun{lun}.raw' not in done:
                dump_lun(lun)

        # 독립 재읽기: 작은 파티션을 전체 LUN 과 별개로 다시 읽어 대조한다.
        # LUN 덤프가 앞 실행(앞선 EDL 진입)에서 만들어졌으면, 그 사이 부트 펌웨어가 고쳐 쓴 파티션
        # (예: uefivarstore)이 다를 수 있다. 그때는 그 LUN 을 이번 실행에서 다시 덤프하고 다시 대조한다.
        # 이번 실행에서 덤프한 LUN 과도 다르면 읽기 문제로 보고 멈춘다.
        print(f'{time.strftime("%H:%M:%S")} 파티션 독립 재읽기', flush=True)
        verified = {n.rsplit('.', 2)[0] for n in done if n.endswith('.bin')}
        for entry in luns:
            lun = entry['lun']
            pending =[p for p in entry['partitions'] if p['sectors'] * SECTOR <= REREAD_MAX]
            i = 0
            while i < len(pending):
                part = pending[i]
                fname = f'{part["name"]}.{lun}.bin'
                i += 1
                if fname in done:
                    continue
                (out / fname).unlink(missing_ok=True)      # 대조를 통과하지 못한 이전 재읽기는 버린다
                digest = read_range(cdc, fh, lun, part['start'], part['sectors'], out / fname)
                with (out / f'lun{lun}.raw').open('rb') as f:
                    f.seek(part['start'] * SECTOR)
                    old = f.read(part['sectors'] * SECTOR)
                if hashlib.sha256(old).hexdigest() != digest:
                    new = (out / fname).read_bytes()
                    changed = sum(old[k:k + SECTOR] != new[k:k + SECTOR] for k in range(0, len(old), SECTOR))
                    if lun in dumped_now:
                        raise RuntimeError(f'{part["name"]}: 이번 실행에서 읽은 LUN{lun} 과도 다릅니다 ({changed} 섹터). 읽기 문제로 보고 멈춥니다.')
                    print(f'  {part["name"]}: 앞 진입 때 덤프한 LUN{lun} 과 {changed} 섹터 다름. '
                          f'그 사이 기기에서 바뀐 것으로 보고 LUN{lun} 을 다시 읽습니다.', flush=True)
                    manifest.setdefault('refreshed_luns', []).append(
                        dict(lun=lun, partition=part['name'], changed_sectors=changed, time=time.time()))
                    write_manifest(out, manifest)
                    keep = [r for r in parse_table(table) if r[1] != lun]
                    table.write_text(''.join('%s %d %d %d %s\n' % r for r in keep))
                    done -= {n for n in done if n == f'lun{lun}.raw' or n.endswith(f'.{lun}.bin')}
                    (out / f'lun{lun}.raw').unlink()
                    dump_lun(lun)
                    i = 0                                   # 이 LUN 의 재읽기를 처음부터 다시
                    continue
                append_table(table, (fname, lun, part['start'], part['sectors'], digest))
                verified.add(part['name'])
        missing = VERIFY_NAMES - verified
        if missing:
            raise RuntimeError('설치에 필요한 파티션을 찾지 못했습니다: ' + ', '.join(sorted(missing)))

        manifest['full_backup_complete'] = True
        manifest['independent_reread_ok'] = True
        write_manifest(out, manifest)
        (out / 'error.json').unlink(missing_ok=True)
        print('FULL_BACKUP_COMPLETE', flush=True)
    except BaseException as e:
        (out / 'error.json').write_text(json.dumps(dict(type=type(e).__name__, message=str(e))) + '\n')
        raise
    finally:
        cdc.close()


def write_manifest(out, manifest):
    tmp = out / 'manifest.json.tmp'
    tmp.write_text(json.dumps(manifest, indent=2) + '\n')
    tmp.replace(out / 'manifest.json')


def append_table(table, row):
    with Path(table).open('a') as f:
        f.write('%s %d %d %d %s\n' % row)


def run(out, resume=False):
    """tf.py gen2 backup 이 부른다. 백업 → 저장된 파일로 다시 검증 → 폴더 안내문."""
    if resume:
        if not (out / 'manifest.json').exists():
            raise SystemExit(f'이어서 쓸 백업 폴더가 아닙니다: {out}')
    else:
        out.parent.mkdir(parents=True, exist_ok=True)
        out.mkdir(mode=0o700, exist_ok=False)
    backup(out, resume=resume)
    print('== 저장된 파일로 다시 검증', flush=True)
    verify(out)
    write_readme(out)


def write_readme(out):
    """어느 기기의 백업인지, 되돌리는 방법을 남긴다. 시리얼은 파일에만 쓰고 화면에는 출력하지 않는다."""
    m = json.loads((out / 'manifest.json').read_text())
    (out / 'README.md').write_text(f"""# 토스 프론트 2세대(PLF20WH) 순정 UFS 백업

- 모델: {m['model']}
- 기기 칩 시리얼: {m['chip_serial']}
- 백업 시각: {out.name}
- 섹터 크기: {m['sector_size']} B, LUN 6개

이 백업은 위 칩 시리얼의 기기 한 대에만 쓴다. 다른 2세대 기기에 쓰지 않는다
(시리얼·보정값 같은 기기 고유 데이터가 들어 있다). 같은 이유로 공유·업로드하지 않는다.

## 들어 있는 것

- table.txt: 영역마다 "이름 LUN 시작섹터 섹터수 SHA-256" (10진수, 1섹터 = {m['sector_size']} B).
- lunN.raw: LUN N 전체를 그대로 읽은 것 (N = 0~5). userdata·super 포함.
- <이름>.N.bin: 그 파티션을 전체 LUN 과 별개로 다시 읽어 대조한 사본(≤256 MiB 파티션).
- manifest.json: GPT 파티션 표와 저장장치 정보. error.json 이 있으면 백업이 중간에 실패한 것.

## 되돌리는 방법

설치 때 쓴 범위(super·vbmeta_b·smraw 첫 섹터·metadata·userdata 앞부분)를 이 백업에서 꺼내 다시 쓴다.
칩 시리얼·GPT 가 이 백업과 같을 때만 쓰고, 16 MiB 마다 다시 읽어 대조한다.
가짜 기기로만 시험했고 실기에서 되돌려 본 적은 아직 없다.

    python tf.py gen2 restore gen2/out/<설치 시각>                   userdata 는 앞 64 MiB 만 지움
    python tf.py gen2 restore gen2/out/<설치 시각> --with-userdata   userdata 전체도 되돌림(오래 걸림)
""", encoding='utf-8')
