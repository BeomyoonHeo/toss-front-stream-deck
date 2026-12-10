# 문제 해결

도구가 낸 문구나 보이는 증상으로 찾습니다. 설치가 끝났는데 부팅이 안 되면 맨 아래 [순정으로 되돌리기](#recovery-row)를 봅니다.

<a id="recovery"></a>

## 증상별 확인

| 증상 | 확인할 것 |
|---|---|
| `tf.exe` 를 실행하면 "Windows의 PC 보호" 또는 차단됨 | 코드 서명이 없는 실행 파일이라 뜹니다. `Unblock-File .\tf.exe` 를 실행하고 다시 실행합니다. |
| `.\tf.exe` 를 입력하면 `인식되지 않습니다` | `tf.exe` 가 있는 폴더(`C:\tfdeck`)로 `cd` 했는지 확인합니다. 받은 파일 이름이 `tf (1).exe` 처럼 바뀌었으면 `tf.exe` 로 고칩니다. |
| Mac 에서 `./tf` 가 `permission denied` / "Apple 이 확인할 수 없습니다" | `chmod +x tf` 와 `xattr -c tf` 를 실행하고 다시 실행합니다([Mac 에서](install.md#host-mac)). |
| `로더 파일이 없습니다` / `adb 가 없습니다` | `tf.exe` 가 있는 폴더에서 1·1.5세대 백업은 `.\tf.exe setup gen1`, 2세대나 덱 앱 설치는 `.\tf.exe setup` 을 실행합니다. |
| `기기(Rockchip 2207:330c)가 없습니다` / `연결된 기기가 없습니다` | 충전 전용이 아닌 데이터 케이블인지, micro-USB 단자에 꽂았는지, 허브 대신 PC 본체 포트인지, Windows 라면 `setup` 으로 [USB 드라이버](install.md#usb-driver)를 설치했는지 확인합니다. |
| 초록불·검은 화면인데 USB 응답 없음 | 전원선·micro-USB 를 모두 뽑고 표시등이 꺼진 뒤 5초 기다렸다가 다시 진입합니다. |
| `기기를 열지 못했습니다` | 기기를 연결한 채로 `.\tf.exe setup gen1`(2세대는 `.\tf.exe setup`)을 다시 실행해 [USB 드라이버](install.md#usb-driver)를 붙입니다. `기기 연결이 끊겼습니다` 가 나오거나 드라이버가 이미 붙어 있는데도 나오면 전원선과 micro-USB 를 모두 뽑고 MaskROM·EDL 로 다시 연결합니다. |
| `관리자 권한을 허락하지 않아 USB 드라이버를 설치하지 못했습니다` | `setup` 을 다시 실행해 사용자 계정 컨트롤 창에서 **예** 를 누릅니다. 관리자 계정이 아니면 관리자 암호를 넣어야 합니다. |
| `드라이버를 넣지 못했습니다` / `USB 드라이버 카탈로그를 만들지 못했습니다` | 보안 프로그램이나 회사 정책이 드라이버 설치를 막았을 수 있습니다. [Zadig](install.md#usb-driver) 로 직접 설치해 봅니다. |
| `MaskROM 기기에 … 드라이버가 붙어 있어 로더를 올릴 수 없습니다` | 1·1.5세대에 libusb-win32 가 아닌 드라이버(WinUSB, Rockchip 드라이버의 Rockusb 등)가 붙어 있습니다. 기기를 연결한 채로 `.\tf.exe setup gen1` 을 실행해 libusb-win32 로 바꾼 뒤 MaskROM 으로 다시 연결합니다. |
| `1·1.5세대 USB 드라이버(libusb-win32)는 x64 Windows 에만 설치할 수 있습니다` | ARM Windows 나 32비트 Windows 입니다. 1·1.5세대 작업은 x64 Windows PC 나 Mac 에서 합니다. |
| `DDR 초기화 전송 실패` / `USB 로더 전송 실패` | 전원선과 micro-USB 를 모두 뽑고 5초 뒤 MaskROM 으로 다시 진입합니다. 쇼트를 뗀 뒤 다른 명령 없이 바로 `gen1 backup` 을 실행합니다. 포트와 케이블을 바꿔도 같으면 그 PC 의 USB 와 기기가 맞지 않는 것일 수 있으니 다른 PC(Mac 포함)에서 합니다. `0 바이트` 에서 멈췄다면 eMMC 읽기는 시작되지 않은 상태입니다. |
| 저장한 이미지의 크기 또는 `SHA-256` 이 다름 | `.partial` 폴더에서 실패한 이미지 이름을 확인합니다. PC 디스크 상태와 여유 공간을 확인하고 백업을 다시 실행합니다. |
| `저장장치 크기가 0 으로 읽힙니다` | 쇼트를 뗀 뒤 전원을 다시 넣고 MaskROM 부터 다시 합니다. |
| 화면에 "지우는 중" | 공장 초기화가 시작됐습니다. 초기화 버튼 대신 [기기 연결](install.md#usb-entry)의 방법을 씁니다. |
| `연결된 기기가 이 백업의 기기가 아닙니다` | 다른 기기가 연결됐습니다. 그 기기로 백업부터 다시 합니다. |
| 2세대 백업·설치 중 끊김 | EDL 로 다시 넣고 `gen2 backup --resume` 또는 같은 `install` 명령을 다시 실행합니다. |
| `기기 소유자 지정 실패` | 기기의 **설정 → 계정** 에서 계정을 모두 지우고 다시 실행합니다. |
| `설치 실패` 뒤에 `서명 키가 다릅니다` | 덱에 설치된 덱 앱과 다른 키로 서명한 APK 입니다. 배포용(release) APK 나 서명 키가 있는 PC 에서 만든 APK 를 씁니다. 키가 다른 앱으로 바꾸려면 [고정 풀기](install.md#unpin) 방법으로 고정을 풀고 덱 앱을 지운 뒤 다시 설치합니다. |
| `배포된 덱 앱을 찾지 못했습니다` | PC 의 인터넷 연결을 확인합니다. 인터넷 없이 설치하려면 다른 PC 에서 [Releases](https://github.com/BeomyoonHeo/toss-front-stream-deck/releases) 의 `TFDeck.apk` 를 받아 와 `.\tf.exe kiosk <APK 경로>` 로 줍니다. |
| `배포된 덱 앱이 없습니다` | 아직 배포된 덱 앱이 없습니다. [APK 만들기](install.md#apk) 로 직접 만들어 설치합니다. |
| `다른 앱이 이미 기기 소유자입니다` | 다른 앱이 덱을 관리하고 있습니다. 덱을 공장 초기화한 뒤 계정 없이 설정을 끝내고 다시 실행합니다. |
| `배포된 Mac 프로그램이 없습니다` / `배포된 Windows 프로그램이 없습니다` | 아직 배포된 PC 프로그램이 없습니다. [PC 프로그램 빌드](development.md#build-pc) 로 직접 만들어 설치합니다. |
| `adb 기기가 여러 대입니다` | 덱 말고 USB 디버깅을 켠 휴대전화 등이 함께 연결돼 있습니다. 덱만 남기고 다시 실행합니다. |
| <a id="recovery-row"></a>설치 뒤 부팅이 안 됨 | [1·1.5세대 되돌리기](install.md#gen1-restore) 또는 [2세대 되돌리기](install.md#gen2-restore)로 순정으로 되돌립니다. |
| Mac 설정 앱에 `덱 연결이 꺼져 있어요` | `덱 연결 켜기` 를 누릅니다. 그래도 안 되면 **시스템 설정 → 일반 → 로그인 항목** 에서 TF Deck 을 허용합니다. |
| Mac 설정 앱에 덱이 보이지 않음 / `덱 찾는 중` 에서 넘어가지 않음 | 덱과 Mac 이 같은 Wi-Fi 인지, **시스템 설정 → 개인정보 보호 및 보안 → 로컬 네트워크** 에서 `TFDeckAgent` 가 켜져 있는지 확인합니다. 설정 → 진단 탭에서 막힌 곳과 최근 연결 기록을 봅니다. 같은 Wi-Fi 인데도 안 보이면 설정 → 연결의 **주소 직접 입력** 을 씁니다. |
| 주소 직접 입력에서 `응답이 없어요` | 덱 메뉴(왼쪽 손잡이)에 나온 주소를 그대로 넣었는지, 덱 앱이 떠 있는지, 같은 Wi-Fi 인지 확인합니다. |
| 주소 직접 입력에서 `앞자리 버전이 달라요` / 연결 기록에 `앞자리 버전이 다름` | 덱 메뉴의 덱 앱 버전과 설정 → 진단의 Mac 프로그램 버전을 비교합니다. 덱 앱이 낮으면 보통 [덱 앱 업데이트](pc.md#deck-update)가 나오는데, 이 문구가 나오면 덱 앱이 그 기능보다 옛것이니 `.\tf.exe kiosk` 로 한 번 다시 설치합니다. Mac 프로그램이 낮으면 `TFDeck.dmg` 또는 `scripts/bundle.sh` 로 새로 설치합니다. 덱 메뉴에 버전이 없으면 덱 앱이 4.0.0 보다 옛것입니다. |
| 연결 상태에 `덱 앱 업데이트 필요` / 덱 화면에 `덱 앱을 업데이트해 주세요` | PC 프로그램이 덱 앱보다 새 통신 규격을 씁니다. 설정 → 연결의 **덱 앱 업데이트** 를 누릅니다. |
| 연결 기록에 `덱 앱이 이 Mac 프로그램보다 새것` / `덱 앱이 이 PC 프로그램보다 새것` | PC 프로그램을 새 버전으로 설치합니다. |
| 덱 앱 업데이트에 `덱이 10초 동안 답하지 않았어요` | 덱 앱이 덱 앱 업데이트 기능보다 옛것입니다. `.\tf.exe kiosk` 나 [한 줄 설치](pc.md#one-line)로 덱 앱을 한 번 USB 로 다시 설치합니다. |
| 덱 앱 업데이트에 `덱에 다른 서명 키로 만든 덱 앱이 있어요` | 덱 앱을 직접 빌드해 넣어 서명 키가 다릅니다. 배포된 덱 앱을 USB 로 다시 설치합니다. 위의 `서명 키가 다릅니다` 줄과 같습니다. |
| 덱의 화면 미러링에 `Mac에서 화면 기록을 허용해 주세요` | **시스템 설정 → 개인정보 보호 및 보안 → 화면 및 시스템 오디오 녹음** 에서 `TFDeckAgent` 를 켭니다. 켠 뒤에도 목록이 나오지 않으면 설정(⌘,) → 일반에서 덱 연결을 껐다 켭니다. |
| 끊김 알림을 켰는데 알림이 오지 않음 | **시스템 설정 → 알림 → TF Deck** 에서 알림을 허용합니다. 설정 → 진단의 최근 연결 기록에 `알림 못 보냄` 과 까닭이 남습니다. |
| `TFDeckSetup.exe` 를 열면 "Windows의 PC 보호" | 설치 파일에 코드 서명이 없어서 뜹니다. **추가 정보 → 실행** 을 누릅니다. |
| Mac 에서 TFDeck 을 열면 "Apple 이 확인할 수 없습니다" | 공증을 받지 않은 앱이라 뜹니다. **완료** 를 누르고 **시스템 설정 → 개인정보 보호 및 보안** 의 **그래도 열기** 를 누릅니다. |
| `install.ps1` 이 `.NET 9 SDK 가 없습니다` | `winget install Microsoft.DotNet.SDK.9` 로 설치하고 PowerShell 을 새로 열어 다시 실행합니다. |
| `install.ps1` 이 `관리자 권한이 아닌 PowerShell 창에서 실행해 주세요.` | 시작 메뉴에서 PowerShell 을 그냥 열어(관리자로 실행 아님) 다시 실행합니다. |
| Windows 설정 앱에 `덱 연결이 꺼져 있어요` | 설정 → 일반에서 덱 연결을 켭니다. 켜지지 않으면 **Windows 설정 → 앱 → 시작 프로그램** 에서 TF Deck 을 켭니다. |
| Windows 설정 앱에 덱이 보이지 않음 | 덱과 PC 가 같은 공유기에 있는지, 설정 → 진단의 네트워크 프로필이 **개인** 인지 확인합니다. 공용이면 **Windows 설정 → 네트워크 및 인터넷 → Wi-Fi(또는 이더넷) → 속성** 에서 개인 네트워크로 바꿉니다. 그래도 안 보이면 설정 → 연결의 **주소 직접 입력** 을 씁니다. |
| Windows 연결 기록에 `앞자리 버전이 다름` | 덱 메뉴의 덱 앱 버전과 설정 → 진단의 Windows 프로그램 버전을 비교합니다. 덱 앱이 낮은데 [덱 앱 업데이트](pc.md#deck-update)가 나오지 않으면 `.\tf.exe kiosk` 로 한 번 다시 설치합니다. Windows 프로그램이 낮으면 `TFDeckSetup.exe` 로 새로 설치합니다. |
| Windows 에서 끊김 알림이 오지 않음 | **Windows 설정 → 시스템 → 알림** 에서 알림과 TF Deck 을 켭니다. 설정 → 진단의 최근 연결 기록에 `알림 못 보냄` 과 까닭이 남습니다. |

<a id="gen1-usb-diagnosis"></a>

## 1·1.5세대 USB 진단

```powershell
.\tf.exe gen1 diagnose
```

단말 한 대를 연결하고 실행합니다. 포트 경로, Windows에서 현재 적용된 드라이버, 표준 USB 요청(`GET_DESCRIPTOR`)의 결과, 로더 해시를 표시합니다. MaskROM 은 `GET_CONFIGURATION`·`GET_STATUS` 에 답하지 않고 굳어서 그 뒤 로더 전송이 실패하므로 이 두 요청은 보내지 않습니다. Windows 드라이버 서비스가 `libusb0` 이 아니면(`WinUSB`, `Rockusb` 등) 그 포트에 연결한 채로 `setup gen1` 을 다시 실행해 libusb-win32 로 바꿉니다. 포트를 바꾸면 Windows가 예전 드라이버를 다시 선택할 수 있습니다.

표준 요청부터 실패하면 같은 포트에서 케이블만 바꿔 재시험합니다. 다음으로 연결 경로의 `USBROOT` 앞부분이 달라지는 포트나 다른 PC에서 같은 케이블과 단말로 비교합니다. 같은 경로에서 끝의 `USB(...)` 번호만 바뀌면 같은 호스트 컨트롤러입니다. 표준 요청은 되고 로더에서만 실패하면 두 시험의 단계와 로더 해시를 비교합니다.

Windows 64비트에서 `Pipe error`의 커널 원인 코드를 보려면 전원을 다시 넣어 MaskROM에 진입합니다. 핀셋을 뗀 뒤 `tf.exe` 가 있는 폴더에서 다음 명령을 실행합니다. `--probe-loader`는 RAM 로더를 보내고 저장장치 정보를 확인합니다. eMMC 이미지를 읽거나 쓰지는 않습니다. [Microsoft USB 이벤트 추적 안내](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/how-to-capture-a-usb-event-trace)

```powershell
$name = 'tossfront-usb-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
$trace = Join-Path $PWD "tools\$name.etl"
logman start $name -p Microsoft-Windows-USB-UCX 0x43 0xFF -o $trace -ets
if ($LASTEXITCODE -eq 0) {
    try { .\tf.exe gen1 diagnose --probe-loader --yes }
    finally { logman stop $name -ets }
    .\tf.exe gen1 trace $trace
}
```

`logman`에서 액세스가 거부되면 관리자 PowerShell에서 다시 실행합니다. `gen1 trace`는 전송이 끝난 바이트 수와 `XACT_ERROR`, `STALL_PID` 등의 USB 상태를 표시합니다. 로더 요청이 기록되지 않은 추적에는 다른 USB 기기의 표준 요청도 포함될 수 있습니다.

확인한 Windows PC(AMD B650)에서는 표준 요청과 DDR 로더의 첫 전송이 모두 `0xC0000011`(`XACT_ERROR`)로 끝났습니다. 같은 기기와 케이블은 Mac 에서 정상이었습니다. WinUSB 경로에서 libusb가 표시하는 `Pipe error`만으로는 장치가 요청을 거절했는지 판단할 수 없습니다. [Windows USB 상태 설명](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/how-to-recover-from-usb-pipe-errors) [libusb Windows 오류 매핑](https://github.com/libusb/libusb/blob/v1.0.30/libusb/os/windows_common.c#L3570-L3584)
