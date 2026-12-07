"""tf.py kiosk 의 흐름(기기 확인 → 설치 → 기기 소유자 지정 → 앱 실행)을 가짜 adb 로 시험한다."""
import io
import json
import shutil
import stat
import sys
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import tf  # noqa: E402
import common  # noqa: E402

# state.json 의 devices·owner·accounts 대로 답하고, 받은 명령을 calls 에 남긴다.
FAKE_ADB = r'''#!PYTHON
import json, sys
path = sys.argv[0] + '.json'
state = json.load(open(path))
args = sys.argv[1:]
state['calls'].append(args)
out = ''
if args[:1] == ['devices']:
    out = 'List of devices attached\n' + ''.join(f'{s}\t{st} model:Fake\n' for s, st in state['devices'])
elif args[2:] == ['shell', 'dumpsys', 'device_policy']:
    out = f"Device Owner:\n    admin=ComponentInfo{{{state['owner']}/.Admin}}\n" if state['owner'] else 'No owner\n'
elif args[2:3] == ['install']:
    out = state.get('install') or 'Performing Streamed Install\nSuccess\n'
elif args[2:4] == ['shell', 'dpm']:
    if state['accounts']:
        out = 'java.lang.IllegalStateException: Not allowed to set the device owner because there are already some accounts on the device\n'
    else:
        state['owner'] = 'dev.tfdeck.kiosk'
        out = 'Success: Device owner set to package dev.tfdeck.kiosk\n'
json.dump(state, open(path, 'w'))
sys.stdout.write(out)
'''


@unittest.skipIf(common.WINDOWS, '가짜 adb 를 셸 스크립트로 만든다')
class KioskTest(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp())
        self.adb = self.tmp / 'adb'
        self.adb.write_text(FAKE_ADB.replace('PYTHON', sys.executable), encoding='utf-8')
        self.adb.chmod(self.adb.stat().st_mode | stat.S_IEXEC)
        self.apk = self.tmp / 'app-debug.apk'
        self.apk.write_bytes(b'apk')
        self.saved = common.adb_path
        common.adb_path = lambda: str(self.adb)

    def tearDown(self):
        common.adb_path = self.saved
        shutil.rmtree(self.tmp)

    def state(self, devices=(('EMU1', 'device'),), owner=None, accounts=False, install=None):
        Path(str(self.adb) + '.json').write_text(
            json.dumps(dict(devices=devices, owner=owner, accounts=accounts, install=install, calls=[])), encoding='utf-8')

    def calls(self):
        return [c[2:] for c in json.loads(Path(str(self.adb) + '.json').read_text(encoding='utf-8'))['calls'] if c[:1] == ['-s']]

    def run_kiosk(self):
        with redirect_stdout(io.StringIO()) as buf:
            tf.kiosk([str(self.apk)], yes=True)
        return buf.getvalue()

    def test_fresh_device(self):
        self.state()
        self.run_kiosk()
        self.assertEqual([c[:2] for c in self.calls()],
                         [['shell', 'dumpsys'], ['install', '-t'], ['shell', 'dpm'], ['shell', 'am']])
        self.assertIn(tf.KIOSK_ADMIN, self.calls()[2])

    def test_already_owner_reinstalls_without_dpm(self):
        self.state(owner='dev.tfdeck.kiosk')
        self.run_kiosk()
        self.assertEqual([c[:2] for c in self.calls()], [['shell', 'dumpsys'], ['install', '-t'], ['shell', 'am']])

    def test_refusals(self):
        for kwargs, message in (
                (dict(devices=()), 'adb 로 쓸 수 있는 기기가 없습니다'),
                (dict(devices=(('EMU1', 'unauthorized'),)), 'unauthorized'),
                (dict(devices=(('A', 'device'), ('B', 'device'))), '여러 대'),
                (dict(owner='com.other.mdm'), '다른 앱이 이미 기기 소유자'),
                (dict(accounts=True), '계정이 있으면')):
            self.state(**kwargs)
            with self.assertRaisesRegex(SystemExit, message):
                self.run_kiosk()
            if not kwargs.get('accounts'):                  # 계정이 있으면 지정을 시도했다가 거부된다
                self.assertNotIn(['install'], [c[:1] for c in self.calls()], '설치 전에 멈춰야 한다')

    def test_signature_mismatch(self):
        self.state(owner='dev.tfdeck.kiosk',
                   install='Failure [INSTALL_FAILED_UPDATE_INCOMPATIBLE: Package dev.tfdeck.kiosk signatures do not match]\n')
        with self.assertRaisesRegex(SystemExit, '서명 키가 다릅니다'):
            self.run_kiosk()

    def test_default_apk_prefers_release(self):
        self.state()
        release, debug = self.tmp / 'app-release.apk', self.tmp / 'app-debug.apk'
        saved = tf.KIOSK_APKS
        tf.KIOSK_APKS = [release, debug]
        try:
            self.assertIn('app-debug.apk', self.run_default())      # release 가 없으면 debug
            release.write_bytes(b'apk')
            self.assertIn('app-release.apk', self.run_default())
        finally:
            tf.KIOSK_APKS = saved

    def run_default(self):
        with redirect_stdout(io.StringIO()) as buf:
            tf.kiosk([], yes=True)
        return [line for line in buf.getvalue().splitlines() if line.startswith('== 설치')][0]

    def test_downloads_release_without_local_apk(self):
        self.state()
        apk = dict(name='TFDeck.apk', browser_download_url='https://example/deck-4.1.0', digest='sha256:ab')
        releases = [dict(tag_name='mac-v4.3.0', draft=False, prerelease=False, assets=[dict(name='TFDeck.dmg')]),
                    dict(tag_name='deck-v4.2.0', draft=True, prerelease=False, assets=[apk]),
                    dict(tag_name='deck-v4.1.0', draft=False, prerelease=False, assets=[apk])]
        got = []

        def download(url, dest, sha256=None):
            got.append((url, Path(dest).relative_to(tf.HERE).as_posix(), sha256))
            return self.apk
        with mock.patch.object(tf, 'KIOSK_APKS', [self.tmp / 'none.apk']), \
                mock.patch.object(tf.urllib.request, 'urlopen', lambda req, timeout: io.BytesIO(json.dumps(releases).encode())), \
                mock.patch.object(common, 'download', download):
            self.assertIn('app-debug.apk', self.run_default())       # 받은 파일을 설치한다
            got_before = list(got)
            releases[2]['tag_name'] = 'builder-v1.0.0'
            with self.assertRaisesRegex(SystemExit, '배포된 덱 앱이 없습니다'):
                self.run_default()
        self.assertEqual(got_before, [('https://example/deck-4.1.0', 'cache/kiosk/4.1.0/TFDeck.apk', 'ab')])

    def test_missing_apk(self):
        self.state()
        self.apk.unlink()
        with self.assertRaisesRegex(SystemExit, 'APK 가 없습니다'):
            self.run_kiosk()
        self.assertEqual(self.calls(), [])


if __name__ == '__main__':
    unittest.main()
