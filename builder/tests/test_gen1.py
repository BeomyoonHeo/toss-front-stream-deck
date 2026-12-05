"""1·1.5세대 백업·설치·되돌리기를 가짜 RK3399 로 시험한다. 실제 기기와 네트워크는 쓰지 않는다.

가짜 기기는 pyusb 장치 흉내를 낸다: MaskROM 에서 0x471·0x472 로더를 CRC 까지 확인한 뒤 usbplug 로
바뀌고, 그 뒤로는 CBW/CSW 명령을 eMMC 대신 메모리에 읽고 쓴다.

    tools/venv/bin/python -m unittest discover -s tests      (builder 폴더에서, Windows 는 tools\\venv\\Scripts\\python)
"""
import binascii
import hashlib
import io
import random
import shutil
import struct
import sys
import tempfile
import unittest
import zlib
from contextlib import ExitStack, redirect_stdout
from pathlib import Path
from unittest.mock import Mock, call, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import tf  # noqa: E402,F401  (sys.path 에 builder·gen2 를 넣는다)
import common  # noqa: E402
import gen1  # noqa: E402
import read_gen1_usb_trace as usb_trace  # noqa: E402
import rockusb  # noqa: E402
import usb.core  # noqa: E402
import usb.util  # noqa: E402

SECTOR = 512
LAYOUT = [('security', 64), ('uboot', 128), ('trust', 192), ('misc', 256), ('dtbo', 320), ('vbmeta', 384),
          ('boot', 400), ('recovery', 500), ('backup', 600), ('cache', 700), ('metadata', 800),
          ('baseparameter', 900), ('super', 1000), ('userdata', 3000)]
DISK_SECTORS = 3000 + 129 * 2048 + 2048


def make_disk(seed):
    rnd = random.Random(seed)
    disk = bytearray(rnd.randbytes(DISK_SECTORS * SECTOR))
    entries = bytearray(128 * 128)
    for i, (name, start) in enumerate(LAYOUT):
        end = LAYOUT[i + 1][1] - 1 if i + 1 < len(LAYOUT) else DISK_SECTORS - 34
        e = bytes(16) + bytes(16) + struct.pack('<QQQ', start, end, 0) + name.encode('utf-16-le').ljust(72, b'\0')
        entries[i * 128:(i + 1) * 128] = e
    hdr = struct.pack('<8sIIIIQQQQ16sQIII', b'EFI PART', 0x10000, 92, 0, 0, 1, DISK_SECTORS - 1, 34,
                      DISK_SECTORS - 34, bytes(16), 2, 128, 128, zlib.crc32(entries))
    disk[SECTOR:2 * SECTOR] = hdr.ljust(SECTOR, b'\0')
    disk[2 * SECTOR:34 * SECTOR] = entries
    return disk


class Endpoint:
    def __init__(self, device, address):
        self.device, self.bEndpointAddress = device, address

    def write(self, data, timeout=None):
        return self.device.out(bytes(data))

    def read(self, n, timeout=None):
        return self.device.inp(n)


class Interface:
    bInterfaceClass, bInterfaceSubClass, bInterfaceProtocol, bInterfaceNumber = 0xFF, 6, 5, 0

    def __init__(self, device):
        self.eps = [Endpoint(device, 0x01), Endpoint(device, 0x81)]

    def __iter__(self):
        return iter(self.eps)


