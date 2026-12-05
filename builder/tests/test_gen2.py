"""2세대 백업·설치·되돌리기를 가짜 EDL 기기로 시험한다. 실제 기기와 네트워크는 쓰지 않는다.

edl 라이브러리(UsbClass·sahara·firehose·xmlparser)를 흉내 낸 가짜를 sys.modules 에 넣고, backup.py 의
전송 가드와 flash.py 의 program·다시 읽기 대조는 실제 코드를 그대로 탄다.
"""
import io
import json
import random
import re
import shutil
import struct
import sys
import tempfile
import types
import unittest
import uuid
import zlib
from contextlib import redirect_stdout
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import tf  # noqa: E402
import common  # noqa: E402
import backup as g2_backup  # noqa: E402
import build  # noqa: E402
import make_restore  # noqa: E402

S = 4096
CHIP = 'deadbeef'
# LUN 마다 (이름, 섹터 수). 앞 6 섹터는 주 GPT, 뒤 5 섹터는 백업 GPT, 그 사이 32 섹터는 빈 곳.
LUNS = {
    0: [('misc', 2), ('metadata', 8), ('super', 24), ('smraw', 2), ('userdata', 40)],
    1: [('xbl_a', 2)], 2: [('xbl_b', 2)], 3: [('persist', 2)],
    4: [('abl_a', 2), ('abl_b', 2), ('boot_b', 4), ('vbmeta_b', 2)], 5: [('modemst', 2)],
}


def make_lun(lun, parts):
    total = 6 + sum(n for _, n in parts) + 32 + 5        # 실제 도구가 앞 32 섹터를 한 번에 읽는다
    disk = bytearray(random.Random(lun).randbytes(total * S))
    entries = bytearray(128 * 128)
    start = 6
    for i, (name, n) in enumerate(parts):
        entries[i * 128:(i + 1) * 128] = (uuid.uuid4().bytes + uuid.uuid4().bytes + struct.pack(
            '<QQQ', start, start + n - 1, 0) + name.encode('utf-16-le').ljust(72, b'\0'))
        start += n
    guid = uuid.uuid4().bytes_le

    def header(cur, other, table):
        h = bytearray(struct.pack('<8sIIIIQQQQ16sQIII', b'EFI PART', 0x10000, 92, 0, 0, cur, other, 6,
                                  total - 6, guid, table, 128, 128, zlib.crc32(entries)))
        h[16:20] = struct.pack('<I', zlib.crc32(h))
        return bytes(h).ljust(S, b'\0')
    disk[S:2 * S] = header(1, total - 1, 2)
    disk[2 * S:6 * S] = entries
    disk[(total - 5) * S:(total - 1) * S] = entries
    disk[(total - 1) * S:] = header(total - 1, 1, total - 5)
    return disk


class Device:
    """가짜 UFS. reads·programs 는 받은 명령 수, fail_after 는 program 몇 번 뒤 USB 가 끊기는지."""

    def __init__(self):
        self.luns = {lun: make_lun(lun, parts) for lun, parts in LUNS.items()}
        self.chip, self.programs, self.fail_after = CHIP, 0, None
        self.read_buf, self.prog = b'', None

    def offset(self, lun, name):
        start = 6
        for n, size in LUNS[lun]:
            if n == name:
                return start, size
            start += size


