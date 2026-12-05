#!/usr/bin/env python3
"""build.py 가 만든 2세대 설치 이미지를 EDL 로 기록한다. 기기에 쓰는 유일한 도구다.

    python tf.py gen2 install gen2/out/<시각>      (되돌리기는 python tf.py gen2 restore)

plan.json 에 적힌 범위에만 쓴다(전송 계층에서 그 밖의 program·erase·patch·power 를 막는다).
순서: 기기 확인 → super(5 GiB) → vbmeta_b → smraw 첫 섹터 → metadata·userdata 앞 64 MiB 를 0 으로.
모든 쓰기는 16 MiB 단위로 쓰고 곧바로 다시 읽어 같은지 확인한다. USB 가 끊기면 EDL 로 다시
들어간 뒤 같은 명령을 다시 실행하면, 이미 같은 내용인 구간은 건너뛰고 이어서 쓴다.

쓰기 전에 확인하는 것:
  - 칩 시리얼이 백업과 같다(다른 기기에 쓰지 않는다).
  - LUN0·LUN4 의 GPT 가 백업과 같다.
  - vbmeta_b·smraw 첫 섹터가 plan 의 쓰기 전 값(stock_sha256)이거나 이미 목표 값이다. 그 밖이면 멈춘다.
되돌리기: make_restore.py 로 백업에서 같은 범위를 꺼낸 폴더를 만든 뒤 이 도구로 쓴다.
"""
import hashlib
import json
import sys
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import backup as bk                                       # noqa: E402  (connect·read_bytes·read_gpt 재사용)

SECTOR = bk.SECTOR
STEP = 16 * 1024 * 1024 // SECTOR                         # 한 번에 쓰고 다시 읽는 섹터 수 (16 MiB)


def sha(b):
    return hashlib.sha256(b).hexdigest()


def load(out):
    plan = json.loads((out / 'plan.json').read_text())
    backup = Path(plan['backup'])
    manifest = json.loads((backup / 'manifest.json').read_text())
    for w in plan['writes']:
        if 'file' in w:
            path = out / w['file']
            if path.stat().st_size != w['sectors'] * SECTOR or bk.sha_file(path) != w['sha256']:
                raise SystemExit(f'{w["file"]} 이 plan.json 과 다릅니다.')
    return plan, manifest


def program(cdc, fh, lun, start, data):
    """program 명령 하나로 data 를 쓴다. (edl 01f84bf9 의 cmd_program_buffer 는 데이터 대신 명령 XML
    문자열을 보내는 버그가 있어 쓰지 않는다. 파일용 cmd_program 과 같은 순서로 직접 보낸다.)"""
    n = len(data) // SECTOR
    assert n * SECTOR == len(data) and n > 0
    cmd = (f'<?xml version="1.0" ?><data>\n<program SECTOR_SIZE_IN_BYTES="{SECTOR}" '
           f'num_partition_sectors="{n}" physical_partition_number="{lun}" start_sector="{start}" />\n</data>')
    resp = fh.xmlsend(cmd)
    if not resp[0] or resp[1].get('value') != 'ACK':
        raise RuntimeError(f'program 거부됨 (LUN{lun} 섹터 {start}): {resp[1]!r}')
    step = fh.cfg.MaxPayloadSizeToTargetInBytes
    if step <= 0 or step % SECTOR:
        raise RuntimeError(f'MaxPayloadSizeToTargetInBytes 가 이상합니다: {step}')
    for pos in range(0, len(data), step):
        cdc.write(data[pos:pos + step])
        cdc.write(b'')
    done = fh.xml.getresponse(fh.wait_for_data())
    if done.get('value') != 'ACK':
        raise RuntimeError(f'program 완료 ACK 없음 (LUN{lun} 섹터 {start}): {done!r}')