class FakeRK:
    """eMMC 를 메모리에 둔 가짜 RK3399. loaded 가 False 면 MaskROM, True 면 usbplug(USB-MSC)."""

    def __init__(self, disk, serial, loaded=False):
        self.disk, self.serial, self.loaded = disk, serial, loaded
        self.bcdUSB = 0x0200
        self.bcdDevice = 0x0100
        self.bus, self.port_numbers = 1, (2,)
        self.received = {0x471: bytearray(), 0x472: bytearray()}
        self.queue, self.pending_write = [], None
        self.writes = self.resets = 0
        expected = rockusb.loader_payloads(gen1.RKBIN)
        self.expect = {req: data for req, data, _ in expected}

    @property
    def product(self):
        if not self.loaded:
            raise ValueError('MaskROM 은 문자열 설명자가 없다')
        return 'USB-MSC'

    @property
    def serial_number(self):
        return self.serial if self.loaded else None

    # MaskROM: 로더 받기
    def ctrl_transfer(self, bm, req, value, index, data, timeout=None):
        assert not self.loaded and (bm, req, value) == (0x40, 0x0C, 0) and len(data) <= 4096
        buf = self.received[index]
        buf += bytes(data)
        if all(len(self.received[r]) == len(self.expect[r]) + 2 for r in self.expect):
            for r, payload in self.expect.items():
                got = bytes(self.received[r])
                crc = binascii.crc_hqx(payload, 0xFFFF)
                assert got == payload + bytes([crc >> 8, crc & 0xFF]), '로더 바이트가 다르다'
            self.loaded = True
        return len(data)

    def get_active_configuration(self):
        assert self.loaded
        return [Interface(self)]

    def is_kernel_driver_active(self, n):
        raise NotImplementedError('Windows 처럼 커널 드라이버 확인을 지원하지 않는다')

    # usbplug: CBW/CSW
    def out(self, data):
        if self.pending_write:
            lba, size, tag = self.pending_write
            assert len(data) == size
            self.disk[lba * SECTOR:lba * SECTOR + size] = data
            self.writes += 1
            self.pending_write = None
            self.csw(tag)
            return len(data)
        sign, tag, length, flags, lun, cblen = struct.unpack_from('<IIIBBB', data)
        op, sub, lba, _r, count = struct.unpack_from('>BBIBH', data, 15)
        assert len(data) == 31 and sign == 0x43425355 and lun == 0
        assert cblen == (0x0A if op in (0x14, 0x15) else 0x06)
        assert flags == (0x80 if op in rockusb.IN_OPS else 0)
        if op == 0x14:
            assert length == count * SECTOR and count <= 128
            self.queue.append(bytes(self.disk[lba * SECTOR:(lba + count) * SECTOR]))
        elif op == 0x15:
            assert length == count * SECTOR and count <= 128
            self.pending_write = (lba, length, tag)
            return len(data)
        elif op == 0x1A:
            self.queue.append(struct.pack('<IHBBBBB', DISK_SECTORS, 1024, 4, 0, 40, 0, 1))
        elif op == 0x1B:
            self.queue.append(b'C033' + bytes(12))
        elif op == 0xAA:
            self.queue.append(bytes([0x3F, 0x06]) + bytes(6))
        elif op == 0xFF:
            self.resets += 1
        else:
            raise AssertionError(f'모르는 명령 {op:#x}')
        self.csw(tag)
        return len(data)

    def csw(self, tag):
        self.queue.append(struct.pack('<IIIB', 0x53425355, tag, 0, 0))

    def inp(self, n):
        item = self.queue.pop(0)
        assert len(item) <= n
        return item


