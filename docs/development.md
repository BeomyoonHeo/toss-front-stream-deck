# 개발자용

<a id="dev"></a>

## 폴더

| 폴더 | 내용 |
|---|---|
| `builder/` | 백업·설치 이미지 만들기·설치·되돌리기 도구. 소스는 `native/Tf`(C# .NET 9, 실행 파일 `tf.exe`·`tf`), 시험은 `native/Tf.Tests` 입니다. 그전 Python 판(`tf.py` 등)은 새 도구의 실기 확인이 끝나면 지웁니다 |
| `kiosk/` | 기기에서 도는 덱 앱 (Android, Kotlin) |
| `macos/` | Mac 프로그램 (Swift): 설정 앱 `TFDeck`, 백그라운드 프로그램 `TFDeckAgent`, 묶기 스크립트 `scripts/bundle.sh` |
| `windows/` | Windows 프로그램 (C# .NET 9, WPF): 설정 앱 `TFDeck`, 백그라운드 프로그램 `TFDeckAgent`, 설치 파일 `src/Setup`, 개발용 설치 스크립트 `scripts/install.ps1`. 층 나눔은 `macos/` 와 같습니다 |
| `dist/` | 만든 설치 파일(`TFDeck.dmg`, `TFDeckSetup.exe`)과 배포본(`dist/release/`). git 에 넣지 않습니다 |
| `scripts/` | 배포본을 만들어 GitHub Releases 에 올리는 `release.sh` |
| `install.sh`, `install.ps1` | Releases 에서 PC 프로그램과 덱 앱을 받아 설치하는 한 줄 설치 스크립트(Mac, Windows) |
| `protocol/` | 덱 앱과 PC 프로그램 사이 통신 규격과 예제 메시지 |
| `icon/` | 앱 아이콘 원본 `make.py`. Mac 에서 `python3 icon/make.py` 로 덱 앱(`mipmap-*`)·Mac(`AppIcon.icns`)·Windows(`windows/TFDeck.ico`) 아이콘을 다시 만듭니다(Chrome·Pillow 필요) |

## 버전

| 대상 | 버전을 적는 곳 | 빌드에서 쓰는 곳 |
|---|---|---|
| 덱 앱 | `kiosk/VERSION` | APK 의 versionName. versionCode 는 버전에서 계산합니다(4.1.2 → 40102) |
| Mac 프로그램 | `macos/VERSION` | `scripts/bundle.sh` 가 앱 Info.plist 에 넣습니다. 백그라운드 프로그램은 앱의 버전을 씁니다 |
| Windows 프로그램 | `windows/VERSION` | `Directory.Build.props` 가 모든 프로젝트와 설치 파일에 넣습니다. Windows 설정 → 앱 목록에도 나옵니다 |
| 설치 도구 | `builder/VERSION` | `native/Tf/Tf.csproj` 가 실행 파일에 넣습니다. `.\tf.exe --version` 으로 봅니다 |

- `주.부.수` 로 적습니다. 덱 앱·Mac·Windows 의 **앞자리는 통신 규격 번호(`protocol`)와 같습니다.** 규격 번호를 올리면 셋의 앞자리를 함께 올리고 뒤 두 자리는 0 으로 둡니다. 플랫폼마다 시험이 이것을 확인합니다.
- 규격은 그대로이고 기능을 더하면 가운데 자리를, 고치기만 하면 끝자리를 그 플랫폼만 올립니다. 설치 도구는 규격과 상관없이 따로 셉니다.
- 버전은 내보낼 때 올립니다. 커밋마다 올리지 않습니다.
- 태그는 `deck-v4.1.0`, `mac-v4.0.2`, `windows-v4.0.2`, `builder-v1.0.0` 처럼 대상 이름을 앞에 붙입니다.

## 배포

```bash
SIGN_IDENTITY=<40자리 값> scripts/release.sh deck mac windows             # dist/release/ 에 TFDeck.apk·TFDeck.dmg·TFDeckSetup.exe 를 만듭니다
SIGN_IDENTITY=<40자리 값> scripts/release.sh deck mac windows --publish   # 만든 뒤 태그를 붙여 GitHub Releases 에 올립니다
scripts/release.sh builder                                                # 설치 도구 tf.exe·tf-mac-arm64·tf-mac-x64·THIRD-PARTY-NOTICES.txt 를 만듭니다
```

- Mac 에서 실행합니다. 덱 앱은 서명 키 폴더와 Android SDK, Mac 프로그램은 [PC 프로그램 빌드](#build-pc) 의 준비물, Windows 프로그램과 설치 도구는 .NET 9 SDK 가 있어야 합니다. 설치 도구에는 덱 앱이 들어가지 않아 서명 키 없이 만들 수 있습니다. 올리려면 GitHub CLI 에 로그인합니다(`brew install gh`, `gh auth login`).
- 올릴 대상만 적습니다. 대상마다 `VERSION` 을 먼저 올리고 커밋합니다. 같은 버전의 태그가 있으면 멈춥니다.
- 커밋하지 않은 변경은 들어가지 않습니다. 지금 커밋을 임시 폴더에 꺼내 빌드합니다. 올릴 때는 그 커밋이 GitHub 의 `main` 에 있어야 합니다.
- 대상마다 Release 가 하나씩 생깁니다(제목 `덱 앱 4.0.0`, `Mac 4.0.0`, `Windows 4.0.0`, `설치 도구 1.0.0`). [설치 안내](install.md#host-setup)는 제목 `설치 도구` 와 파일 이름(`tf.exe`·`tf-mac-arm64`·`tf-mac-x64`)으로 찾게 안내하므로, 바꾸면 그 문서도 고칩니다. `tf kiosk` 는 `deck-v` 태그의 가장 최근 Release 에서 APK 를 받습니다. 한 줄 설치(`install.sh`·`install.ps1`)도 같은 태그 앞머리와 파일 이름(`TFDeck.apk`·`TFDeck.dmg`·`TFDeckSetup.exe`)으로 찾으므로, 바꾸면 두 스크립트도 고칩니다.
- `mac`·`windows` 만 적어도 덱 앱을 먼저 빌드해 Mac·Windows 설치 파일에 넣습니다. 설정 앱의 [덱 앱 업데이트](pc.md#deck-update)가 이것을 덱에 보내므로, 덱 앱도 같이 올릴 때는 `deck` 과 PC 프로그램을 같은 커밋에서 함께 냅니다.
- 덱 앱 글꼴은 모두 SIL Open Font License 1.1 입니다. 저작권 줄과 라이선스 전문을 `kiosk/app/src/main/assets/FONT-LICENSES.txt` 에 두고, 덱 앱·Mac·Windows 프로그램에 함께 넣습니다. 글꼴을 더하면 이 파일에도 적습니다. 빠뜨리면 덱 앱 시험이 실패합니다.

<a id="deck-signing"></a>

## 덱 앱 서명

- 배포용 APK(`assembleRelease`)는 `kiosk/signing/release.jks` 로 서명합니다. 비밀번호는 같은 폴더의 `release.properties` 에 있습니다. 이 폴더는 git 에 넣지 않습니다.
- 이 키를 잃어버리면 이미 설치된 덱에 새 버전을 덮어 설치할 수 없습니다. 두 파일을 저장소 밖에도 따로 보관합니다.
- 폴더가 있으면 debug APK 도 같은 키로 서명합니다. 그래서 release 로 고정한 덱에 개발 중인 debug 빌드를 데이터째 덮어 설치할 수 있습니다(1.5세대 실기에서 확인). 덮어 설치해도 adb 로 고정을 풀 수는 없습니다.
- 폴더가 없으면 release APK 는 서명 없이 만들어져 덱에 설치할 수 없고, debug APK 는 PC 마다 있는 debug 키로 서명합니다.

<a id="build-pc"></a>

## PC 프로그램 빌드

### Mac

설치 파일을 만들거나 직접 빌드해 설치하려면 Mac 에서 아래를 준비합니다(처음 한 번).

- macOS 14 이상, Xcode(Swift 6), Homebrew 의 `cmake`·`ninja`(`brew install cmake ninja`)가 필요합니다. 곡 정보를 읽는 도구를 받아 빌드할 때 씁니다.
- 앱 서명에 쓸 **Apple Development** 인증서가 있어야 합니다. Xcode → 설정 → 계정에서 Apple ID 를 넣으면 만들어집니다. 매번 같은 인증서로 서명해야 macOS 가 권한 허용을 기억합니다.

직접 빌드해 설치하거나 설치 파일을 만듭니다.

```bash
cd macos
security find-identity -v -p codesigning        # "Apple Development" 줄의 40자리 값을 복사합니다
SIGN_IDENTITY=<40자리 값> scripts/bundle.sh    # 빌드하고 서명해 ~/Applications/TFDeck.app 에 설치합니다
open ~/Applications/TFDeck.app
SIGN_IDENTITY=<40자리 값> scripts/bundle.sh --dmg   # 설치하지 않고 설치 파일 dist/TFDeck.dmg 를 만듭니다
```

`DECK_APK=<APK 경로>` 를 앞에 붙이면 그 덱 앱을 앱의 `Contents/Resources/DeckApp` 에 넣습니다(버전은 `kiosk/VERSION`). 넣지 않으면 덱 앱 업데이트가 나오지 않습니다. `scripts/release.sh` 는 늘 넣습니다.

직접 빌드한 앱(`~/Applications`)과 설치 파일로 넣은 앱(`/Applications`)은 같은 백그라운드 프로그램을 쓰므로 하나만 둡니다.

### Windows

설치 파일을 직접 만들려면 .NET 9 SDK(`winget install Microsoft.DotNet.SDK.9`, 설치한 뒤 PowerShell 을 새로 엽니다)가 필요하고, Mac 에서도 같은 명령으로 만들 수 있습니다.

```powershell
cd C:\tfdeck
dotnet publish windows\src\Setup -c Release      # dist\TFDeckSetup.exe 를 만듭니다 (약 75 MB, .NET 런타임 포함)
```

`-p:DeckApk=<APK 경로>` 를 더하면 그 덱 앱을 설치 폴더의 `DeckApp` 에 넣습니다(버전은 `kiosk/VERSION`). 넣지 않으면 덱 앱 업데이트가 나오지 않습니다. `scripts/release.sh` 는 늘 넣습니다.

개발 중에는 설치 파일 없이 바로 빌드해 설치할 수도 있습니다. **관리자 권한이 아닌** PowerShell 에서 `powershell -ExecutionPolicy Bypass -File windows\scripts\install.ps1` 을 실행합니다.

<a id="build-tool"></a>

## 설치 도구 빌드

```bash
cd builder
dotnet publish native/Tf -r osx-arm64 -o .     # builder/tf 를 만듭니다. Intel Mac 은 osx-x64, Windows 는 win-x64(tf.exe)
```

- .NET 9 SDK 가 필요합니다. 결과는 .NET 런타임과 libusb 가 들어 있는 실행 파일 하나입니다(약 18 MB). 다른 운영체제용도 같은 PC 에서 만들 수 있습니다.
- 데이터 폴더는 실행 파일이 있는 폴더입니다. `builder` 에 내보내면 저장소의 `builder/backups`·`builder/gen2/backups` 등을 그대로 쓰고, 덱 앱은 `kiosk` 에서 직접 만든 APK(release, debug 순)를 먼저 찾습니다. Mac 은 파일 이름의 대소문자를 가리지 않아 `Tf` 폴더와 `tf` 파일이 한 폴더에 있을 수 없으므로, 소스는 `native` 아래에 둡니다.
- libusb 는 빌드할 때 PyPI 의 `libusb-package` 1.0.30.1 에서 받아 해시를 확인하고 실행 파일에 넣습니다. 실행 파일 옆에 `libusb-1.0.dll`(Windows)·`libusb-1.0.dylib`(Mac)를 두면 그것을 씁니다. 라이선스는 `native/Tf/THIRD-PARTY-NOTICES.txt` 에 적고 배포본에 함께 올립니다.
- `build` 는 다른 프로그램 없이 이미지를 직접 만듭니다. GSI 압축(.xz, .7z)은 SharpCompress(MIT)로 풀고, sparse·ext4·super·boot·vbmeta 는 `native/Tf` 의 `Sparse.cs`·`Ext4.cs`·`Lp.cs`·`BootImage.cs`·`Avb.cs` 가 읽고 씁니다.

## 시험

```powershell
dotnet test builder\native\Tf.Tests     # Mac: dotnet test builder/native/Tf.Tests
```

- 설치 도구 시험은 가짜 기기로 1·1.5세대 MaskROM, 2세대 Sahara·Firehose, 덱 앱 설치(adb)의 백업·설치·되돌리기 흐름을 확인합니다. 실제 기기는 필요 없습니다. Rockchip 로더와 EDL 프로그램은 `builder/tools`·`builder/gen2/cache` 에 받아 둔 것을 쓰므로 `builder` 에서 `tf setup` 을 먼저 실행해 둡니다. 없으면 그 시험은 건너뜁니다. 이미지 형식 시험 일부는 결과를 예전 도구(lpmake, avbtool, mke2fs·e2fsck·debugfs)와 맞춰 봅니다. 예전 도구는 Docker 컨테이너에서 돌리므로 Docker 가 없으면 그 시험만 건너뜁니다. 설치 도구는 Docker 를 쓰지 않습니다.
- 덱 앱은 Android Studio 에서 `kiosk` 의 테스트를 실행합니다.
- Mac 프로그램은 `cd macos; swift test` 로 시험합니다.
- 한 줄 설치는 `TFDECK_RELEASES` 에 releases API 대신 읽을 주소(가짜 목록, Mac 은 `file://` 도 됨)를 주면 그 목록으로 설치합니다.
- Windows 프로그램은 `cd windows; dotnet test tests\Tests.csproj` 로 시험합니다. .NET 9 SDK 가 있는 Mac 에서도 돕니다. Windows 전용인 `WinSystem`·설정 앱·백그라운드 프로그램은 Mac 에서 빌드만 됩니다.
- Mac 백그라운드 프로그램만 터미널에서 띄울 수 있습니다: `swift run TFDeckAgent --pair`(터미널에서 페어링), `--idle 파일 --idle-after 초`, `--idle off`, `--update-deck`(연결되면 덱 앱 업데이트를 누른 것처럼 보냄). `--update-deck` 은 앱 안의 `Contents/MacOS/TFDeckAgent` 를 직접 띄워야 그 앱에 든 덱 앱을 찾습니다. 앱으로 설치한 것이 떠 있으면 설정(⌘,) → 일반에서 먼저 끕니다. 이렇게 띄우면 곡 정보 도구가 없어 음악 위젯에 곡 정보가 나오지 않습니다.
- Mac 설정 앱을 `TFDECK_SNAPSHOT=/tmp/창.png ~/Applications/TFDeck.app/Contents/MacOS/TFDeck` 로 띄우면 4초 뒤 떠 있는 창을 그림으로 남깁니다(화면 녹화 권한 없이 확인할 때). `TFDECK_SNAPSHOT_OPEN=popover`·`picker`·`idle` 을 더하면 키 정보 창, 빈칸 고르기 창, 대기 화면 탭을 연 채로 남깁니다. `settings-general`·`settings-connection`·`settings-diagnostics` 는 설정 창의 그 탭을, `onboarding-0`부터 `onboarding-4` 는 처음 설정 안내의 그 단계를, `help-글이름`(예: `help-p-notfound`) 은 도움말의 그 글을 엽니다. `TFDECK_SNAPSHOT_AFTER=초` 로 기다리는 시간을 바꿉니다.
- Windows 설치 파일 `TFDeckSetup.exe` 는 .NET Framework 4.8(Windows 10·11 에 들어 있음)로 만든 작은 프로그램 뒤에, 런타임째 내보낸 설정 앱과 백그라운드 프로그램을 zip 으로 붙인 것입니다. 설치 폴더의 `Uninstall.exe` 는 zip 을 뺀 같은 프로그램이고, 붙은 것이 없으면 제거 프로그램으로 돕니다.
- Windows 백그라운드 프로그램은 `TFDeckAgent.exe` 로 띄우면 지키는 프로세스가 일하는 프로세스(`--work`)를 띄우고, 죽으면 다시 띄웁니다. 환경 변수 `TFDECK_DECK=주소:포트`(mDNS 대신 그 주소), `TFDECK_STORE=폴더`, 인자 `--idle 파일|off`·`--idle-after 초`·`--update-deck` 은 Mac 과 같습니다. 터미널 페어링(`--pair`)은 없습니다.
- Windows 설정 앱도 `$env:TFDECK_SNAPSHOT="$env:TEMP\창.png"; & "$env:LOCALAPPDATA\Programs\TFDeck\TFDeck.exe"` 로 띄우면 같은 방식으로 창을 그림으로 남깁니다. `TFDECK_SNAPSHOT_OPEN` 값도 Mac 과 같습니다. 끝나도 저절로 닫히지 않습니다.
- 키 배치 규칙은 `protocol/tools/arrange.py` 가 기준입니다. 이것으로 만든 `protocol/fixtures/arrange.json` 으로 덱 앱과 Mac 프로그램을 같이 시험합니다.
- 프레임 암호화도 같은 방식입니다. `protocol/tools/encryption.py`(`pip install cryptography` 필요)로 만든 `protocol/fixtures/encryption.json` 으로 두 쪽을 시험합니다.
- 미러링 예제(`mirror_frame.json`)의 영상은 모양만 맞춘 가짜라 디코더로 풀리지 않습니다. Mac 인코더가 만든 영상의 형식은 `MacSystemTests` 의 화면 미러링 인코딩 시험이 확인합니다.
- 기능을 바꾸거나 추가하면 README 와 docs/ 문서도 함께 고칩니다. 어느 코드가 어느 문서에 대응하는지는 [`CLAUDE.md`](../CLAUDE.md) 에 있습니다.
