"""1·1.5세대(RK3399) USB 통신. MaskROM 에 로더를 올리고, 로더가 뜬 기기에서 eMMC 를 읽고 쓴다.

rkdeveloptool(커밋 304f073, builder 가 쓰던 패치 포함)이 보내던 것과 같은 바이트를 보낸다.
  - 로더 적재(db): 제어 전송 0x40/0x0C, wIndex 0x471(DDR 초기화)·0x472(usbplug), 4096 B 씩, 끝에 CRC-16
  - 로더가 뜬 뒤: 31 B CBW → 데이터 → 13 B CSW (주소·길이는 big-endian)
읽기·쓰기는 rkdeveloptool 과 같이 한 번에 128 섹터(64 KiB)씩 한다.
"""
import binascii
import hashlib
import random
import struct
import time
from pathlib import Path

VID, PID = 0x2207, 0x330C
SECTOR = 512
CHUNK = 128
TIMEOUT = 30000                                           # ms

RC4_KEY = bytes([124, 78, 3, 4, 85, 5, 9, 7, 45, 44, 123, 56, 23, 13, 23, 17])
# (요청, rkbin 파일, 파일 sha256, 보낸 뒤 대기 ms, 보내는 데이터 sha256)
# 보내는 데이터 = 파일을 2048 B 배수로 0 을 채운 뒤 통째로 RC4 한 것. 마지막 해시는 1세대·1.5세대
# 실기에 올려 쓴 로더(rkdeveloptool pack + 패치, rk3399_loader_v1.30.130.bin)의 같은 엔트리 값이다.
# v1.30 을 쓰는 이유: v1.27.126 은 Read LBA 가 꺼져 32 MiB 이후를 0xCC 로 채워 "성공"으로 돌려준다.
LOADER = (
    (0x471, 'rk3399_ddr_800MHz_v1.30.bin', '2c74f7c0a2f7b1a49225fd0dca2fd88f574177e2b87dd4c526d569a94a9bcd92', 1,
     '59e0b548763dfcd9c35ce71a3be1ac364ff68a1a60c2bb08338ac8a7be760dd3'),
    (0x472, 'rk3399_usbplug_v1.30.bin', 'ac4babf95a79822936236a7c0f8ef4db16582e109a1c5e23c7ded62509cfdff5', 0,
     '2a33d951495a0b865f1694fc060f93a3724e543a01430975289cb185ef81eb61'),
)
MANUFACTURERS = ('SAMSUNG', 'TOSHIBA', 'HYNIX', 'INFINEON', 'MICRON', 'RENESAS', 'ST', 'INTEL')

READ_FLASH_ID, READ_LBA, WRITE_LBA = 0x01, 0x14, 0x15
READ_FLASH_INFO, READ_CHIP_INFO, READ_CAPABILITY, DEVICE_RESET = 0x1A, 0x1B, 0xAA, 0xFF
IN_OPS = {0x00, READ_FLASH_ID, READ_LBA, READ_FLASH_INFO, READ_CHIP_INFO, READ_CAPABILITY}


class RockusbError(RuntimeError):
    pass


def rc4(data):
    s = list(range(256))
    j = 0
    for i in range(256):
        j = (j + s[i] + RC4_KEY[i % 16]) % 256
        s[i], s[j] = s[j], s[i]
    out = bytearray(data)
    i = j = 0
    for x in range(len(out)):
        i = (i + 1) % 256
        j = (j + s[i]) % 256
        s[i], s[j] = s[j], s[i]
        out[x] ^= s[(s[i] + s[j]) % 256]
    return bytes(out)


def loader_payloads(rkbin_dir):
    """MaskROM 에 보낼 [(요청, 데이터, 대기 ms)]. 원본 파일과 결과 둘 다 해시로 확인한다."""
    result = []
    for request, name, file_sha, delay, payload_sha in LOADER:
        blob = (Path(rkbin_dir) / name).read_bytes()
        if hashlib.sha256(blob).hexdigest() != file_sha:
            raise RockusbError(f'{name} 이 고정한 rkbin 파일과 다릅니다. python tf.py setup 을 다시 실행하세요.')
        data = rc4(blob + bytes(-len(blob) % 2048))
        if hashlib.sha256(data).hexdigest() != payload_sha:
            raise RockusbError(f'{name} 로 만든 로더가 검증된 로더와 다릅니다.')
        result.append((request, data, delay))
    return result


class Found:
    """USB 에서 찾은 RK3399. mode: 'maskrom' 또는 'loader'. usbplug: MaskROM 에 로더가 이미 올라간 상태."""

    def __init__(self, dev):
        self.dev = dev
        self.mode = 'loader' if dev.bcdUSB & 1 else 'maskrom'     # rkdeveloptool RKScan 과 같은 판정
        try:
            product = dev.product
        except Exception:                                         # 문자열이 없거나(MaskROM) 드라이버가 없을 때
            product = None
        # 로더(usbplug)가 뜨면 USB 이름이 USB-MSC 로 바뀐다. bcdUSB 는 그대로라 rkdeveloptool 은 Maskrom 으로 보인다.
        self.usbplug = product == 'USB-MSC'

    @property
    def ready(self):
        return self.mode == 'loader' or self.usbplug

    def describe(self):
        if self.mode == 'loader':
            return 'Loader 모드'
        return 'MaskROM (로더 올라감)' if self.usbplug else 'MaskROM'