def fake_edl(device):
    class EP:
        def read(self, n, timeout=None):
            data, device.read_buf = device.read_buf[:n], device.read_buf[n:]
            return data

    class UsbClass:
        def __init__(self, portconfig=None, loglevel=None):
            self.EP_IN, self.backend, self.timeout = EP(), None, None
            self.device = types.SimpleNamespace(product=f'QUSB__BULK_CID:0000_SN:{device.chip.upper()}')

        def connect(self):
            assert self.backend == 'fake-backend', 'common.usb_backend() 를 써야 한다'
            return True

        def write(self, data):
            if device.prog and data and not bytes(data).startswith(b'<?xml'):
                lun, off, left = device.prog
                assert len(data) <= left
                device.luns[lun][off:off + len(data)] = data
                device.prog = [lun, off + len(data), left - len(data)]
            return True

        def close(self):
            pass

    class sahara:
        class sahara_mode:
            SAHARA_MODE_MEMORY_DEBUG = 2

        def __init__(self, cdc, loglevel=None):
            self.programmer = None

        def connect(self):
            return 'sahara', {'mode': 0}

        def cmd_info(self):
            return True

        def upload_loader(self):
            return 'firehose'

    class firehose:
        @staticmethod
        def cfg():
            return types.SimpleNamespace(MemoryName='ufs', SkipWrite=0, SECTOR_SIZE_IN_BYTES=S,
                                         MaxPayloadSizeToTargetInBytes=3 * S)

        def __init__(self, cdc, xml, cfg, *args):
            self.cdc, self.cfg = cdc, cfg
            self.xml = types.SimpleNamespace(getresponse=lambda d: {'value': 'ACK'})

        def connect(self):
            return True

        def configure(self, level):
            return True

        def wait_for_data(self):
            return b''

        def cmd_getstorageinfo_string(self):
            raise RuntimeError('가짜 기기는 저장장치 정보가 없다')

        def xmlsend(self, cmd, skip=False):
            self.cdc.write(bytes(cmd, 'utf-8') if isinstance(cmd, str) else cmd)   # 실제 xmlsend 와 같게
            get = lambda k: int(re.search(k + r'="(\d+)"', cmd).group(1))
            lun, start, n = get('physical_partition_number'), get('start_sector'), get('num_partition_sectors')
            if '<read ' in cmd:
                device.read_buf = bytes(device.luns[lun][start * S:(start + n) * S])
            elif '<program ' in cmd:
                device.programs += 1
                if device.fail_after is not None and device.programs > device.fail_after:
                    raise OSError(5, 'Input/Output Error')
                device.prog = [lun, start * S, n * S]
            return True, {'value': 'ACK'}

    modules = {
        'edl': types.ModuleType('edl'), 'edl.Library': types.ModuleType('edl.Library'),
        'edl.Library.usblib': types.SimpleNamespace(UsbClass=UsbClass),
        'edl.Library.sahara': types.SimpleNamespace(sahara=sahara),
        'edl.Library.firehose': types.SimpleNamespace(firehose=firehose),
        'edl.Library.xmlparser': types.SimpleNamespace(xmlparser=lambda: None),
    }
    return modules


