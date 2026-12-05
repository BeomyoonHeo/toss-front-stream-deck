#!/usr/bin/env python3
"""순정 boot 이미지의 ramdisk 안 fstab.rk30board 한 파일만 바꾼 boot 이미지를 만들고 검사한다.

    python3 patch_boot.py <순정 boot.img> <새 fstab> <결과 boot.img> <작업 폴더>

부팅 초기에 system/vendor/odm 을 올리는 단계는 vendor 가 아니라 boot ramdisk 의 fstab 을 읽는다.
그래서 vendor 와 같은 fstab 으로 바꾼다. 커널, DTB, 다른 ramdisk 파일, 머리말은 그대로 둔다.
mkbootimg / unpack_bootimg (AOSP) 가 필요하다. 결과는 순정 파일과 같은 크기로 0 을 채운다.
"""
import gzip
import hashlib
import subprocess
import sys
from pathlib import Path

FSTAB = "fstab.rk30board"


def require(ok, message):
    if not ok:
        sys.exit(f"실패: {message}")


def read_cpio(data):
    """newc cpio 를 (이름, 110바이트 머리말, 이름 바이트, 본문) 목록으로 읽는다."""
    entries, pos = [], 0
    while True:
        header = data[pos:pos + 110]
        require(header[:6] == b"070701", "ramdisk 가 newc cpio 가 아님")
        fields = [int(header[6 + i * 8:14 + i * 8], 16) for i in range(13)]
        name_bytes = data[pos + 110:pos + 110 + fields[11]]
        name = name_bytes[:-1].decode()
        pos = (pos + 110 + fields[11] + 3) & ~3
        body = data[pos:pos + fields[6]]
        pos = (pos + fields[6] + 3) & ~3
        entries.append((name, header, name_bytes, body))
        if name == "TRAILER!!!":
            require(not any(data[pos:]), "cpio 끝에 0 이 아닌 데이터가 있음")
            return entries


def write_cpio(entries):
    out = bytearray()
    for _name, header, name_bytes, body in entries:
        out += header + name_bytes
        out += bytes(-len(out) % 4)
        out += body
        out += bytes(-len(out) % 4)
    out += bytes(-len(out) % 512)
    return bytes(out)


def unpack(image, out):
    subprocess.run(["unpack_bootimg", "--boot_img", str(image), "--out", str(out)],
                   check=True, stdout=subprocess.DEVNULL)


def main():
    if len(sys.argv) != 5:
        sys.exit(__doc__)
    stock, fstab_path, result, work = map(Path, sys.argv[1:])
    fstab = fstab_path.read_bytes()

    # 순정 이미지를 mkbootimg 인자 형태로 풀어, ramdisk 만 바꿔 다시 묶는다.
    args = subprocess.run(["unpack_bootimg", "--boot_img", str(stock), "--out", str(work / "stock"),
                           "--format", "mkbootimg", "-0"], check=True, stdout=subprocess.PIPE).stdout
    args = args.decode().split("\0")[:-1]

    entries = read_cpio(gzip.decompress((work / "stock" / "ramdisk").read_bytes()))
    require(sum(e[0] == FSTAB for e in entries) == 1, f"ramdisk 에 {FSTAB} 이 정확히 하나가 아님")
    patched = []
    for name, header, name_bytes, body in entries:
        if name == FSTAB:
            header = header[:54] + f"{len(fstab):08x}".encode() + header[62:]  # filesize 칸만 바꾼다
            body = fstab
        patched.append((name, header, name_bytes, body))
    ramdisk = work / "ramdisk.cpio.gz"
    ramdisk.write_bytes(gzip.compress(write_cpio(patched), compresslevel=9, mtime=0))
    args[args.index("--ramdisk") + 1] = str(ramdisk)
    subprocess.run(["mkbootimg", *args, "--output", str(result)], check=True)

    size = stock.stat().st_size
    require(result.stat().st_size <= size, "새 boot 가 파티션보다 큼")
    with result.open("ab") as f:
        f.write(bytes(size - result.stat().st_size))

    # 검사: 다시 풀어서 바뀐 것이 fstab 하나뿐인지 본다.
    unpack(stock, work / "a")
    unpack(result, work / "b")
    for part in ("kernel", "second", "dtb", "recovery_dtbo"):
        a, b = work / "a" / part, work / "b" / part
        require(a.exists() == b.exists(), f"{part} 유무가 바뀜")
        if a.exists():
            require(a.read_bytes() == b.read_bytes(), f"{part} 내용이 바뀜")
    before = read_cpio(gzip.decompress((work / "a" / "ramdisk").read_bytes()))
    after = read_cpio(gzip.decompress((work / "b" / "ramdisk").read_bytes()))
    require(len(before) == len(after), "ramdisk 파일 수가 바뀜")
    for x, y in zip(before, after):
        if x[0] == FSTAB:
            require(y[0] == FSTAB and y[3] == fstab and x[1][:54] == y[1][:54] and x[1][62:] == y[1][62:],
                    "fstab 항목이 예상과 다름")
        else:
            require(x == y, f"ramdisk 의 다른 파일이 바뀜: {x[0]}")
    # 머리말(v2): ramdisk 크기(16), 이미지 ID(576), recovery_dtbo 위치(1632~) 외에는 같아야 한다.
    h1, h2 = stock.read_bytes()[:1660], result.read_bytes()[:1660]
    for start, end in ((0, 16), (20, 576), (608, 1632), (1640, 1660)):
        require(h1[start:end] == h2[start:end], f"머리말 {start}~{end} 이 바뀜")
    print(f"boot: fstab 만 교체 ({len(fstab)} B), 나머지 동일. sha256 {hashlib.sha256(result.read_bytes()).hexdigest()}")


if __name__ == "__main__":
    main()