class Gen1Test(unittest.TestCase):
    def setUp(self):
        if not (gen1.RKBIN / rockusb.LOADER[0][1]).exists():
            self.skipTest('rkbin 파일이 없습니다. python tf.py setup 을 먼저 실행하세요.')
        self.tmp = Path(tempfile.mkdtemp())
        self.saved = dict(find=usb.core.find, claim=usb.util.claim_interface, release=usb.util.release_interface,
                          dispose=usb.util.dispose_resources, backend=common.usb_backend,
                          backups=gen1.BACKUPS, out=gen1.OUT)
        self.device = None
        usb.core.find = lambda find_all=False, idVendor=None, idProduct=None, backend=None: (
            [self.device] if self.device and (idVendor, idProduct) == (0x2207, 0x330C) else [])
        usb.util.claim_interface = usb.util.release_interface = lambda *a: None
        usb.util.dispose_resources = lambda *a: None
        common.usb_backend = lambda: None
        gen1.BACKUPS, gen1.OUT = self.tmp / 'backups', self.tmp / 'out'

    def tearDown(self):
        usb.core.find = self.saved['find']
        usb.util.claim_interface, usb.util.release_interface = self.saved['claim'], self.saved['release']
        usb.util.dispose_resources, common.usb_backend = self.saved['dispose'], self.saved['backend']
        gen1.BACKUPS, gen1.OUT = self.saved['backups'], self.saved['out']
        shutil.rmtree(self.tmp)

    def quiet(self, fn, *args):
        with redirect_stdout(io.StringIO()) as buf:
            fn(*args)
        return buf.getvalue()

    def region(self, disk, name):
        start = dict(LAYOUT)[name]
        end = LAYOUT[[n for n, _ in LAYOUT].index(name) + 1][1]
        return bytes(disk[start * SECTOR:end * SECTOR])

    def make_out(self, backup):
        """build 대신 out/ 을 손으로 만든다 (Docker 없이)."""
        gen1.OUT.mkdir()
        rows = gen1.read_table(backup)
        plan, images = [], {}
        for name in gen1.PARTS:
            start, count, _ = rows[name]
            images[name] = random.Random(name).randbytes(count * SECTOR)
            (gen1.OUT / f'{name}.img').write_bytes(images[name])
            plan.append(f'{name} {start} {count} {hashlib.sha256(images[name]).hexdigest()}\n')
        (gen1.OUT / 'plan.txt').write_text(''.join(plan), encoding='utf-8')
        (gen1.OUT / 'manifest.txt').write_text(f'super.img 1 x\nbackup {backup.name}\n', encoding='utf-8')
        return images

    def test_backup_install_restore(self):
        stock = make_disk(1)
        self.device = FakeRK(bytearray(stock), 'SERIAL0001')
        self.quiet(gen1.backup, True)
        self.assertTrue(self.device.loaded, 'MaskROM 에서 로더를 올려야 한다')
        self.assertEqual(self.device.writes, 0, '백업은 쓰지 않는다')
        backup = next(gen1.BACKUPS.iterdir())
        self.assertTrue(gen1.is_complete_backup(backup))
        rows = gen1.read_table(backup)
        self.assertEqual([r for r in rows], ['_head'] + [n for n, _ in LAYOUT[:-1]])
        for name in rows:
            data = (backup / f'{name}.img').read_bytes()
            self.assertEqual(hashlib.sha256(data).hexdigest(), rows[name][2])
            if name != '_head':
                self.assertEqual(data, self.region(stock, name))
        self.assertIn('serial: SERIAL0001', (backup / 'device.txt').read_text(encoding='utf-8'))
        self.assertIn('Read LBA:\tenabled', (backup / 'rcb.txt').read_text(encoding='utf-8'))
        self.assertIn('python tf.py gen1 restore', (backup / 'README.md').read_text(encoding='utf-8'))

        # 설치: 기기는 이미 usbplug 상태(이어서 연결)
        images = self.make_out(backup)
        self.quiet(gen1.flash, 'install', backup, False, True)
        disk = self.device.disk
        for name, data in images.items():
            self.assertEqual(self.region(disk, name), data, name)
        ud = dict(LAYOUT)['userdata'] * SECTOR
        self.assertEqual(bytes(disk[ud:ud + (129 << 20)]), bytes(129 << 20), 'userdata 앞 129 MiB 는 0')
        self.assertEqual(disk[ud + (129 << 20):], stock[ud + (129 << 20):], 'userdata 뒤는 그대로')
        for name, _ in LAYOUT[:-1]:
            if name not in images:
                self.assertEqual(self.region(disk, name), self.region(stock, name), name)
        self.assertEqual(disk[:64 * SECTOR], stock[:64 * SECTOR], 'GPT·초기 로더는 그대로')
        self.assertEqual(self.device.resets, 1)

        # 되돌리기: 네 영역이 백업과 같아진다
        self.device = FakeRK(disk, 'SERIAL0001')        # 다시 MaskROM 으로 들어온 기기
        self.quiet(gen1.flash, 'restore', backup, False, True)
        self.assertEqual(bytes(disk[:ud]), bytes(stock[:ud]), '되돌린 뒤 userdata 앞은 순정과 같다')

    def test_refusals_write_nothing(self):
        stock = make_disk(2)
        self.device = FakeRK(bytearray(stock), 'SERIAL0002', loaded=True)
        self.quiet(gen1.backup, True)
        backup = next(gen1.BACKUPS.iterdir())
        self.make_out(backup)

        self.device = FakeRK(bytearray(stock), 'OTHER', loaded=True)
        with self.assertRaisesRegex(SystemExit, '이 백업의 기기가 아닙니다'):
            self.quiet(gen1.flash, 'install', backup, False, True)
        self.assertEqual(self.device.writes, 0)

        changed = make_disk(2)
        changed[2 * SECTOR + 32:2 * SECTOR + 40] = struct.pack('<Q', 70)       # security 시작 LBA 를 바꾼 GPT
        self.device = FakeRK(changed, 'SERIAL0002', loaded=True)
        with self.assertRaisesRegex(SystemExit, '파티션 표가 백업과 다릅니다'):
            self.quiet(gen1.flash, 'install', backup, False, True)
        self.assertEqual(self.device.writes, 0)

        self.device = FakeRK(bytearray(stock), 'SERIAL0002', loaded=True)
        with open(gen1.OUT / 'boot.img', 'r+b') as f:
            f.write(b'X')
        with self.assertRaisesRegex(SystemExit, '해시가 계획과 다릅니다'):
            self.quiet(gen1.flash, 'install', backup, False, True)
        self.assertEqual(self.device.writes, 0)

        (gen1.OUT / 'manifest.txt').write_text('backup 다른백업\n', encoding='utf-8')
        with self.assertRaisesRegex(SystemExit, '이 백업으로 만든 것이 아닙니다'):
            self.quiet(gen1.flash, 'install', backup, False, True)
        self.assertEqual(self.device.writes, 0)

    def test_windows_pipe_failure_reports_stage_before_backup(self):
        self.device = FakeRK(bytearray(), 'SERIAL0001')
        self.device.ctrl_transfer = Mock(side_effect=usb.core.USBError('Pipe error', -9, 32))
        with self.assertRaisesRegex(SystemExit, r'DDR 초기화.*4096.*0 .*LIBUSB_ERROR_PIPE'):
            self.quiet(gen1.backup, True)
        self.device.ctrl_transfer.assert_called_once()
        self.assertFalse(gen1.BACKUPS.exists())

    def test_diagnose_checks_standard_usb_without_loading_or_reading_flash(self):
        self.device = FakeRK(bytearray(), 'SERIAL0001')
        self.device.ctrl_transfer = Mock(side_effect=[bytes(18)])
        path = 'PCIROOT(0)#PCI(0000)#USBROOT(0)#USB(2)'
        with patch.object(common, 'WINDOWS', True), patch.object(gen1, 'windows_usb_connections',
                                                               return_value=[('WinUSB', path)]):
            output = self.quiet(tf.gen1, ['diagnose'], True)
        # MaskROM 이 답하지 않는 GET_CONFIGURATION·GET_STATUS 는 보내지 않는다.
        self.assertEqual(self.device.ctrl_transfer.call_args_list, [call(0x80, 6, 0x0100, 0, 18, timeout=2000)])
        self.assertIn('WinUSB', output)
        self.assertIn(path, output)
        self.assertIn('GET_DESCRIPTOR: 정상', output)
        self.assertNotIn(self.device.serial, output)
        self.assertFalse(self.device.loaded)
        self.assertFalse(gen1.BACKUPS.exists())

    def test_diagnose_stops_loader_probe_when_windows_rockusb_blocks_control(self):
        self.device = FakeRK(bytearray(), 'SERIAL0001')
        self.device.ctrl_transfer = Mock(side_effect=NotImplementedError('not supported'))
        with patch.object(common, 'WINDOWS', True), patch.object(gen1, 'windows_usb_connections',
                                                               return_value=[('Rockusb', '')]):
            with self.assertRaisesRegex(SystemExit, 'Rockusb.*WinUSB'):
                self.quiet(tf.gen1, ['diagnose', '--probe-loader'], True)
        self.assertEqual(self.device.ctrl_transfer.call_count, 1)
        self.assertTrue(all(attempt.args[0] == 0x80 for attempt in self.device.ctrl_transfer.call_args_list))

    def test_saved_image_mismatch_keeps_backup_incomplete(self):
        self.device = FakeRK(make_disk(3), 'SERIAL0003', loaded=True)
        real_digest = gen1.sha256_file

        def stored_digest(path):
            if path.name == 'boot.img':
                return '0' * 64
            return real_digest(path)

        with patch.object(gen1, 'sha256_file', side_effect=stored_digest):
            with self.assertRaisesRegex(SystemExit, 'boot.img.*SHA-256'):
                self.quiet(gen1.backup, True)
        partial = next(gen1.BACKUPS.iterdir())
        self.assertTrue(partial.name.endswith('.partial'))
        self.assertTrue((partial / 'table.txt').is_file())
        with self.assertRaisesRegex(SystemExit, '완료된 백업 폴더'):
            self.quiet(tf.gen1, ['build'], True)
        legacy = partial.with_suffix('')
        partial.rename(legacy)
        with self.assertRaisesRegex(SystemExit, '완료된 백업 폴더'):
            self.quiet(tf.gen1, ['build'], True)
        self.assertEqual(self.device.writes, 0)