def find(backend):
    import usb.core
    return [Found(d) for d in usb.core.find(find_all=True, idVendor=VID, idProduct=PID, backend=backend)]


def download_boot(dev, payloads):
    """MaskROM 에 DDR 초기화 코드와 usbplug 를 올린다. RAM 에만 올리고 eMMC 에는 쓰지 않는다."""
    import usb.core

    for request, data, delay in payloads:
        stage = 'DDR 초기화' if request == 0x471 else 'USB 로더'
        assert len(data) % 2048 == 0                      # rkdeveloptool 의 4094·4095 B 예외 경로를 타지 않는다
        crc = binascii.crc_hqx(data, 0xFFFF)              # rkdeveloptool CRC_CCITT 와 같은 CRC-16/CCITT-FALSE
        buf = data + bytes([crc >> 8, crc & 0xFF])
        for pos in range(0, len(buf), 4096):
            part = buf[pos:pos + 4096]
            try:
                sent = dev.ctrl_transfer(0x40, 0x0C, 0, request, part, timeout=10000)
            except (usb.core.USBError, NotImplementedError) as exc:
                reason = f'LIBUSB_ERROR_PIPE: {exc}' if getattr(exc, 'backend_error_code', None) == -9 else str(exc)
                raise RockusbError(f'{stage} 전송 실패 ({len(part)} 바이트 요청, 이 단계 완료 {pos} 바이트): {reason}') from exc
            if sent != len(part):
                raise RockusbError(f'{stage} 전송 실패 ({len(part)} 바이트 요청, {sent} 바이트 전송)')
        if delay:
            time.sleep(delay / 1000)


