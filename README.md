# 토스 프론트 스트림덱

토스 프론트(매장 계산대용 토스 결제 단말)에 LineageOS 를 설치하고 덱 앱을 올려, PC 용 스트림덱처럼 쓰는 프로젝트입니다.
덱 화면의 키를 누르면 Wi-Fi 로 연결된 PC 에서 앱 실행·볼륨 조절 같은 동작을 합니다.

- **PLF00WH (프론트 1세대) / 순정 빌드 799:** LineageOS 18.1 — [설치](#gen1)
- **PLF02WH (프론트 1.5세대) / 순정 빌드 799:** LineageOS 18.1 — [설치](#gen1)
- **PLF20WH (프론트 2세대) / ABL 2025-05-09:** LineageOS 23.2 (Google Play 포함) — [설치](#gen2)

설치한 뒤 [덱 앱](#kiosk)을 올리고 [PC 와 연결](#pc)합니다.

**설치하면 결제 기능과 기기의 앱·데이터가 지워집니다. 시작하기 전에 이 도구로 본인 기기의 전체 백업을 받으세요.**

### 목차

- [설치 순서](#order)
- [확인한 기종·범위](#devices)
- [설치 OS·변경 영역](#os-and-partitions)
- [PC 준비](#host-setup)
- [기기 연결 (MaskROM·EDL)](#usb-entry)
- [1·1.5세대 설치](#gen1)
- [2세대 설치](#gen2)
- [덱 앱 설치](#kiosk)
- [PC 와 연결](#pc)
- [장애 대응·복원](#recovery)
- [개발자용](#dev)

<a id="order"></a>

## 0. 설치 순서

### 공통 전제

- 모든 작업은 `builder` 폴더에서 `python tf.py <명령>` 하나로 합니다. Windows·macOS 에서 같은 명령을 씁니다.
- 기기에 쓰는 명령은 쓸 내용을 먼저 보여 주고, `yes` 를 입력해야 진행합니다. 쓰기 전에 연결된 기기가 백업한 그 기기인지(시리얼·파티션 표) 확인하고, 다르면 아무것도 쓰지 않습니다.
- 설치 이미지는 **본인 기기의 백업**으로 만들고 그 기기에만 씁니다. 기기가 여러 대면 기기마다 백업부터 따로 합니다.
- 처음 진입은 기기를 직접 조작해야 합니다(패드 쇼트 또는 버튼). 화면이나 표시등이 아니라 `python tf.py check` 로 진입했는지 확인합니다.
- 1·1.5세대의 **초기화 버튼은 진입 방법이 아닙니다.** 누른 채 전원을 넣으면 묻지 않고 공장 초기화가 실행됩니다.

### 모델별 순서

| 모델 | 순서 |
|---|---|
| PLF00WH · PLF02WH | [PC 준비](#host-setup) → [MaskROM 연결](#maskrom) → [백업 → 이미지 만들기 → 설치](#gen1) → [덱 앱](#kiosk) → [PC 연결](#pc) |
| PLF20WH | [PC 준비](#host-setup) → [EDL 연결](#edl) → [백업 → 이미지 만들기 → 설치](#gen2) → [덱 앱](#kiosk) → [PC 연결](#pc) |
| 그 밖의 기기 (토스 터미널 PLT01WH 등) | 지원하지 않습니다. |

<a id="devices"></a>

## 1. 확인한 기종·범위

### PLF02WH (1.5세대)

- 순정: Android 11, 빌드 799 (커널 `4.19.193-ab799`), Rockchip RK3399, eMMC 16 GB급, 화면 800×1280
- **확인:** 설치, 첫 부팅(약 2분), 설정 화면, Wi-Fi, 덱 앱 기기 소유자 지정·화면 고정, 재부팅 뒤 유지, Mac 과 Wi-Fi 연결(앱으로 설치한 백그라운드 프로그램 포함), Mac 설정 앱에서 편집한 결과가 덱에 반영됨, 덱에서 키 옮기기, 대기 화면(동영상), 끊긴 뒤 다시 연결(Mac 프로그램 강제 종료, Mac 잠자기·깨우기, Wi-Fi 끊김, 덱 재부팅), 프레임 서명을 넣은 통신 규격 v3 연결과 Mac 프로그램을 다시 띄운 뒤 재연결, 덱 메뉴 손잡이(열고 닫기, 끌어 옮기기, Wi-Fi 설정 다녀오기), 덱 메뉴의 이름·주소 표시, Mac 이 덱 주소를 직접 넣어 연결
- **확인 (Windows):** Windows 11 과 Wi-Fi 연결(통신 규격 v4 덱 앱). 자세한 범위는 [PC 와 연결](#pc)의 Windows 에 있습니다. 그 뒤 Mac 설정 앱의 **다른 덱으로 바꾸기** 로 Mac 에 다시 페어링했습니다(v4 로 빌드한 Mac 프로그램).
- **미확인:** 순정으로 되돌리기, v3 Mac 프로그램의 설정 앱에서 페어링, v3 에서 Mac 잠자기·Wi-Fi 끊김·덱 재부팅 뒤 재연결, 끊김 알림이 macOS 알림으로 뜨는 것

### PLF00WH (1세대)

- 순정: 빌드 799. 시험한 기기의 펌웨어는 1.5세대와 바이트 단위로 같았습니다.
- **확인:** 백업(두 번 읽어 대조), 설치에 쓰는 U-Boot 의 서명이 기기 키와 맞는지 확인
- **미확인:** 설치, 덱 앱, 되돌리기

### PLF20WH (2세대)

- 순정: Android 13, Qualcomm khaje, UFS 32 GB급, A/B 슬롯(활성 B, `boot_b` ab462), ABL 빌드 2025-05-09
- **확인 (기기 한 대):** 전체 백업, 설치, 첫 부팅, Google 설정 화면, Play 스토어 포함 확인
- **미확인:** 덱 앱, Google 로그인·Play 인증, 되돌리기
- 분석한 ABL 과 다른 기기(다른 펌웨어 빌드)는 `build` 단계에서 멈춥니다.

### 설치 도구

- 설치 도구는 Python(`builder/tf.py`)입니다. 가짜 기기 시험을 통과했고, Mac 에서 `setup`·`check`·`build` 를 실행했습니다. 2세대 `build` 결과는 실기에 기록해 부팅한 이미지와 해시가 같습니다.
- 위 실기 확인은 Python 으로 옮기기 전의 도구로 Mac 에서 했습니다.
- Python 도구로는 Mac 에서 1·1.5세대 한 대에 로더를 올리고 저장장치 정보를 읽는 것까지 확인했습니다. 백업 전체는 아직 실행하지 않았습니다.
- Windows 에서 1·1.5세대의 WinUSB 설치와 MaskROM 인식을 확인했습니다. 백업은 아직 성공한 적이 없습니다. 시험한 PC 한 대(AMD B650 메인보드)에서는 모든 USB 포트에서 DDR 초기화 로더의 첫 전송부터 실패했고, Rockchip 공식 RKDevTool 도 같은 단계에서 실패했습니다. 같은 기기와 케이블은 Mac 에서 정상이었습니다. 설치 이미지를 만들기 전에 `setup gen1` → `check` → `gen1 backup` 순서로 백업이 되는지 먼저 확인하세요.

<a id="os-and-partitions"></a>

## 2. 설치 OS·변경 영역

### 1·1.5세대: LineageOS 18.1

- 이미지: `lineage-18.1-20240121-UNOFFICIAL-arm64_bvS` (AndyYan GSI). Google 앱은 없습니다.
- 순정 커널·vendor 를 그대로 씁니다.
- **변경:** `uboot`(서명된 673 U-Boot), `vbmeta`(검증 끔, 빌드마다 새 키), `boot`(ramdisk 의 fstab 만 교체), `super`(system = GSI, vendor 는 fstab 만 교체, odm 은 순정), `userdata` 앞 129 MiB 지움
- **유지:** GPT, 초기 로더, trust, dtbo, recovery, misc 등 나머지

### 2세대: LineageOS 23.2

- 이미지: `LineageOS-23.2-20260524-GAPPS-EXT4-GSI` (MisterZtr GSI). Android 16, Google Play 포함
- 순정 커널·부트로더·vendor 를 그대로 쓰고 슬롯 B 로 부팅합니다.
- **변경:** `smraw` 첫 섹터(디버그 설정 두 값), `vbmeta_b`(검증 끔, 서명은 그대로), `super`(system_b = GSI, vendor_b 는 세 파일만 수정: 응답 없는 지문 HAL 선언 제거·USB 기본 모드 adb·USB gadget HAL 끔), `metadata`·`userdata` 앞 64 MiB 지움
- **유지:** GPT, ABL·boot 등 부트로더 영역, 슬롯 A 전체

### 백업 범위

- 1·1.5세대: eMMC 처음부터 `super` 끝까지(약 3 GB). `userdata` 는 제외합니다. 모든 영역을 기기에서 두 번 읽어 대조하고 저장한 이미지의 크기와 SHA-256 도 확인합니다.
- 2세대: UFS LUN 0~5 전체(약 32 GB). 작은 파티션은 따로 다시 읽어 대조하고, 저장한 파일을 다시 읽어 확인합니다.
- 백업 폴더에는 기기 시리얼 같은 기기 고유 정보가 들어 있습니다. 다른 사람에게 보내거나 인터넷에 올리지 마세요.

<a id="host-setup"></a>

## 3. PC 준비

Windows 기준입니다. 명령은 **PowerShell** 에 입력합니다(시작 메뉴에서 "터미널" 또는 "PowerShell"). Mac 은 [맨 아래](#host-mac)를 보세요.

### 3-1. Python 설치

```powershell
winget install -e --id Python.Python.3.12
```

`winget` 이 없으면 [python.org](https://www.python.org/downloads/) 에서 받아 설치하고, 첫 화면의 **Add python.exe to PATH** 를 체크합니다.
설치 뒤 PowerShell 을 새로 열고 `python --version` 으로 확인합니다. 오류가 나거나 Microsoft Store 가 열리면 `py --version` 을 해 보고, 그게 되면 이 문서의 `python` 을 모두 `py` 로 바꿔 입력합니다.

### 3-2. Docker Desktop 설치

설치 이미지를 만드는 `build` 단계에만 필요합니다.

```powershell
winget install -e --id Docker.DockerDesktop
```

WSL 2 설치나 재시작을 하라고 하면 따릅니다. 설치 뒤 Docker Desktop 을 실행해 둡니다. 계정 로그인은 필요 없습니다.

### 3-3. 저장소 받기

경로에 한글·공백이 없는 짧은 곳에 둡니다. 아래는 `C:\tfdeck` 기준입니다.

```powershell
git clone https://github.com/BeomyoonHeo/toss-front-stream-deck.git C:\tfdeck
```

Git 이 없으면 GitHub 페이지의 **Code → Download ZIP** 으로 받아 압축을 풀고, 폴더 이름을 `tfdeck` 으로 바꿔 `C:\` 바로 아래에 둡니다. `C:\tfdeck\builder` 가 있으면 맞습니다.

### 3-4. 도구 준비

```powershell
cd C:\tfdeck\builder
python tf.py setup gen1
```

`setup gen1` 은 1·1.5세대 백업에 필요한 Python USB 패키지와 Rockchip 로더만 받습니다. 2세대 작업이나 덱 앱 설치를 준비할 때는 `python tf.py setup` 을 실행합니다. 로더 해시를 확인하고 끝에 `준비 완료` 가 나오면 됩니다. 다시 실행해도 괜찮습니다.

- 앞으로 `python tf.py ...` 명령은 모두 `C:\tfdeck\builder` 에서 실행합니다. 명령 목록은 `python tf.py` 로 볼 수 있습니다.
- 디스크 여유 공간: 1·1.5세대 약 15 GB, 2세대 약 60 GB(백업만 32 GB)

<a id="usb-driver"></a>

### 3-5. USB 드라이버 설치 (Windows)

백업·설치·되돌리기는 기기를 MaskROM 또는 EDL 모드로 연결해 진행합니다. Windows 에서는 이 모드의 기기에 **WinUSB** 드라이버를 기기 종류마다 한 번 설치합니다. 덱 앱 설치(adb)에는 필요 없습니다.

1. [zadig.akeo.ie](https://zadig.akeo.ie) 에서 Zadig 를 받아 실행합니다(설치 과정 없음).
2. 기기를 [기기 연결](#usb-entry) 대로 MaskROM 또는 EDL 로 연결합니다.
3. Zadig 메뉴 **Options → List All Devices** 를 켭니다.
4. 이름보다 **USB ID** 칸을 보고 기기를 고릅니다.
   - 1·1.5세대: `2207` `330C` (이름이 없거나 Unknown Device 로 보일 수 있습니다)
   - 2세대: `05C6` `9008` (이름이 보통 `QUSB__BULK` 로 시작합니다)
5. 초록 화살표 오른쪽 칸이 **WinUSB** 인지 확인하고 **Install Driver**(또는 Replace Driver)를 누릅니다.
6. `python tf.py check` 로 기기가 보이는지 확인합니다.

- 장치 관리자에서 2세대가 `Qualcomm HS-USB QDLoader 9008 (COM…)` 처럼 COM 포트로 보이면 다른 드라이버가 잡힌 것입니다. Zadig 로 WinUSB 로 바꿉니다.
- WinUSB 설치 직후 기기가 사라지면 전원선과 micro-USB 를 모두 뽑고 5초 뒤 [세대별 연결 방법](#usb-entry)으로 다시 연결합니다. 1·1.5세대는 Zadig 의 USB ID `2207:330C` 행에서 현재 드라이버가 WinUSB 인지 확인합니다.
- 2세대는 EDL 진입 뒤 시간이 지나면 USB 에서 사라질 수 있습니다. 설치 중 사라지면 EDL 로 다시 넣고 Zadig 를 다시 합니다.

<a id="host-mac"></a>

### Mac 에서

- Python 3.10 이상(`brew install python`)과 Docker Desktop 을 설치하고, 명령의 `python` 을 `python3` 으로 입력합니다.
- USB 드라이버(Zadig)는 필요 없습니다.

<a id="usb-entry"></a>

## 4. 기기 연결

### 기기별 하드웨어 준비

- PC 와는 기기 아래쪽 덮개 안의 **micro-USB(5핀) 데이터 단자**로 연결합니다. 전원선은 따로 꽂습니다.
- 시작하기 전에 전원선과 micro-USB 를 모두 뽑고, 표시등이 꺼진 뒤 5초 기다립니다. micro-USB 로 남은 전원 때문에 진입에 실패하는 일이 있습니다.
- 진입했는지는 PC 에서 확인합니다. 초록불·검은 화면만으로는 알 수 없습니다.
- Windows 는 처음 진입했을 때 [USB 드라이버 설치](#usb-driver)를 한 번 합니다.

```powershell
python tf.py check
```

`check` 는 USB 인식과 연결 모드를 표시합니다. Rockchip 기기가 인식되지만 백업이 시작되지 않으면 [USB 진단](#gen1-usb-diagnosis)으로 제어 전송을 확인합니다.

<a id="maskrom"></a>

### 1·1.5세대: MaskROM 으로 연결

본체를 분해하지 않고 **아래쪽 덮개만 엽니다.** 덮개 안에 5핀 USB 단자, 초기화 버튼, `BOOT`·`VCC_1V8` 패드가 있습니다. ([위치 사진](https://gall.dcinside.com/mgallery/board/view/?id=sunmitechnology&no=26))

1. 전원선과 micro-USB 를 모두 뽑고 5초 기다립니다.
2. `BOOT` 와 `VCC_1V8` 패드를 핀셋 등으로 이어(쇼트) 계속 유지합니다. 다른 지점(쉴드 캔, GND 등)으로 대신하지 않습니다.
3. micro-USB 를 PC 에 연결합니다.
4. 전원을 넣습니다.
   - 1.5세대(PLF02WH): USB-C 전원선을 꽂으면 켜집니다.
   - 1세대(PLF00WH): 전원선을 꽂아도 켜지지 않으면 쇼트를 유지한 채 전원 버튼을 누릅니다.
5. `python tf.py check` 에 `1·1.5세대 (Rockchip): MaskROM` 이 보이면 쇼트를 뗍니다.

`gen1` 명령은 시작할 때 로더를 기기 RAM 에 올립니다(저장장치에는 쓰지 않음). `쇼트를 뗐으면 Enter 를 누르세요` 가 나오면 쇼트가 떨어져 있는지 확인하고 Enter 를 누릅니다. 쇼트가 걸린 채 올리면 저장장치 크기가 0 으로 읽혀 처음부터 다시 해야 합니다.

- 로더가 한 번 올라가면 전원을 빼기 전까지 다음 명령(예: `backup` 다음 `install`)을 바로 이어서 쓸 수 있습니다.
- `install`·`restore` 가 끝나면 기기가 다시 시작합니다. 다른 작업을 하려면 MaskROM 부터 다시 합니다.
- 실패하면 전원을 모두 뺐다가 MaskROM 부터 다시 합니다.

<a id="edl"></a>

### 2세대: EDL 로 연결

이 프로젝트에서는 **아래쪽 덮개 안의 버튼**으로 EDL 에 들어갔습니다(기기 한 대, 분해 없음).

1. micro-USB(5핀)를 PC 에 연결해 둡니다.
2. USB-C 전원선을 뽑고 5초 기다립니다.
3. 아래쪽 덮개 안의 버튼을 누른 채 USB-C 전원선을 꽂고, **2~3초 안에** 버튼을 뗍니다. 화면은 꺼진 채로 있습니다.
4. `python tf.py check` 에 `2세대 EDL (05c6:9008): 1대` 가 보이면 됩니다.

- 버튼으로 들어가지 않으면 본체를 분해해 내부 `BOOT–1V8` 패드를 쇼트하는 방법이 있습니다. ([분해·패드 사진](https://gall.dcinside.com/mgallery/board/view/?id=sff&no=1750496))
- 화면에 "지우는 중" 이 뜨면 공장 초기화가 시작된 것입니다. 버튼 대신 패드 방법을 쓰세요.
- `gen2` 명령은 시작 전에 연결이 30초 동안 끊기지 않는지 지켜봅니다. 그 사이 끊기면 2번부터 다시 합니다.
- **명령 하나가 끝나면 기기가 USB 에서 사라집니다.** 다음 `gen2` 명령 전에 다시 EDL 로 넣습니다.

<a id="gen1"></a>

## 5. 1·1.5세대 설치

### 5-1. 백업 — 기기: MaskROM, 읽기만 함

```powershell
python tf.py gen1 backup
```

백업 중에는 `builder\backups\<날짜-시각>.partial\` 에 저장합니다. 기기를 두 번 읽은 값과 저장한 파일의 SHA-256 이 모두 같으면 `.partial` 이 빠진 폴더로 바뀌고 `완료` 가 표시됩니다. 중단된 폴더는 다음 `build` 나 `restore` 에 사용할 수 없습니다. 다시 백업하면 새 폴더에 저장합니다. 완료된 백업은 다른 디스크에도 복사해 둡니다.

### 5-2. 설치 이미지 만들기 — 기기 필요 없음, Docker 필요

```powershell
python tf.py gen1 build
```

- 가장 최근 백업으로 `builder\out\` 에 이미지를 만듭니다. 처음에는 LineageOS 이미지(약 580 MB)를 내려받습니다.
- 다른 백업을 쓰려면 폴더를 붙입니다: `python tf.py gen1 build backups\<날짜-시각>`
- 설치용 U-Boot 의 서명이 이 기기의 키와 맞지 않으면 여기서 멈춥니다.

### 5-3. 설치 — 기기: MaskROM, 기기에 씀

```powershell
python tf.py gen1 install
```

1. 파일과 백업을 다시 확인하고, 연결된 기기가 백업한 그 기기인지 확인합니다.
2. 쓸 내용을 보여 주고 `yes` 입력을 기다립니다.
3. `uboot`·`vbmeta`·`boot`·`super` 를 쓰고 하나씩 다시 읽어 확인한 뒤, `userdata` 앞부분을 지웁니다.
4. 기기가 다시 시작합니다.

약 2분 뒤 LineageOS 설정 화면이 뜹니다. 언어와 Wi-Fi 를 설정하고 끝까지 진행한 뒤 [덱 앱 설치](#kiosk)로 넘어갑니다. **계정은 추가하지 않습니다.**

### 5-4. 순정으로 되돌리기 — 기기: MaskROM, 기기에 씀

```powershell
python tf.py gen1 restore
```

백업의 순정 `uboot`·`vbmeta`·`boot`·`super` 를 다시 씁니다. 되돌린 뒤 순정 화면이 제대로 뜨지 않으면 데이터까지 지우는 옵션으로 다시 실행합니다.

```powershell
python tf.py gen1 restore --erase-userdata
```

<a id="gen2"></a>

## 6. 2세대 설치

### 6-1. 백업 — 기기: EDL, 읽기만 함

```powershell
python tf.py gen2 backup
```

- `builder\gen2\backups\<날짜-시각>\` 에 저장합니다. 30분 안팎 걸립니다.
- 끝에 `ALL_BACKUP_FILES_VERIFIED` 가 나오면 완료입니다.
- 도중에 USB 가 끊기면 EDL 로 다시 넣고 이어서 받습니다: `python tf.py gen2 backup --resume`

### 6-2. 설치 이미지 만들기 — 기기 필요 없음, Docker 필요

```powershell
python tf.py gen2 build
```

LineageOS 23.2(약 1.2 GB)를 내려받아 `builder\gen2\out\<날짜-시각>\` 에 이미지를 만듭니다. 기기의 ABL 이 분석한 것과 다르면 여기서 멈춥니다.

### 6-3. 설치 — 기기: EDL, 기기에 씀

```powershell
python tf.py gen2 install
```

- 쓸 영역을 보여 주고 `yes` 입력을 기다린 뒤, 백업한 그 기기인지 확인하고 씁니다. 쓴 곳을 다시 읽어 확인하며 10분 남짓 걸립니다.
- 끝에 `ALL_WRITES_VERIFIED` 가 나오면 완료입니다.
- 도중에 USB 가 끊기면 EDL 로 다시 넣고 **같은 명령을 다시 실행**합니다. 이미 쓴 곳은 확인만 하고 이어서 씁니다.

설치가 끝나면 USB-C 전원선을 뽑았다가 다시 꽂습니다(버튼은 누르지 않음). 약 2분 뒤 Google 설정 화면이 뜹니다.

- **Google 계정 추가는 건너뜁니다.** 계정이 있으면 덱 앱을 설치할 수 없습니다. 계정은 덱 앱을 설치한 뒤 추가합니다.
- 화면에 "USB 디버깅을 허용하시겠습니까?" 가 뜨면 허용을 누릅니다.

### 6-4. 순정으로 되돌리기 — 기기: EDL, 기기에 씀

```powershell
python tf.py gen2 restore
```

설치로 바뀐 영역을 백업 값으로 되돌립니다. `userdata` 는 앞부분만 지워 순정이 처음 상태로 시작하게 합니다.
백업 당시의 앱·데이터까지 되돌리려면 `--with-userdata` 를 붙입니다(약 20 GB 를 써서 오래 걸립니다).

<a id="kiosk"></a>

## 7. 덱 앱 설치

### 7-1. APK 만들기

1. Android Studio 를 설치합니다: `winget install -e --id Google.AndroidStudio`
2. Android Studio 에서 `C:\tfdeck\kiosk` 폴더를 엽니다. SDK 를 받으라고 하면 따릅니다.
3. **Build** 메뉴에서 APK 를 만듭니다. 버전에 따라 메뉴 이름이 `Build APK(s)` 또는 `Generate APKs` 입니다.
4. `kiosk\app\build\outputs\apk\debug\app-debug.apk` 가 생기면 됩니다.

### 7-2. 기기 준비

- 설정 화면을 끝내고 Wi-Fi 에 연결합니다. 덱 앱은 Wi-Fi 로 PC 와 이어집니다.
- 기기에 계정(Google 등)이 없어야 합니다.
- 기기를 PC 에 USB 로 연결하고 `python tf.py check` 에 `adb 기기` 가 보이는지 확인합니다. 보이지 않으면 기기에서 **설정 → 휴대전화 정보 → 빌드 번호** 를 7번 눌러 개발자 옵션을 켜고, **USB 디버깅** 을 켭니다.

### 7-3. 설치

```powershell
python tf.py kiosk
```

- 덱 앱을 설치하고 **기기 소유자(Device Owner)** 로 지정한 뒤 실행합니다. 지정 전에 `yes` 를 묻습니다.
- 그 뒤로 기기는 덱 앱에 고정됩니다. 홈·최근 앱 버튼이 막히고, 다시 켜도 덱 앱이 뜹니다.
- 덱 화면 **왼쪽 가장자리의 손잡이** 를 누르면 메뉴(Wi-Fi 설정, 기기 설정)가 열립니다. 설정에서 뒤로 가면 덱으로 돌아옵니다.
- 손잡이는 위아래로 끌어 옮길 수 있고, 놓은 자리는 다시 켜도 그대로입니다.
- 메뉴 위쪽에 이 덱의 이름(`tfdeck-` 로 시작)과 Wi-Fi 주소가 나옵니다. Mac 에서 주소를 직접 넣어 연결할 때 이 주소를 씁니다.
- **키를 길게 누르면** 편집 모드가 됩니다. 끌어서 옮기고, 오른쪽 아래 모서리를 당겨 크기를 바꾸고, 왼쪽 위 `−` 로 뺍니다. 겹친 키는 가까운 빈칸으로 비키고, 자리가 없으면 다음 쪽으로 넘어갑니다. **완료** 를 누르면 PC 에 저장됩니다. PC 와 연결돼 있을 때만 됩니다.
- PC 에서 대기 화면(사진·GIF·동영상)을 정하면, 마지막으로 누른 뒤 정한 시간이 지나 대기 화면이 뜹니다. 처음 누르면 덱 화면으로만 돌아오고 키는 눌리지 않습니다. 정하는 방법은 [PC 와 연결](#pc)에 있습니다.
- 1.5세대 실기에서 키 옮기기, 동영상·사진 대기 화면, 손잡이 메뉴(열고 닫기, 끌어 옮기기, Wi-Fi 설정 다녀오기, 이름·주소 표시)를 확인했습니다. 크기 바꾸기·빼기·다음 쪽으로 넘기기, 다시 켠 뒤 손잡이 자리 유지는 에뮬레이터에서만 확인했습니다.
- 앱을 고친 뒤 다시 설치할 때도 같은 명령을 씁니다.

덱 앱 고정을 풀려면(debug 빌드일 때만 됩니다, 실기에서는 아직 해 보지 않았습니다):

```powershell
.\tools\platform-tools\adb.exe shell dpm remove-active-admin dev.tfdeck.kiosk/.lockdown.AdminReceiver
```

<a id="pc"></a>

## 8. PC 와 연결

덱과 PC 는 **같은 Wi-Fi(같은 공유기)** 에 있어야 합니다.

### Windows

Windows 프로그램은 Mac 프로그램과 같게 설정 앱(`TF Deck`)과, 로그인하면 늘 떠서 덱과 연결을 맡는 백그라운드 프로그램으로 나뉩니다. 설정 앱을 닫아도 덱의 키는 동작합니다.

**지금은 통신 규격 v4 덱 앱과만 연결됩니다.** Windows 프로그램은 오가는 메시지를 암호화하는 v4 를 씁니다. 이 저장소의 덱 앱과 Mac 프로그램은 아직 v3 라서 Windows 프로그램과 연결되지 않습니다. v4 덱 앱은 화면 미러링 작업에서 만들고 있습니다.

설치 파일(`TFDeckSetup.exe`)로 설치합니다. Windows 10(2004 이상) 또는 Windows 11 이면 되고, 관리자 권한과 .NET 설치는 필요 없습니다.

1. `TFDeckSetup.exe` 를 실행하고 **설치** 를 누릅니다. 이 사용자의 `%LOCALAPPDATA%\Programs\TFDeck` 에 들어가고 시작 메뉴에 **TF Deck** 이 생깁니다.
2. 인터넷에서 받은 파일이면 "Windows의 PC 보호" 창이 뜰 수 있습니다. 설치 파일에 코드 서명이 없어서입니다. **추가 정보 → 실행** 을 누릅니다.
3. 설치가 끝나면 TF Deck 이 열립니다. 새 설치 파일을 다시 실행하면 떠 있던 프로그램을 끄고 바꾼 뒤 다시 띄웁니다. 키 배치와 페어링은 그대로입니다.

지우려면 **Windows 설정 → 앱 → 설치된 앱** 에서 TF Deck 의 **제거** 를 누릅니다. 키 배치와 페어링(`%LOCALAPPDATA%\TFDeck`)은 남겨 두므로, 모두 지우려면 그 폴더도 지웁니다.

설치 파일은 저장소에서 만듭니다. .NET 9 SDK(`winget install Microsoft.DotNet.SDK.9`, 설치한 뒤 PowerShell 을 새로 엽니다)가 필요하고, Mac 에서도 같은 명령으로 만들 수 있습니다.

```powershell
cd C:\tfdeck
dotnet publish windows\src\Setup -c Release      # dist\TFDeckSetup.exe 를 만듭니다 (약 75 MB, .NET 런타임 포함)
```

개발 중에는 설치 파일 없이 바로 빌드해 설치할 수도 있습니다. **관리자 권한이 아닌** PowerShell 에서 `powershell -ExecutionPolicy Bypass -File windows\scripts\install.ps1` 을 실행합니다.

처음 열었는데 페어링한 덱이 없으면 **처음 설정 안내** 가 뜹니다(소개 → 덱 준비 → PC 준비 → 연결 → 다루는 법).

1. 처음 열면 덱 연결(백그라운드 프로그램)이 **시작 프로그램** 에 들어가고 바로 켜집니다.
2. 네트워크 프로필이 **공용** 이면 Windows 방화벽이 덱 찾기를 막을 수 있습니다. **Windows 설정 → 네트워크 및 인터넷 → Wi-Fi(또는 이더넷) → 속성** 에서 **개인 네트워크** 로 바꿉니다. 바꿀 수 없으면 주소 직접 입력을 씁니다.
3. 덱을 골라 **연결** 합니다. 덱 화면과 PC 에 같은 6자리 숫자가 나오면 PC 에서 **같아요**, 덱에서 **연결** 을 누릅니다.

키 넣기·바꾸기·쪽·꾸미기·대기 화면, 설정의 일반·연결·진단, 도움말은 아래 [Mac](#pc-mac) 과 같습니다. 다른 점은 이렇습니다.

- 단축키: Ctrl+Z 되돌리기, Ctrl+Y 또는 Ctrl+Shift+Z 다시 하기, Ctrl+, 설정, F1 도움말
- 왼쪽 앱 목록은 시작 메뉴의 앱입니다. 파일 탐색기나 바탕 화면의 프로그램(`.exe`)·바로 가기를 끌어 와도 됩니다.
- 앱 키를 누르면 그 앱을 엽니다. 이미 떠 있는 앱은 앞으로 가져오지 않고 새 창이 열릴 수 있습니다.
- 설정 → 일반의 덱 연결 켜기는 **시작 프로그램** 입니다. **Windows 설정 → 앱 → 시작 프로그램** 에서 TF Deck 을 꺼 두었으면 거기서 다시 켭니다.
- 설정 → 진단은 로컬 네트워크 허용 대신 **덱 찾기** 와 **네트워크 프로필**(개인·공용)을 보여 줍니다.
- 끊김 알림은 Windows 알림으로 보냅니다. 따로 허용을 묻지 않습니다.
- 덱 메뉴의 화면 미러링과 가로로 쓰기 단추는 아직 Windows 에서 동작하지 않습니다. 세로·가로는 설정 앱의 꾸미기에서 바꿉니다.
- 백그라운드 프로그램이 멈추면 몇 초 안에 다시 뜹니다. 기록은 `%LOCALAPPDATA%\TFDeck\agent.log` 에 남습니다.

Windows 11 PC 한 대와 1.5세대 덱(v4 덱 앱)으로 확인한 것:

- `install.ps1` 로 설치·다시 설치(떠 있던 백그라운드 프로그램을 끄고 새것으로 다시 띄움)·시작 메뉴 등록, 설정 앱 첫 실행에 시작 프로그램 등록
- Mac 에서 만든 `TFDeckSetup.exe` 로 새로 설치·덮어 설치(키 배치와 페어링 유지), 설치 폴더의 제거 프로그램(Windows 설정 → 앱이 실행하는 것)으로 제거, 제거한 뒤 다시 설치하면 시작 프로그램도 다시 켜짐. 받은 파일의 "Windows의 PC 보호" 창은 확인하지 않았습니다.
- 공용 네트워크에서도 같은 공유기의 덱을 자동으로 찾음(PC 는 유선, 덱은 Wi-Fi), 주소 직접 입력에서 덱 응답 확인
- 페어링과 암호화된 연결 유지(응답 4~11 ms). 페어링은 설정 앱과 같은 요청을 백그라운드 프로그램에 보내는 시험 프로그램으로 했고, 덱에서는 **연결** 을 눌렀습니다.
- 덱에 키·앱 아이콘·볼륨·CPU·메모리·곡 정보(Chrome)가 나오고, 덱에서 누른 볼륨·마이크·재생/멈춤·Edge 열기가 PC 에서 동작
- 테마·세로/가로·대기 화면(사진, 세로·가로 동영상, GIF)을 바꾸면 덱에 반영(설정 앱 대신 시험 프로그램으로 바꿈)
- 1분 넘게 끊기면 Windows 알림 센터에 알림이 들어가고, 다시 연결되면 거둠
- 백그라운드 프로그램이 죽으면 다시 떠서 덱에 다시 연결
- 설정 앱의 편집 화면, 설정의 세 탭, 처음 설정 안내, 도움말이 그려지는 것(화면을 그림으로 남겨 확인). 단추를 직접 눌러 보거나 끌어 놓아 보지는 않았습니다.
- 확인하지 않은 것: PC 잠자기·깨우기와 Wi-Fi 바꾸기 뒤 재연결, Windows 10

<a id="pc-mac"></a>

### Mac

Mac 프로그램은 설정 앱(`TFDeck.app`)과, 로그인하면 늘 떠서 덱과 연결을 맡는 백그라운드 프로그램으로 나뉩니다. 설정 앱을 닫아도 덱의 키는 동작합니다.

설치 파일(`TFDeck.dmg`)로 설치합니다(macOS 14 이상).

1. `TFDeck.dmg` 를 열고 **TFDeck** 을 **Applications(응용 프로그램)** 폴더로 끌어 놓습니다.
2. 처음 열면 Apple 이 악성 코드가 없는지 확인할 수 없다는 창이 뜹니다. Apple 공증을 받지 않은 앱이라서입니다. **완료** 를 누르고 **시스템 설정 → 개인정보 보호 및 보안** 아래쪽의 **그래도 열기** 를 누릅니다. 처음 한 번만 하면 됩니다.

설치 파일을 만들거나 직접 빌드해 설치하려면 Mac 에서 아래를 준비합니다(처음 한 번).

- macOS 14 이상, Xcode(Swift 6), Homebrew 의 `cmake`·`ninja`(`brew install cmake ninja`)가 필요합니다. 곡 정보를 읽는 도구를 받아 빌드할 때 씁니다.
- 앱 서명에 쓸 **Apple Development** 인증서가 있어야 합니다. Xcode → 설정 → 계정에서 Apple ID 를 넣으면 만들어집니다. 매번 같은 인증서로 서명해야 macOS 가 권한 허용을 기억합니다.

직접 빌드해 설치하거나 설치 파일 만들기:

```bash
cd macos
security find-identity -v -p codesigning        # "Apple Development" 줄의 40자리 값을 복사합니다
SIGN_IDENTITY=<40자리 값> scripts/bundle.sh    # 빌드하고 서명해 ~/Applications/TFDeck.app 에 설치합니다
open ~/Applications/TFDeck.app
SIGN_IDENTITY=<40자리 값> scripts/bundle.sh --dmg   # 설치하지 않고 설치 파일 dist/TFDeck.dmg 를 만듭니다
```

직접 빌드한 앱(`~/Applications`)과 설치 파일로 넣은 앱(`/Applications`)은 같은 백그라운드 프로그램을 쓰므로 하나만 둡니다.

처음 열었는데 페어링한 덱이 없으면 **처음 설정 안내** 가 뜹니다. 소개 → 덱 준비 → Mac 준비 → 연결 → 다루는 법 순서로 아래 세 가지를 함께 합니다. 나중에 **도움말 → 처음 설정 다시 하기** 로 다시 볼 수 있습니다.

1. 처음 열면 덱 연결(백그라운드 프로그램)이 로그인 항목에 들어갑니다. macOS 가 로그인 항목을 추가했다고 알립니다.
2. 로컬 네트워크 접근을 묻는 창이 뜨면 **허용** 합니다. 놓쳤으면 **시스템 설정 → 개인정보 보호 및 보안 → 로컬 네트워크** 에서 `TFDeckAgent` 를 켭니다.
3. 덱을 골라 **연결** 합니다(안내의 연결 단계, 또는 오른쪽 위 연결 상태). 덱 화면과 Mac 에 같은 6자리 숫자가 나오면 Mac 에서 **같아요**, 덱에서 **연결** 을 누릅니다.

설정 앱에서 바꾼 것은 저장 버튼 없이 바로 덱에 보냅니다. 덱이 꺼져 있으면 저장해 두었다가 연결되면 보냅니다.

- **키 넣기**: 왼쪽 목록의 앱이나 위젯을 가운데 덱 그림으로 끌어 놓습니다. 두 번 누르면 첫 빈칸에 들어가고, 덱 그림의 빈칸을 눌러 고를 수도 있습니다. Finder 나 Dock 의 앱을 끌어 와도 됩니다.
- **키 바꾸기**: 키를 끌어 옮기고, 키를 누른 뒤 오른쪽 아래 손잡이를 끌어 크기를 바꿉니다. 키를 누르면 이름·크기를 고치거나 뺄 수 있습니다(Delete 키로도 뺍니다). 겹치는 키는 옆으로 비키고, 자리가 없으면 다음 쪽으로 갑니다.
- **쪽**: 덱 그림 아래에서 쪽을 고르고 더하거나 지웁니다. 키를 쪽 단추에 끌어 놓으면 그 쪽으로 옮깁니다.
- **꾸미기**: 테마(마우스를 올리면 미리 보고, 누르면 적용), 세로·가로, 칸 수를 바꿉니다.
  테마는 형광 표시창, 조종석, 전자잉크, 팝, 레트로 PC, 도트 LCD, 키패드, 앰버 단말기, 하이파이, 우주선 콘솔, 신시사이저, 청사진, 리소 인쇄, 단청, 노선도, 신스웨이브, 아쿠아의 17가지입니다. 앰버 단말기부터 아쿠아까지 10가지는 1.5세대 실기에서 덱 화면을 확인했습니다(Windows PC 와 연결한 상태에서 시험 프로그램으로 테마만 바꿈). Mac 설정 앱에서 골라 적용하는 것은 아직 실기에서 확인하지 않았습니다.
- **대기 화면**: 켜고, 기다릴 시간을 고르고, 사진·GIF·동영상을 끌어 놓습니다. Mac 이 덱에 맞게 바꿔 보냅니다(긴 변 1280px, GIF 는 동영상으로, 동영상은 소리 없이). 바꾼 파일이 64MB 를 넘으면 쓸 수 없습니다.
- ⌘Z 로 되돌리고 ⇧⌘Z 로 다시 합니다.

설정(⌘, 또는 오른쪽 위 톱니바퀴):

- **일반**: 로그인할 때 덱 연결 켜기(끄면 덱의 키가 동작하지 않습니다), 덱에 보이는 이 Mac 의 이름, 처음 설정 안내 다시 보기, 도움말 열기.
- **연결**: 연결한 덱의 주소·연결된 시간·응답 시간·화면 크기를 보여 줍니다. 덱 이름 바꾸기, 다시 연결, 다른 덱으로 바꾸기, 연결 해제를 합니다.
  - **덱을 찾는 방법**: 보통은 **자동으로 찾기** 로 둡니다. 공유기가 기기 찾기를 막아 덱이 목록에 안 보이면 **주소 직접 입력** 을 고르고, 덱 메뉴에 나온 주소(예: `192.168.0.23`)를 넣고 **확인** 을 누릅니다. 덱이 응답해야 저장됩니다. 주소가 자주 바뀌면 공유기에서 덱에 고정 주소를 줍니다.
  - **덱 연결이 끊기면 알리기**: 끊긴 뒤 1분 안에 다시 이어지지 않으면 macOS 알림을 한 번 보냅니다. 켤 때 macOS 가 알림 허용을 묻습니다.
- **진단**: 백그라운드 프로그램, 로컬 네트워크 허용, 이 Mac 의 네트워크, 찾은 덱 수, 연결 상태와 최근 연결 기록(연결됨·끊김·다시 찾는 중과 그 까닭)을 보여 줍니다. **진단 정보 복사** 로 문의할 때 붙일 내용을 복사합니다(키 배치와 페어링 키는 넣지 않습니다).

도움말(⌘? 또는 오른쪽 위 `?`)에는 토스 프론트 기종, 덱에서 하는 것, 키·위젯·쪽·꾸미기·대기 화면, 페어링·주소 직접 입력, 문제 해결이 있습니다. 문제 해결 글은 지금 Mac 의 상태(덱 연결, 로컬 네트워크, 찾은 덱)를 같이 보여 줍니다.

알아 둘 것:

- 덱 앱과 Mac 프로그램은 같은 통신 규격(v3)이어야 연결됩니다. 한쪽만 새로 받았으면 다른 쪽도 새로 설치합니다.
- 연결을 확인한 뒤 오가는 메시지에는 모두 서명이 붙습니다. 같은 Wi-Fi 의 다른 기기가 키 누름을 끼워 넣거나 바꿔치기하면 덱과 Mac 이 알아채고 연결을 끊습니다. 내용을 감추지는 않으므로 같은 Wi-Fi 에서 키 이름이나 곡 정보는 보일 수 있습니다.
- 이전 Mac 프로그램에서 쓰던 키 배치는 처음 실행할 때 그대로 옮겨지고, 아래쪽 음악 띠 자리에 음악 위젯이 들어갑니다.
- 연결이 끊기면 저절로 다시 연결합니다. 덱이 15초 동안 응답하지 않으면 끊고 다시 찾습니다. Mac 을 깨우면 바로 다시 연결하고, 백그라운드 프로그램이 멈추면 macOS 가 몇 초 안에 다시 띄웁니다.
- 연결 기록에 남는 까닭은 이렇습니다: `덱이 15초 동안 응답하지 않음`, `5초 안에 연결되지 않음`, `덱이 이 Mac과의 페어링을 모름 · 다시 페어링해야 함`, `덱 앱과 통신 규격이 다름 · 둘 다 새로 설치해야 함`, `이 주소의 덱은 페어링한 덱이 아님`.
- 1.5세대 실기에서 확인한 것: 앱으로 설치한 백그라운드 프로그램이 Wi-Fi 로 덱에 연결되고, 설정 앱이 그 상태(키 배치, 볼륨·CPU·메모리 값, 곡 정보)를 덱과 같은 모양으로 보여 주며, 설정 앱에서 편집한 것이 덱에 반영됩니다. 설정의 연결 탭이 덱 주소·응답 시간·화면 크기를 맞게 보여 줍니다.
- 주소 확인(맞는 주소는 응답, 없는 주소는 4초 뒤 실패), 주소 직접 입력으로 연결과 자동으로 되돌리기, 덱 이름 바꾸기, 다시 연결은 백그라운드 프로그램에 설정 앱과 같은 명령을 보내는 시험 프로그램으로 확인했습니다. 설정 창의 단추를 직접 눌러 보지는 않았습니다.
- 설치 파일(`TFDeck.dmg`)은 만들어서 열리는 것과 서명까지 확인했습니다. 다른 Mac 에서 설치해 보지는 않았습니다.
- 끊김 알림은 백그라운드 프로그램이 1분 뒤 보내려 한 것까지 확인했습니다. 알림을 허용한 뒤 실제로 뜨는 것은 확인하지 않았습니다. 처음 설정 안내와 도움말은 화면이 그려지는 것만 확인했습니다. 설정 앱에서 페어링하는 것은 아직 실기에서 확인하지 않았습니다.

<a id="recovery"></a>

## 9. 장애 대응·복원

| 증상 | 확인할 것 |
|---|---|
| `python` 을 입력하면 Microsoft Store 가 열림 | `py` 로 바꿔 입력합니다. |
| `먼저 python tf.py setup 을 실행하세요` | `builder` 폴더에서 1·1.5세대 백업은 `python tf.py setup gen1`, 2세대나 덱 앱 설치는 `python tf.py setup` 을 실행합니다. |
| `기기(Rockchip 2207:330c)가 없습니다` / `연결된 기기가 없습니다` | 데이터 케이블인지(충전 전용 X), micro-USB 단자에 꽂았는지, 허브 대신 PC 본체 포트인지, Zadig 드라이버를 설치했는지 확인합니다. |
| 초록불·검은 화면인데 USB 응답 없음 | 전원선·micro-USB 를 모두 뽑고 표시등이 꺼진 뒤 5초 기다렸다가 다시 진입합니다. |
| `기기를 열지 못했습니다` | Zadig 로 WinUSB 를 설치합니다. 로더를 올린 직후라면 그 상태에서 Zadig 를 한 번 더 합니다. |
| `DDR 초기화 전송 실패` / `USB 로더 전송 실패` | 전원선과 micro-USB 를 모두 뽑고 5초 뒤 MaskROM 으로 다시 진입합니다. 쇼트를 뗀 뒤 다른 명령 없이 바로 `gen1 backup` 을 실행합니다. 포트와 케이블을 바꿔도 같으면 그 PC 의 USB 와 기기가 맞지 않는 것일 수 있으니 다른 PC(Mac 포함)에서 합니다. `0 바이트` 에서 멈췄다면 eMMC 읽기는 시작되지 않은 상태입니다. |
| 저장한 이미지의 크기 또는 `SHA-256` 이 다름 | `.partial` 폴더에서 실패한 이미지 이름을 확인합니다. PC 디스크 상태와 여유 공간을 확인하고 백업을 다시 실행합니다. |
| `저장장치 크기가 0 으로 읽힙니다` | 쇼트를 뗀 뒤 전원을 다시 넣고 MaskROM 부터 다시 합니다. |
| 화면에 "지우는 중" | 공장 초기화가 시작됐습니다. 초기화 버튼 대신 [기기 연결](#usb-entry)의 방법을 씁니다. |
| `Docker 가 실행 중이 아닙니다` | Docker Desktop 을 켜고 다시 실행합니다. |
| `연결된 기기가 이 백업의 기기가 아닙니다` | 다른 기기가 연결됐습니다. 그 기기로 백업부터 다시 합니다. |
| 2세대 백업·설치 중 끊김 | EDL 로 다시 넣고 `gen2 backup --resume` 또는 같은 `install` 명령을 다시 실행합니다. |
| `기기 소유자 지정 실패` | 기기의 **설정 → 계정** 에서 계정을 모두 지우고 다시 실행합니다. |
| 설치 뒤 부팅이 안 됨 | [1·1.5세대 되돌리기](#gen1) 또는 [2세대 되돌리기](#gen2)로 순정으로 되돌립니다. |
| Mac 설정 앱에 `덱 연결이 꺼져 있어요` | `덱 연결 켜기` 를 누릅니다. 그래도 안 되면 **시스템 설정 → 일반 → 로그인 항목** 에서 TF Deck 을 허용합니다. |
| Mac 설정 앱에 덱이 보이지 않음 / `덱 찾는 중` 에서 넘어가지 않음 | 덱과 Mac 이 같은 Wi-Fi 인지, **시스템 설정 → 개인정보 보호 및 보안 → 로컬 네트워크** 에서 `TFDeckAgent` 가 켜져 있는지 확인합니다. 설정 → 진단 탭에서 막힌 곳과 최근 연결 기록을 봅니다. 같은 Wi-Fi 인데도 안 보이면 설정 → 연결의 **주소 직접 입력** 을 씁니다. |
| 주소 직접 입력에서 `응답이 없어요` | 덱 메뉴(왼쪽 손잡이)에 나온 주소를 그대로 넣었는지, 덱 앱이 떠 있는지, 같은 Wi-Fi 인지 확인합니다. |
| 주소 직접 입력에서 `버전이 달라요` / 연결 기록에 `통신 규격이 다름` | 덱 앱(`python tf.py kiosk`)과 Mac 프로그램(`scripts/bundle.sh`)을 둘 다 새로 설치합니다. |
| 끊김 알림을 켰는데 알림이 오지 않음 | **시스템 설정 → 알림 → TF Deck** 에서 알림을 허용합니다. 설정 → 진단의 최근 연결 기록에 `알림 못 보냄` 과 까닭이 남습니다. |
| `TFDeckSetup.exe` 를 열면 "Windows의 PC 보호" | 설치 파일에 코드 서명이 없어서 뜹니다. **추가 정보 → 실행** 을 누릅니다. |
| Mac 에서 TFDeck 을 열면 "Apple 이 확인할 수 없습니다" | 공증을 받지 않은 앱이라 뜹니다. **완료** 를 누르고 **시스템 설정 → 개인정보 보호 및 보안** 의 **그래도 열기** 를 누릅니다. |
| `install.ps1` 이 `.NET 9 SDK 가 없습니다` | `winget install Microsoft.DotNet.SDK.9` 로 설치하고 PowerShell 을 새로 열어 다시 실행합니다. |
| `install.ps1` 이 `관리자 권한이 아닌 PowerShell 창에서 실행해 주세요.` | 시작 메뉴에서 PowerShell 을 그냥 열어(관리자로 실행 아님) 다시 실행합니다. |
| Windows 설정 앱에 `덱 연결이 꺼져 있어요` | 설정 → 일반에서 덱 연결을 켭니다. 켜지지 않으면 **Windows 설정 → 앱 → 시작 프로그램** 에서 TF Deck 을 켭니다. |
| Windows 설정 앱에 덱이 보이지 않음 | 덱과 PC 가 같은 공유기에 있는지, 설정 → 진단의 네트워크 프로필이 **개인** 인지 확인합니다. 공용이면 **Windows 설정 → 네트워크 및 인터넷 → Wi-Fi(또는 이더넷) → 속성** 에서 개인 네트워크로 바꿉니다. 그래도 안 보이면 설정 → 연결의 **주소 직접 입력** 을 씁니다. |
| Windows 연결 기록에 `통신 규격이 다름` | Windows 프로그램은 v4 덱 앱과만 연결됩니다. 이 저장소의 덱 앱(v3)과는 연결되지 않습니다. |
| Windows 에서 끊김 알림이 오지 않음 | **Windows 설정 → 시스템 → 알림** 에서 알림과 TF Deck 을 켭니다. 설정 → 진단의 최근 연결 기록에 `알림 못 보냄` 과 까닭이 남습니다. |

<a id="gen1-usb-diagnosis"></a>

### 1·1.5세대 USB 진단

```powershell
python tf.py gen1 diagnose
```

단말 한 대를 연결하고 실행합니다. 포트 경로, Windows에서 현재 적용된 드라이버, 표준 USB 요청(`GET_DESCRIPTOR`)의 결과, 로더 해시를 표시합니다. MaskROM 은 `GET_CONFIGURATION`·`GET_STATUS` 에 답하지 않고 굳어서 그 뒤 로더 전송이 실패하므로 이 두 요청은 보내지 않습니다. `Rockusb`로 연결된 상태에서 표준 요청이 실패하면 현재 포트에 WinUSB를 적용합니다. 포트를 바꾸면 Windows가 예전 Rockusb 드라이버를 다시 선택할 수 있습니다.

표준 요청부터 실패하면 같은 포트에서 케이블만 바꿔 재시험합니다. 다음으로 연결 경로의 `USBROOT` 앞부분이 달라지는 포트나 다른 PC에서 같은 케이블과 단말로 비교합니다. 같은 경로에서 끝의 `USB(...)` 번호만 바뀌면 같은 호스트 컨트롤러입니다. 표준 요청은 되고 로더에서만 실패하면 두 시험의 단계와 로더 해시를 비교합니다.

Windows 64비트에서 `Pipe error`의 커널 원인 코드를 보려면 전원을 다시 넣어 MaskROM에 진입합니다. 핀셋을 뗀 뒤 `builder` 폴더에서 다음 명령을 실행합니다. `--probe-loader`는 RAM 로더를 보내고 저장장치 정보를 확인합니다. eMMC 이미지를 읽거나 쓰지는 않습니다. [Microsoft USB 이벤트 추적 안내](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/how-to-capture-a-usb-event-trace)

```powershell
$name = 'tossfront-usb-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
$trace = Join-Path $PWD "tools\$name.etl"
logman start $name -p Microsoft-Windows-USB-UCX 0x43 0xFF -o $trace -ets
if ($LASTEXITCODE -eq 0) {
    try { python tf.py gen1 diagnose --probe-loader --yes }
    finally { logman stop $name -ets }
    python read_gen1_usb_trace.py $trace
}
```

`logman`에서 액세스가 거부되면 관리자 PowerShell에서 다시 실행합니다. `read_gen1_usb_trace.py`는 전송이 끝난 바이트 수와 `XACT_ERROR`, `STALL_PID` 등의 USB 상태를 표시합니다. 로더 요청이 기록되지 않은 추적에는 다른 USB 기기의 표준 요청도 포함될 수 있습니다.

확인한 Windows PC(AMD B650)에서는 표준 요청과 DDR 로더의 첫 전송이 모두 `0xC0000011`(`XACT_ERROR`)로 끝났습니다. 같은 기기와 케이블은 Mac 에서 정상이었습니다. WinUSB 경로에서 libusb가 표시하는 `Pipe error`만으로는 장치가 요청을 거절했는지 판단할 수 없습니다. [Windows USB 상태 설명](https://learn.microsoft.com/en-us/windows-hardware/drivers/usbcon/how-to-recover-from-usb-pipe-errors) [libusb Windows 오류 매핑](https://github.com/libusb/libusb/blob/v1.0.30/libusb/os/windows_common.c#L3570-L3584)

<a id="dev"></a>

## 10. 개발자용

| 폴더 | 내용 |
|---|---|
| `builder/` | 백업·설치 이미지 만들기·설치·되돌리기 도구 (`tf.py`) |
| `kiosk/` | 기기에서 도는 덱 앱 (Android, Kotlin) |
| `macos/` | Mac 프로그램 (Swift): 설정 앱 `TFDeck`, 백그라운드 프로그램 `TFDeckAgent`, 묶기 스크립트 `scripts/bundle.sh` |
| `windows/` | Windows 프로그램 (C# .NET 9, WPF): 설정 앱 `TFDeck`, 백그라운드 프로그램 `TFDeckAgent`, 설치 파일 `src/Setup`, 개발용 설치 스크립트 `scripts/install.ps1`. 층 나눔은 `macos/` 와 같습니다 |
| `dist/` | 만든 설치 파일(`TFDeck.dmg`, `TFDeckSetup.exe`). git 에 넣지 않습니다 |
| `protocol/` | 덱 앱과 PC 프로그램 사이 통신 규격과 예제 메시지 |

시험:

```powershell
cd C:\tfdeck\builder
.\tools\venv\Scripts\python.exe -m unittest discover -s tests     # Mac: tools/venv/bin/python
```

- `builder` 시험은 가짜 기기로 백업·설치·되돌리기 흐름을 확인합니다(실제 기기 필요 없음, `python tf.py setup` 을 먼저 실행). vendor 검사 시험은 Docker 가 있어야 돕니다.
- 덱 앱: Android Studio 에서 `kiosk` 의 테스트 실행 / Mac 프로그램: `cd macos; swift test` / Windows 프로그램: `cd windows; dotnet test tests\Tests.csproj`(.NET 9 SDK 가 있는 Mac 에서도 돕니다. Windows 전용인 `WinSystem`·설정 앱·백그라운드 프로그램은 Mac 에서 빌드만 됩니다)
- Mac 백그라운드 프로그램만 터미널에서 띄울 수 있습니다: `swift run TFDeckAgent --pair`(터미널에서 페어링), `--idle 파일 --idle-after 초`, `--idle off`. 앱으로 설치한 것이 떠 있으면 설정(⌘,) → 일반에서 먼저 끕니다. 이렇게 띄우면 곡 정보 도구가 없어 음악 위젯에 곡 정보가 나오지 않습니다.
- Mac 설정 앱을 `TFDECK_SNAPSHOT=/tmp/창.png ~/Applications/TFDeck.app/Contents/MacOS/TFDeck` 로 띄우면 4초 뒤 떠 있는 창을 그림으로 남깁니다(화면 녹화 권한 없이 확인할 때). `TFDECK_SNAPSHOT_OPEN=popover`·`picker`·`idle` 을 더하면 키 정보 창, 빈칸 고르기 창, 대기 화면 탭을 연 채로 남깁니다. `settings-general`·`settings-connection`·`settings-diagnostics` 는 설정 창의 그 탭을, `onboarding-0`부터 `onboarding-4` 는 처음 설정 안내의 그 단계를, `help-글이름`(예: `help-p-notfound`) 은 도움말의 그 글을 엽니다. `TFDECK_SNAPSHOT_AFTER=초` 로 기다리는 시간을 바꿉니다.
- Windows 설치 파일 `TFDeckSetup.exe` 는 .NET Framework 4.8(Windows 10·11 에 들어 있음)로 만든 작은 프로그램 뒤에, 런타임째 내보낸 설정 앱과 백그라운드 프로그램을 zip 으로 붙인 것입니다. 설치 폴더의 `Uninstall.exe` 는 zip 을 뺀 같은 프로그램이고, 붙은 것이 없으면 제거 프로그램으로 돕니다.
- Windows 백그라운드 프로그램은 `TFDeckAgent.exe` 로 띄우면 지키는 프로세스가 일하는 프로세스(`--work`)를 띄우고, 죽으면 다시 띄웁니다. 환경 변수 `TFDECK_DECK=주소:포트`(mDNS 대신 그 주소), `TFDECK_STORE=폴더`, 인자 `--idle 파일|off`·`--idle-after 초` 는 Mac 과 같습니다. 터미널 페어링(`--pair`)은 없습니다.
- Windows 설정 앱도 `$env:TFDECK_SNAPSHOT="$env:TEMP\창.png"; & "$env:LOCALAPPDATA\Programs\TFDeck\TFDeck.exe"` 로 띄우면 같은 방식으로 창을 그림으로 남깁니다. `TFDECK_SNAPSHOT_OPEN` 값도 Mac 과 같습니다. 끝나도 저절로 닫히지 않습니다.
- Windows 프로그램 시험은 `protocol/fixtures` 를 쓰되, v4 에서 바뀐 예제(`hello`, 프레임 암호화의 `encryption.json`)는 `windows/tests/fixtures` 의 것을 먼저 씁니다. 저장소의 규격이 v4 가 되면 그 폴더를 지웁니다.
- 키 배치 규칙은 `protocol/tools/arrange.py` 가 기준입니다. 이것으로 만든 `protocol/fixtures/arrange.json` 으로 덱 앱과 Mac 프로그램을 같이 시험합니다.
- 프레임 서명도 같은 방식입니다. `protocol/tools/signing.py` 로 만든 `protocol/fixtures/signing.json` 으로 두 쪽을 시험합니다.
- 기능을 바꾸거나 추가하면 이 README 도 함께 고칩니다. 어느 코드가 어느 절에 대응하는지는 [`CLAUDE.md`](CLAUDE.md) 에 있습니다.