class Gen2Test(unittest.TestCase):
    def setUp(self):
        if not (Path(g2_backup.__file__).parent / 'cache/firehose.elf').exists():
            self.skipTest('firehose.elf 가 없습니다. python tf.py setup 을 먼저 실행하세요.')
        self.tmp = Path(tempfile.mkdtemp())
        self.device = Device()
        self.saved_modules = {k: sys.modules.get(k) for k in fake_edl(self.device)}
        sys.modules.update(fake_edl(self.device))
        self.saved = (common.usb_backend, common.wait_steady, tf.HERE, make_restore.HERE)
        common.usb_backend = lambda: 'fake-backend'
        common.wait_steady = lambda *a, **k: None
        tf.HERE = make_restore.HERE = self.tmp

    def tearDown(self):
        common.usb_backend, common.wait_steady, tf.HERE, make_restore.HERE = self.saved
        for k, v in self.saved_modules.items():
            if v is None:
                sys.modules.pop(k, None)
            else:
                sys.modules[k] = v
        shutil.rmtree(self.tmp)

    def run_tf(self, *args):
        with redirect_stdout(io.StringIO()) as buf:
            tf.gen2(list(args), yes=True)
        return buf.getvalue()

    def make_install(self, backup):
        """build 대신 설치 폴더를 손으로 만든다 (Docker 없이). 실제 build 와 같은 plan.json 모양."""
        out = self.tmp / 'out' / 'install'
        out.mkdir(parents=True)
        writes, images = [], {}
        for name, lun in (('smraw', 0), ('vbmeta_b', 4), ('super', 0)):
            start, n = self.device.offset(lun, name)
            size = 1 if name == 'smraw' else n
            stock = bytes(self.device.luns[lun][start * S:(start + size) * S])
            images[name] = random.Random(name).randbytes(size * S)
            (out / f'{name}.img').write_bytes(images[name])
            writes.append(dict(file=f'{name}.img', partition=name, lun=lun, start=start, sectors=size,
                               sha256=g2_backup.hashlib.sha256(images[name]).hexdigest(),
                               stock_sha256=None if name == 'super' else g2_backup.hashlib.sha256(stock).hexdigest()))
        for name in ('metadata', 'userdata'):
            start, n = self.device.offset(0, name)
            writes.append(dict(erase=name, lun=0, start=start, sectors=min(n, 16)))
        (out / 'plan.json').write_text(json.dumps(dict(model='PLF20WH', backup=str(backup), writes=writes)))
        return out, images

    def test_backup_install_resume_restore(self):
        stock = {lun: bytes(d) for lun, d in self.device.luns.items()}
        text = self.run_tf('backup')
        self.assertIn('ALL_BACKUP_FILES_VERIFIED', text)
        self.assertEqual(self.device.programs, 0, '백업은 쓰지 않는다')
        backup = next((self.tmp / 'gen2/backups').iterdir())
        manifest = json.loads((backup / 'manifest.json').read_text(encoding='utf-8'))
        self.assertTrue(manifest['full_backup_complete'])
        self.assertIn('python tf.py gen2 restore', (backup / 'README.md').read_text(encoding='utf-8'))

        out, images = self.make_install(backup)
        self.device.fail_after = 3                          # 쓰는 도중 USB 가 끊긴다
        with self.assertRaises(OSError):
            self.run_tf('install', str(out))
        self.device.fail_after = None
        self.run_tf('install', str(out))                    # 다시 실행하면 이어서 쓴다
        self.assertIn('ALL_WRITES_VERIFIED', self.run_tf('install', str(out)))
        luns = self.device.luns
        for name, lun in (('smraw', 0), ('vbmeta_b', 4), ('super', 0)):
            start, _ = self.device.offset(lun, name)
            self.assertEqual(bytes(luns[lun][start * S:start * S + len(images[name])]), images[name], name)
        for name in ('metadata', 'userdata'):
            start, n = self.device.offset(0, name)
            self.assertEqual(bytes(luns[0][start * S:(start + min(n, 16)) * S]), bytes(min(n, 16) * S), name)
        for lun in (1, 2, 3, 5):
            self.assertEqual(bytes(luns[lun]), stock[lun], f'LUN{lun} 은 그대로')

        self.run_tf('restore', str(out), '--with-userdata')
        for lun in range(6):
            self.assertEqual(bytes(luns[lun]), stock[lun], f'되돌린 뒤 LUN{lun} 이 순정과 같다')

    def test_refusals_and_guard(self):
        self.run_tf('backup')
        backup = next((self.tmp / 'gen2/backups').iterdir())
        out, _ = self.make_install(backup)
        before = {lun: bytes(d) for lun, d in self.device.luns.items()}

        self.device.chip = 'feedface'
        with self.assertRaisesRegex(SystemExit, '백업한 기기가 아닙니다'):
            self.run_tf('install', str(out))
        self.device.chip = CHIP
        start, _ = self.device.offset(0, 'smraw')
        self.device.luns[0][start * S] ^= 0xFF               # smraw 가 순정도 목표도 아닌 상태
        with self.assertRaisesRegex(SystemExit, '쓰기 전 값도 목표 값도 아닙니다'):
            self.run_tf('install', str(out))
        self.device.luns[0][start * S] ^= 0xFF
        self.assertEqual(self.device.programs, 0)
        self.assertEqual({lun: bytes(d) for lun, d in self.device.luns.items()}, before)

        with redirect_stdout(io.StringIO()):
            cdc, fh, _ = g2_backup.connect(out, writes=[(0, start, 1)])
        blocked = [
            f'<?xml version="1.0" ?><data><program SECTOR_SIZE_IN_BYTES="4096" num_partition_sectors="2" '
            f'physical_partition_number="0" start_sector="{start}" /></data>',          # 범위를 넘는 program
            '<?xml version="1.0" ?><data><erase SECTOR_SIZE_IN_BYTES="4096" num_partition_sectors="1" '
            'physical_partition_number="0" start_sector="0" /></data>',
            '<?xml version="1.0" ?><data><power value="reset" /></data>',
            b'\x00' * 4096,                                                              # XML 이 아닌 데이터
        ]
        for cmd in blocked:
            with self.assertRaises((RuntimeError, SyntaxError)):     # XML 이 아니면 ParseError(SyntaxError)
                cdc.write(cmd)
        ok = (f'<?xml version="1.0" ?><data><program SECTOR_SIZE_IN_BYTES="4096" num_partition_sectors="1" '
              f'physical_partition_number="0" start_sector="{start}" /></data>')
        cdc.write(ok)
        with self.assertRaisesRegex(RuntimeError, '선언한 것보다 많은'):
            cdc.write(b'\x00' * (S + 1))