class Rockusb:
    """로더가 뜬 기기(usbplug 또는 Loader 모드)와 CBW/CSW 로 통신한다."""

    def __init__(self, dev):
        import usb.core
        import usb.util
        self.dev = dev
        try:
            cfg = dev.get_active_configuration()
        except usb.core.USBError:
            dev.set_configuration()
            cfg = dev.get_active_configuration()
        for intf in cfg:
            if (intf.bInterfaceClass, intf.bInterfaceSubClass, intf.bInterfaceProtocol) != (0xFF, 6, 5):
                continue
            eps = list(intf)
            self.ep_out = next(e for e in eps if not e.bEndpointAddress & 0x80)
            self.ep_in = next(e for e in eps if e.bEndpointAddress & 0x80)
            try:
                if dev.is_kernel_driver_active(intf.bInterfaceNumber):
                    dev.detach_kernel_driver(intf.bInterfaceNumber)
            except (NotImplementedError, usb.core.USBError):
                pass                                          # Windows(WinUSB)·macOS 는 커널 드라이버가 없다
            usb.util.claim_interface(dev, intf.bInterfaceNumber)
            self.interface = intf.bInterfaceNumber
            return
        raise RockusbError('rockusb 인터페이스(0xff/6/5)를 찾지 못했습니다.')

    def close(self):
        import usb.util
        usb.util.dispose_resources(self.dev)

    def _command(self, op, length=0, lba=0, count=0, sub=0):
        tag = random.getrandbits(32)
        cbw = struct.pack('<IIIBBB', 0x43425355, tag, length, 0x80 if op in IN_OPS else 0, 0,
                          0x0A if op in (READ_LBA, WRITE_LBA) else 0x06)
        cbw += struct.pack('>BBIBH7x', op, sub, lba, 0, count)
        self.ep_out.write(cbw, timeout=TIMEOUT)
        return tag

    def _status(self, tag):
        raw = bytes(self.ep_in.read(13, timeout=TIMEOUT))
        if len(raw) != 13:
            raise RockusbError(f'CSW 길이가 이상합니다 ({len(raw)} B)')
        sign, got, _residue, status = struct.unpack('<IIIB', raw)
        if sign != 0x53425355 or got != tag:
            raise RockusbError('CSW 가 명령과 맞지 않습니다.')
        return status

    def _read(self, n, exact=True):
        data = bytes(self.ep_in.read(n, timeout=TIMEOUT))
        if exact and len(data) != n:
            raise RockusbError(f'{n} B 를 기대했는데 {len(data)} B 를 받았습니다.')
        return data

    def chip_info(self):
        tag = self._command(READ_CHIP_INFO, 16)
        data = self._read(16)
        self._status(tag)
        return data

    def flash_info(self):
        tag = self._command(READ_FLASH_INFO, 11)
        data = self._read(512, exact=False)
        if not 11 <= len(data) <= 512:
            raise RockusbError('저장장치 정보를 읽지 못했습니다.')
        self._status(tag)
        size, block, page, ecc, access, manuf, cs = struct.unpack_from('<IHBBBBB', data)
        return dict(sectors=size, block=block, page=page, ecc=ecc, access=access, manufacturer=manuf, cs=cs)

    def capability(self):
        tag = self._command(READ_CAPABILITY, 8)
        data = self._read(13, exact=False)
        if len(data) != 8:
            raise RockusbError('기능 정보를 읽지 못했습니다.')
        self._status(tag)
        return data

    def read(self, lba, count, sink=None):
        """lba 부터 count 섹터를 읽는다. sink 가 있으면 64 KiB 마다 넘기고, 없으면 모아서 돌려준다."""
        parts = [] if sink is None else None
        done = 0
        while done < count:
            n = min(CHUNK, count - done)
            tag = self._command(READ_LBA, n * SECTOR, lba + done, n)
            data = self._read(n * SECTOR)
            if self._status(tag):
                raise RockusbError(f'읽기 실패 (섹터 {lba + done})')
            (sink or parts.append)(data)
            done += n
        return b''.join(parts) if sink is None else None

    def write(self, lba, data):
        if len(data) % SECTOR:
            raise RockusbError('쓰는 데이터는 512 B 배수여야 합니다.')
        step = CHUNK * SECTOR
        for pos in range(0, len(data), step):
            part = data[pos:pos + step]
            n = len(part) // SECTOR
            tag = self._command(WRITE_LBA, len(part), lba + pos // SECTOR, n)
            self.ep_out.write(part, timeout=TIMEOUT)
            if self._status(tag):
                raise RockusbError(f'쓰기 실패 (섹터 {lba + pos // SECTOR})')

    def reset(self, sub=0):
        """기기를 다시 시작한다. sub=3 이면 MaskROM 으로 다시 시작한다. 응답 전에 USB 가 끊길 수 있다."""
        import usb.core
        tag = self._command(DEVICE_RESET, sub=sub)
        try:
            self._status(tag)
        except (usb.core.USBError, RockusbError):
            pass


def capability_text(cap):
    """rkdeveloptool rcb 와 같은 형식. 비트 판정은 rkdeveloptool 의 10진수 오타(20·40·80)를 그대로 따른다."""
    lines = ['Capability:' + ''.join(f'{b:02X} ' for b in cap)]
    for bit, name in ((1, 'Direct LBA'), (2, 'Vendor Storage'), (4, 'First 4m Access'), (8, 'Read LBA'),
                      (20, 'Read Com Log'), (40, 'Read IDB Config'), (80, 'Read Secure Mode')):
        if cap[0] & bit:
            lines.append(f'{name}:\tenabled')
    if cap[1] & 1:
        lines.append('New IDB:\tenabled')
    return '\n'.join(lines) + '\n'


def flash_text(info):
    manuf = MANUFACTURERS[info['manufacturer']] if info['manufacturer'] <= 7 else 'Unknown'
    cs = ''.join(f'Flash<{i}> ' for i in range(8) if info['cs'] & (1 << i))
    return (f"Flash Info:\n\tManufacturer: {manuf}, value={info['manufacturer']:02X}\n"
            f"\tFlash Size: {info['sectors'] // 2 // 1024} MB\n\tFlash Size: {info['sectors']} Sectors\n"
            f"\tBlock Size: {info['block'] // 2} KB\n\tPage Size: {info['page'] // 2} KB\n"
            f"\tECC Bits: {info['ecc']}\n\tAccess Time: {info['access']}\n\tFlash CS: {cs}\n")


def read_gpt(dev):
    """[(번호, 시작 LBA, 이름)]. rkdeveloptool ppt 와 같이 LBA 0~33 을 읽어 빈 엔트리 전까지 센다."""
    head = dev.read(0, 34)
    if head[512:520] != b'EFI PART':
        raise RockusbError('GPT 를 읽지 못했습니다.')
    count, size = struct.unpack_from('<II', head, 512 + 0x50)
    result = []
    for i in range(count):
        entry = head[1024 + i * size:1024 + (i + 1) * size]
        if len(entry) < 128 or not any(entry):
            break
        start, = struct.unpack_from('<Q', entry, 32)
        name = entry[56:128].decode('utf-16-le').split('\0')[0]
        result.append((i, start & 0xFFFFFFFF, name))
    return result


def ppt_text(parts):
    lines = ['**********Partition Info(GPT)**********', 'NO  LBA       Name                ']
    lines += [f'{i:02d}  {start:08X}  {name}' for i, start, name in parts]
    return '\n'.join(lines) + '\n'


def parse_ppt(text):
    """ppt.txt(rkdeveloptool 출력이든 ppt_text 든)를 [(번호, 시작 LBA, 이름)] 으로 읽는다."""
    result = []
    for line in text.replace('\r', '').splitlines():
        cols = line.split()
        if len(cols) == 3 and cols[0].isdigit():
            result.append((int(cols[0]), int(cols[1], 16), cols[2]))
    return result
