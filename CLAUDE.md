# 이 저장소에서 작업할 때

토스 프론트(결제 단말)를 LineageOS 로 바꿔 스트림덱으로 쓰는 프로젝트다. `builder/`(설치 도구), `kiosk/`(덱 앱), `macos/`(Mac 연결 프로그램), `protocol/`(통신 규격)로 나뉜다.

## README·문서 갱신 규칙

루트 `README.md` 는 GitHub 첫 화면이다. 그림 위주로 짧게 두고, 소개·지원 기종·설치 요약·문서 목록만 담는다. 세부는 `docs/` 의 문서에 적는다.
`docs/index.html` 은 GitHub Pages 소개 페이지이고, 그림은 `docs/images/` 에 둔다.
**기능을 고치거나 추가하면 같은 작업 안에서 해당 문서도 고친다.** 아래 표에서 바꾼 것에 해당하는 곳을 찾아 고친다.

| 바꾼 것 | 고칠 곳 |
|---|---|
| 설치 도구(`builder/native/Tf/Program.cs`)의 명령·옵션·폴더 기본값 | `docs/install.md` 1 설치 순서, 5·6 세대별 설치. README 설치 명령 |
| 도구가 내는 오류 문구 | `docs/troubleshooting.md` 표 |
| `tf setup` 이 받는 것, `Common.cs`(adb·libusb), 설치 도구 배포 파일 이름(`scripts/release.sh`) | `docs/install.md` 3 PC 준비 |
| 기기 진입·연결(`Gen1.Connect`, `Common.WaitSteady`), Windows USB 드라이버 설치(`WinUsbDriver.cs`) | `docs/install.md` 3-3 USB 드라이버 설치, 4 기기 연결 |
| `Gen1.Assemble`(1·1.5세대 조립), `Gen2Build.cs` 가 바꾸는 파티션·이미지·GSI | `docs/install.md` 2 설치 OS·변경 영역 |
| 백업 범위(`Gen1.Backup`, `Gen2Backup.Backup`) | `docs/install.md` 2 백업 범위 |
| 실기에서 새로 확인한 것, 새 기종·펌웨어 | `docs/tested.md`. README 지원 기종 표 |
| `kiosk/` 의 설치 절차·화면 고정 동작 | `docs/install.md` 7 덱 앱 설치 |
| `kiosk/` 의 덱 메뉴·위젯·편집·대기 화면 등 덱에서 쓰는 법 | `docs/deck.md` |
| `macos/`·`windows/` 의 설치·페어링·설정 앱 기능 | `docs/pc.md` |
| 한 줄 설치(`install.sh`·`install.ps1`) | `docs/pc.md` 1 설치의 한 줄 설치, `docs/install.md` 7-3. README 설치 명령 |
| 폴더 구성, 빌드·시험 방법, `VERSION` 파일·버전 규칙, 배포 | `docs/development.md` |
| 화면 모양이 바뀐 기능 | `docs/images/` 의 해당 그림 |

`protocol/` 의 메시지 규격은 `protocol/README.md` 에 적고, README 는 링크만 둔다.

쓰는 방법:

- 실기에서 확인한 것만 "확인"으로 적는다. 가짜 기기 시험이나 추정은 그렇다고 밝힌다. 확인 범위는 `docs/tested.md` 에 모아 적고, 사용법 문서에는 적지 않는다.
- 도구 출력이 문서 제목을 가리키는 곳이 있다(`grep -rn 'docs/' builder/native/Tf`). 제목을 바꾸면 그 문구도 같이 바꾼다. `scripts/release.sh` 의 배포 글은 문서 주소(`docs/install.md#kiosk`, `docs/install.md#host-setup`, `docs/pc.md#install`)를 가리킨다.
- 목차와 절 사이, 문서 사이 링크는 `<a id="..."></a>` 앵커로 건다. 절을 더하면 목차에도 넣는다.
- 명령은 Windows PowerShell 기준(`.\tf.exe ...`, `C:\tfdeck`)으로 쓰고 Mac 은 따로 적는다. 문체는 합니다체, 단계는 짧게.
- 기기 시리얼, 백업 내용, 개인 경로는 적지 않는다. 화면 그림에는 사용자 이름·덱 주소·기기 ID 가 보이지 않게 한다.
- 내부 리팩터링이나 시험만 바꾼 경우처럼 문서에 드러나지 않는 변경이면 고치지 않아도 된다.

## 버전

덱 앱·Mac·Windows·설치 도구는 각자 `kiosk/VERSION`, `macos/VERSION`, `windows/VERSION`, `builder/VERSION` 한 줄로 버전을 적는다. 다른 곳에 버전 숫자를 따로 적지 않는다.

- 덱 앱·Mac·Windows 의 앞자리는 통신 규격 번호(`protocol`)와 같다. 규격 번호를 올리면 셋의 앞자리를 함께 올리고 뒤를 `.0.0` 으로 둔다. 플랫폼별 시험이 어긋나면 실패한다.
- 버전은 사용자가 내보내자고 할 때 올린다. 기능 커밋마다 올리지 않는다.
- 태그는 `deck-v`, `mac-v`, `windows-v`, `builder-v` 뒤에 버전을 붙인다.

## 마무리 검사 훅

`.claude/settings.json` 의 Stop 훅(`.claude/hooks/readme-check.sh`)이, 기능 코드가 작업 트리에서 바뀌었는데 `README.md` 와 `docs/*.md` 가 그대로일 때 마무리 전에 한 번 알린다. 같은 변경에 대해서는 다시 알리지 않는다.
알림을 받으면 위 표로 문서를 고치거나, 문서에 드러나지 않는 변경이라고 밝히고 마무리한다.
