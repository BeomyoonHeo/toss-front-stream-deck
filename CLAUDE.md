# 이 저장소에서 작업할 때

토스 프론트(결제 단말)를 LineageOS 로 바꿔 스트림덱으로 쓰는 프로젝트다. `builder/`(설치 도구), `kiosk/`(덱 앱), `macos/`(Mac 연결 프로그램), `protocol/`(통신 규격)로 나뉜다.

## README 갱신 규칙

루트 `README.md` 는 GitHub 첫 화면이고, Windows 사용자가 처음부터 따라 하는 설치 문서다.
**기능을 고치거나 추가하면 같은 작업 안에서 README 도 고친다.** 아래 표에서 바꾼 것에 해당하는 절을 찾아 고친다.

| 바꾼 것 | README 에서 고칠 곳 |
|---|---|
| `builder/tf.py` 의 명령·옵션·폴더 기본값 | 0 설치 순서, 5·6 세대별 설치 |
| 도구가 내는 오류 문구 | 9 장애 대응·복원 표 |
| `tf.py setup` 이 받는 것, `common.py`(의존성·Docker·adb·Python 버전) | 3 PC 준비 |
| 기기 진입·연결(`gen1.connect`, `common.wait_steady`, Zadig 안내) | 3-5 USB 드라이버 설치, 4 기기 연결 |
| `gen1.py` 의 조립 스크립트, `gen2/build.py` 가 바꾸는 파티션·이미지·GSI | 2 설치 OS·변경 영역 |
| 백업 범위(`gen1.backup`, `gen2/backup.py`) | 2 백업 범위 |
| 실기에서 새로 확인한 것, 새 기종·펌웨어 | 1 확인한 기종·범위, 맨 위 모델 목록 |
| `kiosk/` 의 설치 절차·관리 메뉴·화면 고정 동작 | 7 덱 앱 설치 |
| `macos/` 의 실행·페어링 방법, Windows PC 프로그램 추가 | 8 PC 와 연결 |
| 폴더 구성, 시험 방법, `VERSION` 파일·버전 규칙 | 10 개발자용 |

`protocol/` 의 메시지 규격은 `protocol/README.md` 에 적고, 루트 README 는 링크만 둔다.

쓰는 방법:

- 실기에서 확인한 것만 "확인"으로 적는다. 가짜 기기 시험이나 추정은 그렇다고 밝힌다. 확인 범위가 바뀌면 1절도 같이 고친다.
- 도구 출력이 README 제목을 가리키는 곳이 있다(`grep -rn 'README 의' builder`). 제목을 바꾸면 그 문구도 같이 바꾼다.
- 목차와 절 사이 링크는 `<a id="..."></a>` 앵커로 건다. 절을 더하면 목차에도 넣는다.
- 명령은 Windows PowerShell 기준(`python tf.py ...`, `C:\tfdeck`)으로 쓰고 Mac 은 따로 적는다. 문체는 합니다체, 단계는 짧게.
- 기기 시리얼, 백업 내용, 개인 경로는 적지 않는다.
- 내부 리팩터링이나 시험만 바꾼 경우처럼 README 에 드러나지 않는 변경이면 고치지 않아도 된다.

## 버전

덱 앱·Mac·Windows·설치 도구는 각자 `kiosk/VERSION`, `macos/VERSION`, `windows/VERSION`, `builder/VERSION` 한 줄로 버전을 적는다. 다른 곳에 버전 숫자를 따로 적지 않는다.

- 덱 앱·Mac·Windows 의 앞자리는 통신 규격 번호(`protocol`)와 같다. 규격 번호를 올리면 셋의 앞자리를 함께 올리고 뒤를 `.0.0` 으로 둔다. 플랫폼별 시험이 어긋나면 실패한다.
- 버전은 사용자가 내보내자고 할 때 올린다. 기능 커밋마다 올리지 않는다.
- 태그는 `deck-v`, `mac-v`, `windows-v`, `builder-v` 뒤에 버전을 붙인다.

## 마무리 검사 훅

`.claude/settings.json` 의 Stop 훅(`.claude/hooks/readme-check.sh`)이, 기능 코드가 작업 트리에서 바뀌었는데 `README.md` 는 그대로일 때 마무리 전에 한 번 알린다. 같은 변경에 대해서는 다시 알리지 않는다.
알림을 받으면 위 표로 README 를 고치거나, README 에 드러나지 않는 변경이라고 밝히고 마무리한다.