class SetupGen1Test(unittest.TestCase):
    def test_setup_gen1_only_fetches_rockchip_loaders(self):
        with tempfile.TemporaryDirectory() as directory:
            venv = Path(directory)
            python = venv / 'python.exe'
            python.touch()
            with ExitStack() as stack:
                stack.enter_context(patch.object(common, 'VENV', venv))
                stack.enter_context(patch.object(common, 'venv_python', return_value=python))
                downloads = [None, None, AssertionError('gen1 에 필요 없는 파일을 요청했습니다.')]
                download = stack.enter_context(patch.object(common, 'download', side_effect=downloads))
                verify = stack.enter_context(patch.object(rockusb, 'loader_payloads'))
                run = stack.enter_context(patch.object(tf.subprocess, 'run'))
                stack.enter_context(redirect_stdout(io.StringIO()))
                self.assertEqual(tf.main(['setup', 'gen1']), 0)
            self.assertEqual([call.args[1].name for call in download.call_args_list],
                             [loader[1] for loader in rockusb.LOADER])
            verify.assert_called_once()
            self.assertEqual(run.call_args.args[0][-2:], ['pyusb==1.3.1', 'libusb-package==1.0.30.1'])


class RockusbTest(unittest.TestCase):
    def test_capability_text_matches_rkdeveloptool(self):
        self.assertEqual(rockusb.capability_text(bytes([0x3F, 0x06]) + bytes(6)),
                         'Capability:3F 06 00 00 00 00 00 00 \nDirect LBA:\tenabled\nVendor Storage:\tenabled\n'
                         'First 4m Access:\tenabled\nRead LBA:\tenabled\nRead Com Log:\tenabled\n'
                         'Read IDB Config:\tenabled\nRead Secure Mode:\tenabled\n')

    def test_ppt_roundtrip_with_rkdeveloptool_format(self):
        old = ('**********Partition Info(GPT)**********\r\nNO  LBA       Name                \r\n'
               '00  00002000  security\r\n12  001E5000  super\r\n13  005E5000  userdata\r\n')
        parts = rockusb.parse_ppt(old)
        self.assertEqual(parts, [(0, 0x2000, 'security'), (12, 0x1E5000, 'super'), (13, 0x5E5000, 'userdata')])
        self.assertEqual(rockusb.parse_ppt(rockusb.ppt_text(parts)), parts)

    def test_crc_matches_rkdeveloptool_crc_ccitt(self):
        def crc_ccitt(data):                               # crc.cpp CRC_Calculate 를 그대로 옮긴 것
            crc = 0xFFFF
            for ch in data:
                i = 0x80
                while i:
                    crc = ((crc << 1) ^ 0x1021 if crc & 0x8000 else crc << 1) & 0xFFFF
                    if ch & i:
                        crc ^= 0x1021
                    i >>= 1
            return crc
        data = random.Random(3).randbytes(5000)
        self.assertEqual(binascii.crc_hqx(data, 0xFFFF), crc_ccitt(data))


