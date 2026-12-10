# 설치 안내

토스 프론트에 LineageOS 와 덱 앱을 설치하는 순서입니다. 명령은 Windows PowerShell 기준이고, Mac 은 [Mac 에서](#host-mac) 를 봅니다. 처음이면 [README](../README.md) 의 그림부터 봅니다.

![설치 3단계](images/install-steps.svg)

> [!WARNING]
> 설치하면 결제 기능과 기기의 앱·데이터가 지워집니다. 시작하기 전에 이 도구로 본인 기기의 전체 백업을 받으세요.

### 목차

1. [설치 순서](#order)
2. [설치 OS·변경 영역](#os-and-partitions)
3. [PC 준비](#host-setup)
4. [기기 연결 (MaskROM·EDL)](#usb-entry)
5. [1·1.5세대 설치](#gen1)
6. [2세대 설치](#gen2)
7. [덱 앱 설치](#kiosk)

설치가 끝나면 [PC 와 연결](pc.md) 로 넘어갑니다. 막히면 [문제 해결](troubleshooting.md) 을 봅니다.

<a id="order"></a>

## 1. 설치 순서

### 공통 전제

- 모든 작업은 설치 도구 `tf.exe`(Mac 은 `tf`) 하나로 합니다. Python 이나 .NET 은 설치하지 않아도 됩니다. Windows·macOS 에서 같은 명령을 씁니다.
- 기기에 쓰는 명령은 쓸 내용을 먼저 보여 주고, `yes` 를 입력해야 진행합니다. 쓰기 전에 연결된 기기가 백업한 그 기기인지(시리얼·파티션 표) 확인하고, 다르면 아무것도 쓰지 않습니다.
- 설치 이미지는 **본인 기기의 백업**으로 만들고 그 기기에만 씁니다. 기기가 여러 대면 기기마다 백업부터 따로 합니다.
- 처음 진입은 기기를 직접 조작해야 합니다(패드 쇼트 또는 버튼). 화면이나 표시등이 아니라 `.\tf.exe check` 로 진입했는지 확인합니다.
- 1·1.5세대의 **초기화 버튼은 진입 방법이 아닙니다.** 누른 채 전원을 넣으면 묻지 않고 공장 초기화가 실행됩니다.
- 도구의 버전은 `.\tf.exe --version` 으로 봅니다. 명령을 실행할 때 첫 줄에도 나옵니다.

### 모델별 순서

| 모델 | 순서 |
|---|---|
| PLF00WH · PLF02WH | [PC 준비](#host-setup) → [MaskROM 연결](#maskrom) → [백업 → 이미지 만들기 → 설치](#gen1) → [덱 앱](#kiosk) → [PC 연결](pc.md) |
| PLF20WH | [PC 준비](#host-setup) → [EDL 연결](#edl) → [백업 → 이미지 만들기 → 설치](#gen2) → [덱 앱](#kiosk) → [PC 연결](pc.md) |
| 그 밖의 기기 (토스 터미널 PLT01WH 등) | 지원하지 않습니다. |

<a id="os-and-partitions"></a>

## 2. 설치 OS·변경 영역

### 1·1.5세대: LineageOS 18.1

- 이미지: `lineage-18.1-20240121-UNOFFICIAL-arm64_bvS` (AndyYan GSI). Google 앱은 없습니다.
- 순정 커널·vendor 를 그대로 씁니다.
- 바꾸는 영역
  - `uboot`: 서명된 673 U-Boot 로 바꿉니다.
  - `vbmeta`: 검증을 끕니다. 빌드마다 새 키를 씁니다.
  - `boot`: ramdisk 의 fstab 만 바꿉니다.
  - `super`: system 을 GSI 로 바꾸고 vendor 는 fstab 만 바꿉니다. odm 은 순정 그대로입니다.
  - `userdata`: 앞 129 MiB 를 지웁니다.
- 그대로 두는 영역: GPT, 초기 로더, trust, dtbo, recovery, misc 등 나머지

### 2세대: LineageOS 23.2

- 이미지: `LineageOS-23.2-20260524-GAPPS-EXT4-GSI` (MisterZtr GSI). Android 16, Google Play 포함
- 순정 커널·부트로더·vendor 를 그대로 쓰고 슬롯 B 로 부팅합니다.
- 바꾸는 영역
  - `smraw`: 첫 섹터의 디버그 설정 두 값을 바꿉니다.
  - `vbmeta_b`: 검증을 끕니다. 서명은 그대로 둡니다.
  - `super`: system_b 를 GSI 로 바꾸고 vendor_b 는 세 파일만 고칩니다. 응답 없는 지문 HAL 선언을 빼고, USB 기본 모드를 adb 로 두고, USB gadget HAL 을 끕니다.
  - `metadata`·`userdata`: 앞 64 MiB 를 지웁니다.
- 그대로 두는 영역: GPT, ABL·boot 등 부트로더 영역, 슬롯 A 전체

### 백업 범위

- 1·1.5세대: eMMC 처음부터 `super` 끝까지(약 3 GB). `userdata` 는 제외합니다. 모든 영역을 기기에서 두 번 읽어 대조하고 저장한 이미지의 크기와 SHA-256 도 확인합니다.
- 2세대: UFS LUN 0~5 전체(약 32 GB). 작은 파티션은 따로 다시 읽어 대조하고, 저장한 파일을 다시 읽어 확인합니다.
- 백업 폴더에는 기기 시리얼 같은 기기 고유 정보가 들어 있습니다. 다른 사람에게 보내거나 인터넷에 올리지 마세요.

<a id="host-setup"></a>

## 3. PC 준비

Windows 기준입니다. 명령은 **PowerShell** 에 입력합니다(시작 메뉴에서 "터미널" 또는 "PowerShell"). Mac 은 [맨 아래](#host-mac)를 보세요.

### 3-1. 설치 도구 받기

경로에 한글·공백이 없는 짧은 폴더에 둡니다. 아래는 `C:\tfdeck` 기준입니다. 백업과 설치 이미지도 이 폴더 안에 저장됩니다.

1. [Releases](https://github.com/BeomyoonHeo/toss-front-stream-deck/releases) 에서 제목이 `설치 도구` 로 시작하는 가장 최근 Release 를 엽니다.
2. `tf.exe` 를 받아 `C:\tfdeck` 폴더를 만들고 그 안에 둡니다.
3. PowerShell 에서 확인합니다.

```powershell
cd C:\tfdeck
Unblock-File .\tf.exe
.\tf.exe --version
```

`Unblock-File` 은 인터넷에서 받은 파일이라는 표시를 지웁니다. `TF 설치 도구` 와 버전이 나오면 됩니다.

### 3-2. 도구 준비

```powershell
cd C:\tfdeck
.\tf.exe setup gen1
```

`setup gen1` 은 1·1.5세대 백업에 필요한 Rockchip 로더만 받습니다. 2세대 작업이나 덱 앱 설치를 준비할 때는 `.\tf.exe setup` 을 실행합니다(EDL 프로그램, adb). Windows 에서는 [USB 드라이버](#usb-driver)도 함께 설치합니다. 받은 파일의 해시를 확인하고 끝에 `준비 완료` 가 나오면 됩니다. 다시 실행해도 괜찮습니다.

- 앞으로 `.\tf.exe ...` 명령은 모두 `C:\tfdeck` 에서 실행합니다. 명령 목록은 `.\tf.exe` 로 볼 수 있습니다.
- 디스크 여유 공간: 1·1.5세대 약 15 GB, 2세대 약 60 GB(백업만 32 GB)

<a id="usb-driver"></a>

### 3-3. USB 드라이버 설치 (Windows)

백업·설치·되돌리기는 기기를 MaskROM 또는 EDL 모드로 연결해 진행합니다. Windows 에서는 이 모드의 기기에 USB 드라이버가 필요합니다. 덱 앱 설치(adb)에는 필요 없습니다.

| 기기 | USB ID | 드라이버 |
|---|---|---|
| 1·1.5세대 MaskROM | `2207:330C` | **libusb-win32** |
| 2세대 EDL | `05C6:9008` | **WinUSB** |

1·1.5세대에 WinUSB 를 쓰면 안 됩니다. WinUSB 가 붙으면서 보내는 요청에 MaskROM 이 답하지 않고 멈춰서 로더를 올릴 수 없습니다.

3-2 의 `setup` 이 드라이버를 함께 설치합니다. 기기를 연결하기 전에 해 두면 연결하자마자 드라이버가 붙습니다.

1. `.\tf.exe setup gen1`(2세대는 `.\tf.exe setup`)을 실행합니다.
2. 사용자 계정 컨트롤 창이 뜨면 **예** 를 누릅니다. PowerShell 을 관리자 권한으로 열었으면 뜨지 않습니다.
3. `== USB 드라이버` 아래에 `준비됨`, `설치돼 있음`, `… 가 붙었습니다` 가운데 하나가 나오면 됩니다.

- `setup gen1` 은 1·1.5세대만, `setup` 은 2세대까지 설치합니다.
- Zadig 와 같은 방식으로 설치합니다. 드라이버에 서명할 인증서를 그 PC 에서 새로 만들어 신뢰 목록(신뢰할 수 있는 루트 인증 기관, 신뢰할 수 있는 게시자)에 넣고, 개인 키는 서명 뒤 바로 버립니다.
- libusb-win32 는 GitHub 공식 배포본에서 받습니다. libusb-win32 1.4.0.0(드라이버 GPL-3)의 `libusb0.sys` 와 libusbK 3.1.0.0(BSD)의 `libusbK.dll` 입니다. 받은 파일의 해시를 확인하고 `tools\libusb-win32` 에 둡니다. `libusbK.dll` 은 Zadig 처럼 `C:\Windows\System32` 에 복사됩니다.
- 1·1.5세대 드라이버는 x64 Windows 에만 설치할 수 있습니다.
- 기기를 연결한 채로 실행해도 됩니다. 다른 드라이버(1·1.5세대의 WinUSB·Rockusb, `Qualcomm HS-USB QDLoader 9008 (COM…)` 등)가 붙어 있던 기기는 드라이버를 바꾸는 동안 연결이 끊깁니다. `기기 연결이 끊겼습니다` 가 나오면 전원선과 micro-USB 를 모두 뽑고 5초 뒤 [세대별 연결 방법](#usb-entry)으로 다시 연결합니다.
- Zadig 로 이미 맞는 드라이버(1·1.5세대 libusb-win32, 2세대 WinUSB)를 붙인 기기는 그대로 둡니다.
- 자동 설치가 안 되면 [Zadig](https://zadig.akeo.ie) 로 직접 설치할 수 있습니다. MaskROM·EDL 로 연결하고 **Options → List All Devices** 를 켠 뒤, USB ID 로 기기를 골라 위 표의 드라이버로 **Install Driver** 를 누릅니다. 1·1.5세대는 이미 다른 드라이버가 붙어 있었다면 설치 뒤 MaskROM 으로 다시 연결합니다.

<a id="host-mac"></a>

### Mac 에서

- 설치 도구는 같은 Release 의 `tf-mac-arm64`(Apple 칩) 또는 `tf-mac-x64`(Intel) 를 받습니다. **터미널** 에서 아래처럼 `~/tfdeck` 폴더에 `tf` 라는 이름으로 두고 실행할 수 있게 합니다.

  ```bash
  mkdir -p ~/tfdeck && cd ~/tfdeck
  mv ~/Downloads/tf-mac-arm64 tf     # Intel Mac 은 tf-mac-x64
  chmod +x tf
  xattr -c tf                        # 인터넷에서 받은 파일이라는 표시를 지웁니다
  ./tf --version
  ```

- 이 문서의 `.\tf.exe` 는 `./tf` 로, `C:\tfdeck` 은 `~/tfdeck` 으로 바꿔 입력합니다.
- USB 드라이버는 필요 없습니다.

<a id="usb-entry"></a>

## 4. 기기 연결

### 기기별 하드웨어 준비

- PC 와는 기기 아래쪽 덮개 안의 **micro-USB(5핀) 데이터 단자**로 연결합니다. 전원선은 따로 꽂습니다.
- 시작하기 전에 전원선과 micro-USB 를 모두 뽑고, 표시등이 꺼진 뒤 5초 기다립니다. micro-USB 로 남은 전원 때문에 진입에 실패하는 일이 있습니다.
- 진입했는지는 PC 에서 확인합니다. 초록불·검은 화면만으로는 알 수 없습니다.
- Windows 는 연결하기 전에 `setup` 으로 [USB 드라이버](#usb-driver)를 설치해 둡니다.

```powershell
.\tf.exe check
```

`check` 는 USB 인식과 연결 모드를 표시합니다. Rockchip 기기가 인식되지만 백업이 시작되지 않으면 [USB 진단](troubleshooting.md#gen1-usb-diagnosis)으로 제어 전송을 확인합니다.

<a id="maskrom"></a>

### 1·1.5세대: MaskROM 으로 연결

본체를 분해하지 않고 **아래쪽 덮개만 엽니다.** 덮개 안에 5핀 USB 단자, 초기화 버튼, `BOOT`·`VCC_1V8` 패드가 있습니다. ([위치 사진](https://gall.dcinside.com/mgallery/board/view/?id=sunmitechnology&no=26))

1. 전원선과 micro-USB 를 모두 뽑고 5초 기다립니다.
2. `BOOT` 와 `VCC_1V8` 패드를 핀셋 등으로 이어(쇼트) 계속 유지합니다. 다른 지점(쉴드 캔, GND 등)으로 대신하지 않습니다.
3. micro-USB 를 PC 에 연결합니다.
4. 전원을 넣습니다.
   - 1.5세대(PLF02WH): USB-C 전원선을 꽂으면 켜집니다.
   - 1세대(PLF00WH): 전원선을 꽂아도 켜지지 않으면 쇼트를 유지한 채 전원 버튼을 누릅니다.
5. `.\tf.exe check` 에 `1·1.5세대 (Rockchip): MaskROM` 이 보이면 쇼트를 뗍니다.

`gen1` 명령은 시작할 때 로더를 기기 RAM 에 올립니다(저장장치에는 쓰지 않음). `쇼트를 뗐으면 Enter 를 누르세요` 가 나오면 쇼트가 떨어져 있는지 확인하고 Enter 를 누릅니다. 쇼트가 걸린 채 올리면 저장장치 크기가 0 으로 읽혀 처음부터 다시 해야 합니다.

- 로더가 한 번 올라가면 전원을 빼기 전까지 다음 명령(예: `backup` 다음 `install`)을 바로 이어서 쓸 수 있습니다.
- `install`·`restore` 가 끝나면 기기가 다시 시작합니다. 다른 작업을 하려면 MaskROM 부터 다시 합니다.
- 실패하면 전원을 모두 뺐다가 MaskROM 부터 다시 합니다.

<a id="edl"></a>

### 2세대: EDL 로 연결

이 프로젝트에서는 기기 한 대를 분해하지 않고 **아래쪽 덮개 안의 버튼**으로 EDL 에 들어갔습니다.

1. micro-USB(5핀)를 PC 에 연결해 둡니다.
2. USB-C 전원선을 뽑고 5초 기다립니다.
3. 아래쪽 덮개 안의 버튼을 누른 채 USB-C 전원선을 꽂고, **2~3초 안에** 버튼을 뗍니다. 화면은 꺼진 채로 있습니다.
4. `.\tf.exe check` 에 `2세대 EDL (05c6:9008): 1대` 가 보이면 됩니다.

- 버튼으로 들어가지 않으면 본체를 분해해 내부의 `BOOT` 와 `1V8` 패드를 쇼트하는 방법이 있습니다. ([분해·패드 사진](https://gall.dcinside.com/mgallery/board/view/?id=sff&no=1750496))
- 화면에 "지우는 중" 이 뜨면 공장 초기화가 시작된 것입니다. 버튼 대신 패드 방법을 쓰세요.
- `gen2` 명령은 시작 전에 연결이 30초 동안 끊기지 않는지 지켜봅니다. 그 사이 끊기면 2번부터 다시 합니다.
- **명령 하나가 끝나면 기기가 USB 에서 사라집니다.** 다음 `gen2` 명령 전에 다시 EDL 로 넣습니다.

<a id="gen1"></a>

## 5. 1·1.5세대 설치

### 5-1. 백업

MaskROM 으로 연결한 기기에서 읽기만 합니다.

```powershell
.\tf.exe gen1 backup
```

백업 중에는 `C:\tfdeck\backups\<날짜-시각>.partial\` 에 저장합니다. 기기를 두 번 읽은 값과 저장한 파일의 SHA-256 이 모두 같으면 `.partial` 이 빠진 폴더로 바뀌고 `완료` 가 표시됩니다. 중단된 폴더는 다음 `build` 나 `restore` 에 사용할 수 없습니다. 다시 백업하면 새 폴더에 저장합니다. 완료된 백업은 다른 디스크에도 복사해 둡니다.

### 5-2. 설치 이미지 만들기

기기는 필요 없습니다.

```powershell
.\tf.exe gen1 build
```

- 가장 최근 백업으로 `C:\tfdeck\out\` 에 이미지를 만듭니다. 처음에는 LineageOS 이미지(약 580 MB)를 내려받습니다.
- 다른 백업을 쓰려면 폴더를 붙입니다: `.\tf.exe gen1 build backups\<날짜-시각>`
- 설치용 U-Boot 의 서명이 이 기기의 키와 맞지 않으면 여기서 멈춥니다.

### 5-3. 설치

MaskROM 으로 연결한 기기에 씁니다.

```powershell
.\tf.exe gen1 install
```

1. 파일과 백업을 다시 확인하고, 연결된 기기가 백업한 그 기기인지 확인합니다.
2. 쓸 내용을 보여 주고 `yes` 입력을 기다립니다.
3. `uboot`·`vbmeta`·`boot`·`super` 를 쓰고 하나씩 다시 읽어 확인한 뒤, `userdata` 앞부분을 지웁니다.
4. 기기가 다시 시작합니다.

약 2분 뒤 LineageOS 설정 화면이 뜹니다. 언어와 Wi-Fi 를 설정하고 끝까지 진행한 뒤 [덱 앱 설치](#kiosk)로 넘어갑니다. **계정은 추가하지 않습니다.**

<a id="gen1-restore"></a>

### 5-4. 순정으로 되돌리기

MaskROM 으로 연결한 기기에 씁니다.

```powershell
.\tf.exe gen1 restore
```

백업의 순정 `uboot`·`vbmeta`·`boot`·`super` 를 다시 씁니다. 되돌린 뒤 순정 화면이 제대로 뜨지 않으면 데이터까지 지우는 옵션으로 다시 실행합니다.

```powershell
.\tf.exe gen1 restore --erase-userdata
```

<a id="gen2"></a>

## 6. 2세대 설치

### 6-1. 백업

EDL 로 연결한 기기에서 읽기만 합니다.

```powershell
.\tf.exe gen2 backup
```

- `C:\tfdeck\gen2\backups\<날짜-시각>\` 에 저장합니다. 30분 안팎 걸립니다.
- 끝에 `ALL_BACKUP_FILES_VERIFIED` 가 나오면 완료입니다.
- 도중에 USB 가 끊기면 EDL 로 다시 넣고 이어서 받습니다: `.\tf.exe gen2 backup --resume`

### 6-2. 설치 이미지 만들기

기기는 필요 없습니다.

```powershell
.\tf.exe gen2 build
```

LineageOS 23.2(약 1.2 GB)를 내려받아 `C:\tfdeck\gen2\out\<날짜-시각>\` 에 이미지를 만듭니다. 기기의 ABL 이 분석한 것과 다르면 여기서 멈춥니다.

### 6-3. 설치

EDL 로 연결한 기기에 씁니다.

```powershell
.\tf.exe gen2 install
```

- 쓸 영역을 보여 주고 `yes` 입력을 기다린 뒤, 백업한 그 기기인지 확인하고 씁니다. 쓴 곳을 다시 읽어 확인하며 10분 남짓 걸립니다.
- 끝에 `ALL_WRITES_VERIFIED` 가 나오면 완료입니다.
- 도중에 USB 가 끊기면 EDL 로 다시 넣고 **같은 명령을 다시 실행**합니다. 이미 쓴 곳은 확인만 하고 이어서 씁니다.

설치가 끝나면 USB-C 전원선을 뽑았다가 다시 꽂습니다(버튼은 누르지 않음). 약 2분 뒤 Google 설정 화면이 뜹니다.

- **Google 계정 추가는 건너뜁니다.** 계정이 있으면 덱 앱을 설치할 수 없습니다. 계정은 덱 앱을 설치한 뒤 추가합니다.
- 화면에 "USB 디버깅을 허용하시겠습니까?" 가 뜨면 허용을 누릅니다.

<a id="gen2-restore"></a>

### 6-4. 순정으로 되돌리기

EDL 로 연결한 기기에 씁니다.

```powershell
.\tf.exe gen2 restore
```

설치로 바뀐 영역을 백업 값으로 되돌립니다. `userdata` 는 앞부분만 지워 순정이 처음 상태로 시작하게 합니다.
백업 당시의 앱·데이터까지 되돌리려면 `--with-userdata` 를 붙입니다(약 20 GB 를 써서 오래 걸립니다).

<a id="kiosk"></a>

## 7. 덱 앱 설치

<a id="apk"></a>

### 7-1. APK 만들기

배포된 덱 앱을 쓰면 이 단계는 건너뜁니다. 7-3 의 `.\tf.exe kiosk` 나 [한 줄 설치](pc.md#one-line)가 받아 설치합니다.

덱 앱은 배포용(release)과 개발용(debug) 두 가지로 만들 수 있습니다. 덱에 고정한 뒤 푸는 방법이 다릅니다([고정 풀기](#unpin)).

1. Android Studio 를 설치합니다: `winget install -e --id Google.AndroidStudio`
2. 소스를 받습니다: `git clone https://github.com/BeomyoonHeo/toss-front-stream-deck.git C:\tfdeck\src` (Git 이 없으면 GitHub 페이지의 **Code → Download ZIP** 을 `C:\tfdeck\src` 에 풉니다.)
3. Android Studio 에서 `C:\tfdeck\src\kiosk` 폴더를 엽니다. SDK 를 받으라고 하면 따릅니다.
4. 배포용은 서명 키 폴더(`kiosk\signing`, [개발자용](development.md#deck-signing) 참고)가 있어야 만들 수 있습니다. 키가 있으면 **Build Variants** 창(**View → Tool Windows → Build Variants**)에서 `app` 을 `release` 로 바꿉니다. 키가 없으면 `debug` 그대로 둡니다.
5. **Build** 메뉴에서 APK 를 만듭니다. 버전에 따라 메뉴 이름이 `Build APK(s)` 또는 `Generate APKs` 입니다.
6. `C:\tfdeck\src\kiosk\app\build\outputs\apk\` 아래에 배포용은 `release\app-release.apk`, 개발용은 `debug\app-debug.apk` 가 생깁니다.

### 7-2. 기기 준비

- 설정 화면을 끝내고 Wi-Fi 에 연결합니다. 덱 앱은 Wi-Fi 로 PC 와 이어집니다.
- 기기에 계정(Google 등)이 없어야 합니다.
- 기기를 PC 에 USB 로 연결하고 `.\tf.exe check` 에 `adb 기기` 가 보이는지 확인합니다. 보이지 않으면 기기에서 **설정 → 휴대전화 정보 → 빌드 번호** 를 7번 눌러 개발자 옵션을 켜고, **USB 디버깅** 을 켭니다.

### 7-3. 설치

```powershell
.\tf.exe kiosk
```

PC 프로그램까지 한 번에 설치하려면 [PC 와 연결](pc.md#one-line) 의 한 줄 설치를 씁니다. 배포된 덱 앱과 PC 프로그램을 함께 설치하고, 아래와 같이 기기 소유자로 지정합니다.

- 덱 앱을 설치하고 **기기 소유자(Device Owner)** 로 지정한 뒤 실행합니다. 지정 전에 `yes` 를 묻습니다.
- APK 를 주지 않으면 [Releases](https://github.com/BeomyoonHeo/toss-front-stream-deck/releases) 에 배포된 가장 최근 덱 앱(`deck-v` 로 시작)을 `C:\tfdeck\cache\kiosk` 에 받아 설치합니다. 인터넷이 필요하고, 한 번 받은 것은 다시 받지 않습니다.
- 직접 만든 APK 는 경로를 줍니다: `.\tf.exe kiosk src\kiosk\app\build\outputs\apk\debug\app-debug.apk`
- 그 뒤로 기기는 덱 앱에 고정됩니다. 홈·최근 앱 버튼이 막히고, 다시 켜도 덱 앱이 뜹니다.
- 덱 화면에서 쓰는 방법은 [덱 사용법](deck.md) 에 있습니다.
- 앱을 고친 뒤 다시 설치할 때도 같은 명령을 씁니다.
- 처음 설치한 뒤에는 PC 프로그램에 든 새 덱 앱을 USB 없이 올릴 수 있습니다([덱 앱 업데이트](pc.md#deck-update)).

<a id="unpin"></a>

### 7-4. 고정 풀기

덱 앱 고정을 푸는 방법은 고정할 때 설치돼 있던 빌드에 따라 다릅니다.

- debug 빌드로 고정한 덱은 아래 명령으로 풉니다.
- release 빌드로 고정한 덱은 공장 초기화로만 풀립니다. 같은 서명 키로 만든 debug 빌드를 덮어 설치해도 풀리지 않습니다. Android 는 기기 소유자로 지정할 때 설치돼 있던 빌드만 봅니다.

```powershell
.\tools\platform-tools\adb.exe shell dpm remove-active-admin dev.tfdeck.kiosk/.lockdown.AdminReceiver
```
