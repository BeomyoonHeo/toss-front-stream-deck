#!/usr/bin/env python3
"""flash.py 로 기록한 범위를 백업의 원래 내용으로 되돌리는 폴더를 만든다. 기기에는 연결하지 않는다.

    python tf.py gen2 restore gen2/out/<설치 시각> [--with-userdata]   (이 파일을 만든 뒤 바로 기록한다)

결과 out/restore-<시각>/ 를 flash.py 에 넘기면 smraw 첫 섹터·vbmeta_b·super·metadata 를 백업 값으로 쓴다.
userdata 는 기본으로 앞 64 MiB 만 0 으로 지워 순정 시스템이 새로 초기화하게 한다.
--with-userdata 를 주면 백업의 userdata 전체(약 19.6 GiB)를 그대로 되돌린다(오래 걸린다).
"""
import hashlib
import json
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
SECTOR = 4096


def copy_range(src, start, sectors, dest):
    h = hashlib.sha256()
    with open(src, 'rb') as f, open(dest, 'wb') as o:
        f.seek(start * SECTOR)
        left = sectors * SECTOR
        while left:
            b = f.read(min(left, 64 << 20))
            if not b:
                raise RuntimeError(f'{src} 가 짧습니다.')
            o.write(b)
            h.update(b)
            left -= len(b)
    return h.hexdigest()


def main(inst, with_userdata=False):
    plan = json.loads((inst / 'plan.json').read_text())
    backup = Path(plan['backup'])
    manifest = json.loads((backup / 'manifest.json').read_text())
    rows = {l.split()[0]: l.split()[4] for l in (backup / 'table.txt').read_text().splitlines()}
    out = HERE / 'out' / f'restore-{time.strftime("%Y%m%d-%H%M%S")}'
    out.mkdir(parents=True)

    def part(lun, name):
        e = next(e for e in manifest['luns'] if e['lun'] == lun)
        return next(p for p in e['partitions'] if p['name'] == name)

    writes = []
    for w in plan['writes']:
        name = w.get('partition') or w['erase']
        lun, start = w['lun'], w['start']
        if name == 'userdata' and not with_userdata:
            writes.append(dict(erase='userdata', lun=lun, start=start, sectors=w['sectors']))
            continue
        sectors = part(lun, name)['sectors'] if name in ('userdata', 'metadata') else w['sectors']
        fname = f'{name}.img'
        digest = copy_range(backup / f'lun{lun}.raw', start, sectors, out / fname)
        entry = dict(file=fname, partition=name, lun=lun, start=start, sectors=sectors, sha256=digest,
                     stock_sha256=w.get('sha256'))     # 기기에 지금 있어야 할 값 = 설치한 값
        writes.append(entry)
        print(f'  {fname}: {sectors * SECTOR >> 20} MiB', flush=True)
    # 백업 파일 자체가 table.txt 와 같은지(되돌릴 원본이 온전한지) 확인
    for lun in sorted({w['lun'] for w in writes}):
        print(f'  lun{lun}.raw 해시 확인 중…', flush=True)
        h = hashlib.sha256()
        with open(backup / f'lun{lun}.raw', 'rb') as f:
            while b := f.read(64 << 20):
                h.update(b)
        if h.hexdigest() != rows[f'lun{lun}.raw']:
            raise SystemExit(f'백업 lun{lun}.raw 가 table.txt 와 다릅니다.')
    (out / 'plan.json').write_text(json.dumps(dict(model='PLF20WH', backup=str(backup), restore_of=str(inst),
                                                   writes=writes), indent=2) + '\n')
    print(f'되돌리기 파일 준비: {out}')
    return out