class UsbTraceTest(unittest.TestCase):
    def event(self, version, device, setup, status, completed):
        raw = bytearray(136)
        struct.pack_into('<I', raw, 4, status)
        struct.pack_into('<I', raw, 36, completed)
        struct.pack_into('<BBHHH', raw, 128, *setup)
        return dict(version=version, device=device, time='03:00:00.000', urb=raw.hex())

    def test_ucx_version_1_keeps_only_requests_for_the_loader_device(self):
        get_status = (0x80, 0, 0, 0, 2)
        records = [self.event(1, 'other', get_status, 0, 2),
                   self.event(1, 'rockchip', get_status, 0xC0000011, 0),
                   self.event(1, 'rockchip', (0x40, 0x0C, 0, 0x0471, 4096), 0xC0000011, 0)]
        scoped, transfers = usb_trace.summarize(records)
        self.assertTrue(scoped)
        self.assertEqual([item[1:] for item in transfers],
                         [('GET_STATUS', 2, 0, 0xC0000011), ('DDR loader', 4096, 0, 0xC0000011)])

    def test_standard_only_trace_is_reported_as_unscoped(self):
        record = self.event(0, 'unknown', (0x80, 8, 0, 0, 1), 0, 1)
        scoped, transfers = usb_trace.summarize([record])
        self.assertFalse(scoped)
        self.assertEqual(transfers[0][1:], ('GET_CONFIGURATION', 1, 1, 0))


if __name__ == '__main__':
    unittest.main()
