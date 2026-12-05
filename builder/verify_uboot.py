#!/usr/bin/env python3
"""U-Boot 이미지를 기기에 쓰기 전에, 그 기기의 초기 로더가 실행해 줄 이미지인지 오프라인으로 검사한다.

    python3 verify_uboot.py <백업 폴더> <후보 uboot.img>

이 기기는 초기 로더(_head 안)에 든 제조사 RSA 공개키로 U-Boot 서명을 확인한다.
서명이 맞지 않는 U-Boot 를 쓰면 부팅하지 못한다. 확인하는 것:
  - 후보와 현재 U-Boot 모두 Rockchip LOADER 형식이고, 2 MiB 사본 두 개가 같다.
  - 머리말의 해시가 본문과 맞고, 서명이 이 기기의 공개키로 풀린다.
  - 머리말의 롤백 버전이 0 이다. (eFuse 의 롤백 값은 읽을 수 없어 확인하지 못한다)
  - 같은 하드웨어 DTB 가 둘 다에 들어 있다.
"""
import hashlib
import re
import struct
import sys
from pathlib import Path

KEY_OFFSET = 0x8820  # 디스크 앞(LBA 68 부터의 초기 로더) 안에서 공개키 위치


def fail(message):
    sys.exit(f"실패: {message}")


def check(blob, n, e, label):
    if len(blob) != 4 * 1024 * 1024 or blob[:0x200000] != blob[0x200000:]:
        fail(f"{label}: 4 MiB 안에 같은 2 MiB 사본 두 개가 아님")
    if blob[:8] != b"LOADER  ":
        fail(f"{label}: Rockchip LOADER 형식이 아님")
    version, reserved, address, size, _checksum, hashlen = struct.unpack_from("<6I", blob, 8)
    if (version, reserved, address, hashlen) != (0, 0, 0x200000, 32) or not 0 < size < 0x200000 - 2048:
        fail(f"{label}: 예상과 다른 머리말 (version={version}, address={address:#x}, size={size})")
    digest = hashlib.sha256(blob[2048:2048 + size] + blob[16:24] + blob[28:32]).digest()
    if digest != blob[32:64]:
        fail(f"{label}: 본문 해시가 머리말과 다름")
    if blob[1024:1028] != b"SIGN" or struct.unpack_from("<I", blob, 1028)[0] != 256:
        fail(f"{label}: 서명 블록이 없음")
    signature = int.from_bytes(blob[1032:1288], "little")
    if signature >= n or pow(signature, e, n).to_bytes(256, "big") != bytes(224) + digest:
        fail(f"{label}: 이 기기의 공개키로 서명이 확인되지 않음")
    dtbs = set()
    for m in re.finditer(rb"\xd0\x0d\xfe\xed", blob[2048:2048 + size]):
        offset = 2048 + m.start()
        length = struct.unpack_from(">I", blob, offset + 4)[0]
        if 40 <= length <= 65536 and offset + length <= 2048 + size:
            dtbs.add(hashlib.sha256(blob[offset:offset + length]).hexdigest())
    banner = re.search(rb"U-Boot 20\d\d\.\d\d-g[0-9a-f]+[^\0]*", blob)
    build = re.search(rb"jenkins-[^\0]*TOSS[^\0]*", blob)
    return {
        "sha256": hashlib.sha256(blob).hexdigest(),
        "banner": banner.group().decode(errors="replace") if banner else "?",
        "build": build.group().decode(errors="replace") if build else "(빌드 표시 없음)",
        "reset_key_wipes_data": b"board_run_recovery_key_wipe_data" in blob,
        "avb_autolock": b"AVB auto-lock" in blob,
        "dtbs": dtbs,
    }


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    backup, candidate_path = Path(sys.argv[1]), Path(sys.argv[2])
    head = (backup / "_head.img").read_bytes()
    key = head[KEY_OFFSET:KEY_OFFSET + 512]
    n, e = int.from_bytes(key[:256], "little"), int.from_bytes(key[256:], "little")
    if n.bit_length() != 2048 or e != 65537:
        fail("초기 로더에서 RSA-2048 공개키를 찾지 못함")
    print(f"초기 로더 공개키: sha256 {hashlib.sha256(key).hexdigest()[:16]}…")

    current = check((backup / "uboot.img").read_bytes(), n, e, "현재 U-Boot")
    candidate = check(candidate_path.read_bytes(), n, e, "후보 U-Boot")
    if not current["dtbs"] & candidate["dtbs"]:
        fail("두 U-Boot 에 같은 하드웨어 DTB 가 없음")
    for label, info in (("현재", current), ("후보", candidate)):
        print(f"{label}: {info['banner']} | {info['build']}")
        print(f"      초기화 버튼=데이터 삭제: {info['reset_key_wipes_data']}, AVB 자동 잠금: {info['avb_autolock']}")
    print(f"공통 하드웨어 DTB: {len(current['dtbs'] & candidate['dtbs'])}개")
    print("통과: 후보 U-Boot 는 이 기기의 제조사 키로 서명돼 있다.")


if __name__ == "__main__":
    main()