class SharedBlockTest(unittest.TestCase):
    """build.check_shared 를 작은 ext4 이미지로 시험한다. Docker 가 필요하다."""

    def setUp(self):
        try:
            with redirect_stdout(io.StringIO()):
                common.docker_ready()
        except SystemExit as e:
            self.skipTest(str(e))
        self.work = Path(tempfile.mkdtemp())
        self.rc = random.Random(7).randbytes(6000)

    def tearDown(self):
        shutil.rmtree(self.work)

    def image(self, extra=None, link=False):
        src = self.work / 'src'
        shutil.rmtree(src, ignore_errors=True)
        (src / 'etc').mkdir(parents=True)
        (src / 'lib').mkdir()
        (src / 'etc/a.rc').write_bytes(self.rc)
        (src / 'lib/other.bin').write_bytes(random.Random(8).randbytes(9000))
        if extra:
            (src / 'lib/extra.bin').write_bytes(extra)
        cmd = 'rm -f /w/vendor_b.img; mke2fs -q -t ext4 -b 4096 -d /w/src /w/vendor_b.img 8M'
        if link:
            cmd = 'ln -s ../etc/a.rc /w/src/lib/link && ' + cmd
        build.docker([(self.work, '/w', 'rw')], cmd)
        shutil.rmtree(src)
        out = build.docker([(self.work, '/w', 'rw')], 'debugfs -R "blocks /etc/a.rc" /w/vendor_b.img 2>/dev/null')
        return {'etc/a.rc': [int(x) for x in out.split()]}

    def test_clean_and_symlink_pass(self):
        build.check_shared(self.work / 'vendor_b.img', self.work, self.image(link=True))
        self.assertEqual(sorted(p.name for p in self.work.iterdir()), ['vendor_b.img'])

    def test_same_block_in_other_file_refused(self):
        blocks = self.image(extra=b'x' * 4096 + self.rc[4096:])        # a.rc 의 마지막(덜 찬) 블록과 같은 블록
        with self.assertRaisesRegex(RuntimeError, 'etc/a.rc 의 블록 .* 을 lib/extra.bin 도 쓰고 있어'):
            build.check_shared(self.work / 'vendor_b.img', self.work, blocks)
        blocks = self.image(extra=self.rc[:4096])                       # a.rc 의 첫 블록과 같은 블록
        with self.assertRaisesRegex(RuntimeError, 'lib/extra.bin 도 쓰고 있어'):
            build.check_shared(self.work / 'vendor_b.img', self.work, blocks)

    def test_target_not_found_in_dump_refused(self):
        self.image()
        with self.assertRaisesRegex(RuntimeError, '고칠 파일을 찾지 못했습니다'):
            build.check_shared(self.work / 'vendor_b.img', self.work, {'etc/a.rc': [2047]})


if __name__ == '__main__':
    unittest.main()
