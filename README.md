<p align="center"><img src="docs/images/icon.png" width="112" alt=""></p>

<h1 align="center">토스 프론트 스트림덱</h1>

<p align="center">
토스 프론트(매장 계산대용 토스 결제 단말)에 LineageOS 와 덱 앱을 설치해 PC 용 스트림덱처럼 씁니다.<br>
덱의 키를 누르면 Wi-Fi 로 연결된 Mac·Windows 에서 앱을 열고 소리를 조절합니다.
</p>

<p align="center">
  <a href="https://beomyoonheo.github.io/toss-front-stream-deck/"><b>소개 페이지</b></a> ·
  <a href="https://github.com/BeomyoonHeo/toss-front-stream-deck/releases"><b>내려받기</b></a> ·
  <a href="docs/install.md"><b>설치 안내</b></a>
</p>

![덱 화면과 Mac 설정 앱](docs/images/hero.png)

> [!WARNING]
> 설치하면 결제 기능과 기기의 앱·데이터가 지워집니다. 시작하기 전에 이 도구로 본인 기기의 전체 백업을 받으세요.
> 1·1.5세대의 초기화 버튼은 진입 방법이 아닙니다. 누른 채 전원을 넣으면 묻지 않고 공장 초기화가 실행됩니다.

## 이렇게 씁니다

![덱과 PC 는 같은 Wi-Fi 로 이어집니다](docs/images/how-it-works.svg)

| 덱 화면 | 덱 메뉴 | PC 설정 앱 |
|:-:|:-:|:-:|
| <img src="docs/images/deck-portrait.png" width="190" alt="신스웨이브 테마의 덱 화면"> | <img src="docs/images/deck-menu.png" width="300" alt="왼쪽 손잡이로 연 덱 메뉴"> | <img src="docs/images/mac-editor.png" width="300" alt="Mac 설정 앱의 편집 화면"> |
| 앱 키, 볼륨·음악·시스템 위젯 | 화면 방향, 화면 미러링, 소리 크기 | 끌어 놓아 키 배치, 테마 17가지 |

## 지원 기종

| 모델 | 순정 펌웨어 | 설치하는 OS | 실기 확인 |
|---|---|---|---|
| PLF00WH (프론트 1세대) | 빌드 799 | LineageOS 18.1 | 확인 전 |
| PLF02WH (프론트 1.5세대) | 빌드 799 | LineageOS 18.1 | 설치(Mac·Windows 에서), 덱 앱, Mac·Windows 연결 |
| PLF20WH (프론트 2세대) | ABL 2025-05-09 | LineageOS 23.2, Google Play 포함 | 설치, 첫 부팅 |

토스 터미널(PLT01WH) 등 그 밖의 기기는 지원하지 않습니다. 자세한 범위는 [확인한 범위](docs/tested.md)에 있습니다.

## 설치

![설치 세 단계](docs/images/install-steps.svg)

처음이면 PC 준비(설치 도구·USB 드라이버)와 기기 연결(패드 쇼트 또는 버튼)부터 [설치 안내](docs/install.md)를 따라 합니다. 설치 도구는 [Releases](https://github.com/BeomyoonHeo/toss-front-stream-deck/releases) 의 실행 파일 하나(`tf.exe`, Mac 은 `tf`)이고 Python 은 필요 없습니다. Windows 의 USB 드라이버도 `setup` 이 설치합니다. 명령은 Windows PowerShell 기준이고, Mac 은 `.\tf.exe` 를 `./tf` 로 입력합니다.

```powershell
cd C:\tfdeck                     # tf.exe 를 받아 둔 폴더
.\tf.exe setup                   # 1·1.5세대 백업만 할 때는 setup gen1
.\tf.exe check                   # 기기를 MaskROM(1·1.5세대)이나 EDL(2세대)로 연결했는지 봅니다
.\tf.exe gen1 backup             # 2세대는 gen1 대신 gen2
.\tf.exe gen1 build
.\tf.exe gen1 install
```

OS 를 설치한 덱에 USB 디버깅을 켜고 PC 에 연결한 뒤, 아래 한 줄로 PC 프로그램과 덱 앱을 함께 설치합니다. Python 은 필요 없습니다. 자세한 것은 [한 줄 설치](docs/pc.md#one-line)에 있습니다.

Mac 터미널:

```bash
curl -fsSL https://raw.githubusercontent.com/BeomyoonHeo/toss-front-stream-deck/main/install.sh | bash
```

Windows PowerShell:

```powershell
irm https://raw.githubusercontent.com/BeomyoonHeo/toss-front-stream-deck/main/install.ps1 | iex
```

그 뒤 새 버전은 PC 프로그램만 새로 설치하고, 설정 앱의 [덱 앱 업데이트](docs/pc.md#deck-update)로 덱 앱을 Wi-Fi 로 올립니다.

## 문서

| 문서 | 내용 |
|---|---|
| [설치 안내](docs/install.md) | PC 준비, 기기 연결, 세대별 백업·설치·되돌리기, 덱 앱 설치 |
| [덱 사용법](docs/deck.md) | 덱 메뉴, 화면 방향, 화면 미러링, 볼륨 위젯, 키 옮기기, 대기 화면, 덱 앱 업데이트 |
| [PC 와 연결](docs/pc.md) | Mac·Windows 프로그램 설치, 덱 앱 업데이트, 페어링, 키 배치·테마·위젯, 설정 |
| [문제 해결](docs/troubleshooting.md) | 오류 문구별 대응, 순정으로 되돌리기, USB 진단 |
| [확인한 범위](docs/tested.md) | 실기에서 확인한 것과 확인하지 않은 것 |
| [개발자용](docs/development.md) | 폴더 구성, 버전, 배포, 빌드, 시험 |
| [통신 규격](protocol/README.md) | 덱 앱과 PC 프로그램이 주고받는 메시지 |