def write_verified(cdc, fh, lun, start, total, chunk, label):
    """chunk(오프셋 섹터, 섹터 수) 가 돌려주는 내용을 STEP 단위로 쓰고 다시 읽어 대조한다.
    이미 같은 구간은 건너뛴다. (super 5 GiB 를 한 번에 메모리에 올리지 않는다)"""
    done = skipped = 0
    t0 = time.time()
    while done < total:
        n = min(STEP, total - done)
        want = chunk(done, n)
        assert len(want) == n * SECTOR
        if bk.read_bytes(cdc, fh, lun, start + done, n) == want:
            skipped += n
        else:
            program(cdc, fh, lun, start + done, want)
            if bk.read_bytes(cdc, fh, lun, start + done, n) != want:
                raise RuntimeError(f'{label}: 쓴 뒤 다시 읽은 내용이 다릅니다 (섹터 {start + done})')
        done += n
        if total >= STEP * 16 and done % (STEP * 16) == 0:
            print(f'  {label}: {done * SECTOR >> 20}/{total * SECTOR >> 20} MiB', flush=True)
    print(f'  {label}: 완료 ({total * SECTOR >> 20} MiB, 이미 같던 구간 {skipped * SECTOR >> 20} MiB, '
          f'{time.time() - t0:.0f}초)', flush=True)


def main(out):
    plan, manifest = load(out)
    ranges = [(w['lun'], w['start'], w['sectors']) for w in plan['writes']]

    cdc, fh, chip = bk.connect(out, writes=ranges)
    try:
        print('== 기기 확인', flush=True)
        if chip != manifest['chip_serial']:
            raise SystemExit('백업한 기기가 아닙니다. 아무것도 쓰지 않았습니다.')
        for lun in (0, 4):
            sectors, parts = bk.read_gpt(cdc, fh, lun)
            want = next(e for e in manifest['luns'] if e['lun'] == lun)
            if (sectors, parts) != (want['sectors'], want['partitions']):
                raise SystemExit(f'LUN{lun} GPT 가 백업과 다릅니다. 아무것도 쓰지 않았습니다.')
        for w in plan['writes']:
            if w.get('stock_sha256') and w['sectors'] <= STEP:
                now = sha(bk.read_bytes(cdc, fh, w['lun'], w['start'], w['sectors']))
                state = {w['stock_sha256']: '쓰기 전 값', w['sha256']: '이미 기록됨'}.get(now)
                if state is None:
                    raise SystemExit(f'{w["partition"]} 가 예상한 쓰기 전 값도 목표 값도 아닙니다. 아무것도 쓰지 않았습니다.')
                print(f'  {w["partition"]}: {state}', flush=True)
        print('  칩 시리얼·GPT 일치', flush=True)

        order = sorted(plan['writes'], key=lambda w: {'super': 0, 'vbmeta_b': 1, 'smraw': 2}.get(w.get('partition'), 3))
        for w in order:
            if 'file' in w:
                print(f'== {w["partition"]} 쓰기', flush=True)
                with (out / w['file']).open('rb') as f:
                    def chunk(off, n, f=f):
                        f.seek(off * SECTOR)
                        return f.read(n * SECTOR)
                    write_verified(cdc, fh, w['lun'], w['start'], w['sectors'], chunk, w['partition'])
            else:
                print(f'== {w["erase"]} 앞 {w["sectors"] * SECTOR >> 20} MiB 지우기(0 으로 쓰기)', flush=True)
                write_verified(cdc, fh, w['lun'], w['start'], w['sectors'], lambda off, n: bytes(n * SECTOR), w['erase'])
        (out / 'flashed.json').write_text(json.dumps(dict(time=time.time(), writes=plan['writes']), indent=2) + '\n')
        print('ALL_WRITES_VERIFIED', flush=True)
        print('USB-C 전원을 뺐다가 버튼을 누르지 말고 다시 꽂으면 기기가 새로 쓴 시스템으로 부팅합니다.', flush=True)
    finally:
        cdc.close()

