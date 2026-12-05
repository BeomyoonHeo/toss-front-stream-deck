# 덱 통신 규격 v2

키오스크의 app 과 데스크톱의 handler(macOS, Windows)가 주고받는 메시지 규격이다.
세 프로그램이 공유하는 것은 이 문서와 `fixtures/` 의 예제 메시지다.
v2 는 규격과 예제만 정했고, app 과 handler 는 아직 v1 으로 동작한다.
v1 에서 바뀐 것은 맨 아래 [v1 에서 바뀐 것](#v1-에서-바뀐-것)에 모아 두었다.

## 역할

- **handler 가 설정의 주인이다.** 레이아웃을 만들고 저장하는 쪽은 handler 이고, app 은 받은 것을 그리고 캐시한다.
- **동작 실행도 handler 가 한다.** app 은 어떤 키가 눌렸는지만 보낸다. 그 키가 무엇을 하는지는 모른다.
- **키 모양은 app 이 그린다.** handler 는 이미지가 아니라 모양 값(아이콘, 라벨, 값 텍스트, 켜짐 여부, 막대)을 보낸다.
  handler 가 두 벌(Swift, C#)이라 각자 그리면 모양이 어긋나기 때문이다.
- **테마는 app 이 갖고 있다.** handler 는 app 이 알려 준 목록에서 어떤 테마를 쓸지만 고른다.
  테마의 값은 `kiosk/app/src/main/assets/themes.json` 에 있다.
- **배치는 양쪽이 같은 규칙으로 바꾼다.** handler 는 설정 화면에서, app 은 덱의 편집 모드에서 키를 옮긴다.
  둘 다 [배치 규칙](#배치-규칙)을 따른다. 덱에서 바꾼 배치는 `edit` 로 보내고, 저장은 handler 가 한다.
- 키오스크 한 대는 컴퓨터 한 대에만 페어링된다.

## 연결

app 이 서버이고 handler 가 접속한다. 데스크톱은 나가는 연결만 하므로 방화벽 수신 허용이 필요 없다.

| 항목 | 값 |
|---|---|
| app 수신 포트 | TCP 47800 |
| mDNS 서비스 | `_tfdeck._tcp`, TXT 에 `id=<device_id>`, `v=2` |

- **USB**: handler 가 `adb forward tcp:<빈 포트> tcp:47800` 을 걸고 `127.0.0.1:<빈 포트>` 로 접속한다.
  app 쪽에서는 상대 주소가 127.0.0.1 로 보이고, app 은 이것으로 USB 접속임을 안다.
- **Wi-Fi**: handler 가 mDNS 로 페어링된 `device_id` 를 찾아 그 주소의 47800 으로 접속한다.
  처음 페어링할 때는 사용자가 handler 화면에서 고른 기기에 접속한다.
- **세션은 하나다.** 새 연결이 인증을 마치면 app 은 이전 연결을 닫는다.
- **USB 우선은 handler 가 지킨다.** USB 로 기기가 보이면 USB 로 접속하고, 사라지면 Wi-Fi 로 다시 접속한다.

## 프레임

```
+----------------------+------------------------+
| 길이 N (4바이트, BE) | JSON 객체 (UTF-8, N바이트) |
+----------------------+------------------------+
```

- N 은 1 MiB(1,048,576) 이하다. 넘으면 연결을 끊는다.
- 모든 메시지에 `type` 이 있다. 필드 이름은 snake_case 다.
- 모르는 `type` 과 모르는 필드는 무시한다.

## 접속 순서

```
handler                                  app
   | -- hello ---------------------------> |
   | <-------------------------- hello --- |
   |                                       |
   |  (Wi-Fi, 페어링된 컴퓨터)                |
   | -- auth ----------------------------> |
   | <--------------------------- auth --- |
   |                                       |
   |  (코드 페어링: 사용자가 페어링을 시작했을 때)   |
   | -- pair_begin ----------------------> |
   | <-------------------- pair_public --- |
   | -- pair_reveal ---------------------> |   양쪽 화면에 같은 6자리 코드
   | -- pair_confirm --------------------> |   Mac 에서 승인했을 때
   | <-------------------- pair_result --- |   덱에서도 승인했을 때 true
   |                                       |
   |  (USB, 페어링 안 됨 또는 다른 호스트)      |
   | -- pair ----------------------------> |   다른 호스트를 교체할 때는 화면에서 확인
   | <-------------------- pair_result --- |
   |                                       |
   | -- layout --------------------------> |   app 의 layout_hash 가 다르거나 방금 페어링했을 때
   | <-------------------- need_assets --- |   없는 아이콘이 있을 때만
   | -- asset (필요한 만큼) ---------------> |
   | <--------------------- need_chunk --- |   대기 화면 파일이 없거나 덜 받았을 때
   | -- chunk ---------------------------> |   need_chunk 하나에 chunk 하나, 다 받을 때까지
   | -- update (상태가 있는 키 전부) ------> |
   | -- media ---------------------------> |
   |                                       |
   | <-------------------------- press --- |
   |                                       |
   |  (덱에서 편집할 때)                      |
   | <------------------------ editing --- |   편집 모드에 들어감
   | <--------------------------- edit --- |   완료를 눌렀고 바뀐 것이 있을 때
   | <------------------------ editing --- |   편집 모드에서 나옴
   | -- edit_result ---------------------> |
   | -- layout --------------------------> |   받아들였으면 새 배치
```

접속 직후 handler 는 상태를 전부 다시 보낸다. app 은 연결이 끊길 때 상태를 버리기 때문이다.

## 메시지

### hello

handler → app:

```json
{"type":"hello","protocol":2,"host_id":"8f1c…","host_name":"작업용 Mac","nonce":"<base64 16바이트>"}
```

app → handler:

```json
{"type":"hello","protocol":2,"device_id":"3a90…","nonce":"<base64 16바이트>",
 "screen":{"width_px":800,"height_px":1280,"density":1.75},
 "themes":[{"id":"vfd","name":"형광 표시창"},{"id":"cockpit","name":"조종석"}],
 "paired_host_id":"8f1c…","layout_hash":"b7e2…"}
```

- `protocol` 이 서로 다르면 `error`(`unsupported_protocol`)를 보내고 끊는다.
- `host_id`, `device_id` 는 각자 처음 실행할 때 만들어 저장하는 UUID 다.
- `screen` 은 회전하지 않은 상태(rotation 0)의 값이다. dp = px ÷ density.
- `themes` 는 app 이 그릴 수 있는 테마 목록이다. 첫 번째가 기본 테마다. handler 는 이 목록으로 선택 화면을 만든다.
- `paired_host_id`, `layout_hash` 는 없으면 `null` 이다.
- `nonce` 는 연결마다 새로 만든다.

### pair_begin, pair_public, pair_reveal, pair_confirm (코드 페어링)

덱을 뜯지 않고 Wi-Fi 로 페어링하는 방법이다. 덱과 컴퓨터 화면에 같은 6자리 코드가 뜨고, 사람이 양쪽에서 승인한다.
어느 접속에서든 쓸 수 있고, 이미 페어링된 컴퓨터가 다시 페어링해도 된다. `hello` 를 주고받은 뒤 `auth` 대신 시작한다.

```json
{"type":"pair_begin","commitment":"<base64 32바이트>"}
{"type":"pair_public","public_key":"<base64 65바이트>"}
{"type":"pair_reveal","public_key":"<base64 65바이트>","nonce":"<base64 16바이트>"}
{"type":"pair_confirm"}
{"type":"pair_result","accepted":true}
```

1. handler 는 일회용 P-256 키 쌍과 16바이트 난수 `nonce` 를 만들고, `commitment = SHA-256(handler_public_key + nonce)` 를 보낸다.
2. app 은 일회용 P-256 키 쌍을 만들어 공개 키를 보낸다.
3. handler 는 공개 키와 `nonce` 를 밝힌다. app 은 `commitment` 와 맞는지 확인하고, 틀리면 `error`(`pair_failed`)를 보내고 끊는다.
4. 양쪽이 코드를 계산해 화면에 띄운다.
   - `c = SHA-256("tfdeck pair code" + handler_public_key + app_public_key + nonce)`
   - 코드 = `c` 의 앞 4바이트를 빅엔디언 부호 없는 정수로 읽고 1,000,000 으로 나눈 나머지, 0 을 채운 6자리
5. 컴퓨터에서 사람이 코드가 같다고 승인하면 handler 가 `pair_confirm` 을 보낸다. 거절하면 `error`(`pair_rejected`)를 보내고 끊는다.
6. 덱에서 사람이 승인했고 `pair_confirm` 도 받았으면 app 이 `pair_result`(`true`)를 보낸다.
   덱에서 거절했거나 `pair_reveal` 뒤 60초 안에 둘 다 모이지 않으면 `pair_result`(`false`)를 보내고 끊는다.
7. 양쪽이 같은 키를 만들어 상대의 식별자와 함께 저장한다. 이후 Wi-Fi 접속은 이 키로 `auth` 를 한다.
   - `key = HKDF-SHA256(IKM = ECDH 공유값(x 좌표 32바이트), salt = nonce, info = "tfdeck pair key" + handler_public_key + app_public_key, 길이 32)`

- 공개 키는 압축하지 않은 X9.63 형식(`04` + X + Y, 65바이트)이다. 문자열은 UTF-8 바이트, `+` 는 바이트 이어 붙이기다.
- **commitment 를 먼저 보내는 이유**: 중간에서 가로채는 공격자가 양쪽 코드를 맞추려고 키를 골라 볼 수 없게 한다.
  handler 는 app 의 공개 키를 보기 전에 자기 값을 확정하고, app 은 handler 의 값을 보기 전에 공개 키를 보낸다.
- **양쪽에서 승인하는 이유**: 덱 승인은 덱 앞에 있는 사람만 페어링하게 한다.
  컴퓨터 승인은 같은 네트워크의 가짜 덱이 컴퓨터와 페어링해서 키 누름을 보내는 것을 막는다.
- 코드를 확인하는 동안에도 `ping`, `pong` 은 계속한다.
- 다른 컴퓨터와 페어링돼 있던 app 이 수락하면 이전 컴퓨터의 레이아웃과 대기 화면 파일을 버린다.
  handler 는 `accepted` 가 `true` 면 `layout_hash` 와 상관없이 `layout` 을 보낸다.

### pair, pair_result (USB)

USB 접속에서만 쓴다. 다른 접속에서 `pair` 가 오면 app 은 `error`(`bad_message`)를 보내고 끊는다.

```json
{"type":"pair","key":"<base64 32바이트>"}
{"type":"pair_result","accepted":true}
```

- 키는 handler 가 만든다. 양쪽이 상대의 식별자와 함께 저장한다.
- app 에 저장된 호스트가 없거나 같은 `host_id` 면 바로 수락한다.
- 다른 `host_id` 가 저장돼 있으면 app 이 화면에서 교체 확인을 받는다. 거절하면 `accepted` 는 `false` 이고 app 이 연결을 끊는다.
  handler 는 응답을 60초까지 기다린다.
- 교체를 수락하면 app 은 이전 컴퓨터의 레이아웃과 대기 화면 파일을 버린다.
  handler 는 `accepted` 가 `true` 면 `layout_hash` 와 상관없이 `layout` 을 보낸다.
- USB 접속에는 `auth` 가 없다. 케이블을 꽂을 수 있는 사람을 믿는다.
  app 은 기기 안(127.0.0.1)에서 들어온 접속을 모두 USB 접속으로 본다. 키오스크에는 이 앱만 돈다는 전제다.

### auth

Wi-Fi 접속에서 `hello` 뒤에 양쪽이 한 번씩 보낸다.

```json
{"type":"auth","mac":"<base64 32바이트>"}
```

- handler 가 보내는 값: `HMAC-SHA256(key, "handler" + app_nonce + handler_nonce)`
- app 이 보내는 값: `HMAC-SHA256(key, "app" + handler_nonce + app_nonce)`
- nonce 는 base64 를 푼 바이트를 쓴다. `+` 는 바이트 이어 붙이기다.
- 값이 틀리거나 app 이 페어링되지 않았으면 `error`(`auth_failed` 또는 `not_paired`)를 보내고 끊는다.
- Wi-Fi 접속에서 app 은 `hello` 를 보낸 뒤 `auth` 나 `pair_begin` 을 기다린다. 페어링되지 않았어도 먼저 끊지 않는다.

**한계**: 접속할 때 상대를 확인할 뿐이고, 이후 프레임은 암호화하지도 서명하지도 않는다.
같은 네트워크에서 내용을 볼 수 있고, TCP 연결을 가로챌 수 있는 공격자는 프레임을 끼워 넣을 수 있다.

### layout

```json
{"type":"layout","hash":"b7e2…","rotation":0,"columns":3,"rows":5,"theme":"vfd",
 "pages":[
   {"keys":[
     {"id":"browser","x":0,"y":0,"w":1,"h":1,"icon":"9c41…","label":"브라우저"},
     {"id":"volume","x":1,"y":0,"w":2,"h":1,"icon":"1d07…","tint":true,"label":"볼륨"},
     {"id":"music","kind":"media","x":0,"y":3,"w":3,"h":2}
   ]}
 ],
 "idle":{"after_s":300,"file":{"hash":"4c7a…","kind":"video","size":6200000}}}
```

- `hash` 는 handler 가 정하는 임의의 문자열이다. app 은 저장했다가 `hello` 에 그대로 돌려준다.
- `rotation` 은 0, 90, 180, 270 중 하나다. 0 이 세로이고 기본값이다.
- `columns`, `rows` 는 그 방향에서 화면에 보이는 칸 수다. app 은 둘을 맞바꾸지 않는다.
  방향을 바꿀 때 키를 다시 놓는 것은 handler 이고, [배치 규칙](#배치-규칙)의 다시 놓기를 따른다.
- 키의 자리는 `x`, `y`(왼쪽 위 칸, 0부터), 크기는 `w`, `h`(칸 수, 1 이상)다. 넷 다 꼭 넣는다.
- 한 쪽 안에서 키는 서로 겹치지 않고, 모두 칸 안에 있어야 한다.
  app 은 칸을 벗어나거나 앞에 나온 키와 겹치는 키를 그리지 않는다.
- 키가 없는 칸이 빈칸이다. `null` 은 쓰지 않는다.
- `keys` 는 읽는 순서(`y` 가 작은 것 먼저, 같으면 `x` 가 작은 것 먼저)로 나열한다. 같은 배치가 같은 JSON 이 되게 하려는 것이다.
- `pages` 에는 쪽이 하나 이상 있다. 키가 없는 쪽도 된다.
- `id` 는 layout 전체에서 하나뿐이고, `media.` 로 시작할 수 없다.
- `kind` 를 생략하면 보통 키다. `"media"` 는 [음악 위젯](#음악-위젯)이다.
  app 이 모르는 `kind` 는 그리지 않지만 그 자리는 차지한 것으로 본다.
- `theme` 은 `hello` 의 `themes` 에 있는 `id` 다. 없거나 app 이 모르는 값이면 기본 테마로 그린다.
  테마는 색, 모양, 글꼴만 바꾼다. 키의 위치와 크기, 눌리는 영역은 바꾸지 않는다.
- `idle` 은 [대기 화면](#대기-화면) 설정이다. 없거나 `null` 이면 대기 화면을 쓰지 않는다.
- 키에 넣는 모양 값은 기본 모양이다. `update` 가 오기 전과 연결이 끊긴 동안 이 모양으로 보인다.
- `layout` 을 받으면 app 은 이전 상태를 모두 버린다. 편집 중이었으면 편집을 끝내고 덱에서 바꾼 것을 버린다.
- `hash` 가 지금과 다른 `layout` 을 받으면 app 은 대기 화면을 닫고 시간을 처음부터 다시 센다.
  설정 화면에서 바꾼 결과를 덱에서 바로 볼 수 있게 하려는 것이다.

모양 값 (전부 생략 가능, 음악 위젯은 쓰지 않음):

| 필드 | 형식 | 뜻 |
|---|---|---|
| `icon` | 문자열 | 아이콘의 asset 해시 |
| `tint` | 불리언 | 아이콘을 글자색 한 가지로 칠한다. 이미지에서는 불투명도만 쓴다 |
| `label` | 문자열 | 키 이름 |
| `value` | 문자열 | 값 텍스트. 예: `"45%"` |
| `on` | 불리언 | 켜짐 강조 |
| `level` | 0~1 | 막대 길이 |

볼륨이나 마이크 같은 단색 아이콘에는 `tint` 를 켠다. 그래야 어두운 테마와 켜진 키에서도 보인다.
`tint` 가 없는 아이콘(앱 아이콘)은 테마에 따라 원본 색으로 그리거나, 밝기만 남겨 테마 색으로 바꿔 그린다.

여러 칸을 차지하는 키는 같은 모양 값을 크게 그린다. 어떻게 키울지는 app 이 정한다.

### 음악 위젯

`kind` 가 `"media"` 인 키다. `media` 메시지의 곡 정보와 이전·재생/정지·다음 버튼을 그린다.

- layout 전체에 하나까지다. 둘째부터는 그리지 않는다.
- 크기에 따라 보이는 것이 다르다. handler 의 미리보기도 이 표대로 그린다.

  | 크기 | 보이는 것 |
  |---|---|
  | 1×1 | 재생/정지 버튼 |
  | 높이 1, 너비 2~4 | 곡 정보 창, 재생/정지 버튼 |
  | 높이 1, 너비 5 이상 | 곡 정보 창, 이전·재생/정지·다음 버튼 |
  | 높이 2 이상, 너비 1 | 위에 곡 정보 창, 아래에 재생/정지 버튼 |
  | 높이 2 이상, 너비 2 이상 | 위에 곡 정보 창, 아래에 이전·재생/정지·다음 버튼 |

- `media` 의 `session` 이 `null` 이면 창에 재생 중인 음악이 없다고 쓰고 버튼을 흐리게 그린다. 버튼은 눌린다.
- 버튼을 누르면 예약된 `id` 로 `press` 를 보낸다: `media.prev`, `media.toggle`, `media.next`.
  곡 정보 창을 누르면 아무것도 보내지 않는다.

### 대기 화면

`layout` 의 `idle` 이다. 덱을 만지지 않은 채 시간이 지나면 화면 전체에 사진이나 동영상을 띄운다.

```json
"idle":{"after_s":300,"file":{"hash":"4c7a…","kind":"video","size":6200000}}
```

- `after_s` 는 덱을 마지막으로 만진 뒤 대기 화면을 띄울 때까지의 초다. 10 이상이다.
- `file` 은 보여 줄 파일이다. `null` 이면 검은 화면을 띄운다.
  - `hash`: 파일 바이트의 SHA-256 (16진수 소문자)
  - `kind`: `"image"`(PNG, JPEG) 또는 `"video"`(MP4, H.264)
  - `size`: 바이트 수. 64 MiB(67,108,864) 이하다. 넘으면 app 은 파일이 없는 것으로 본다.
- handler 는 파일을 덱에 맞게 만들어 보낸다. 긴 변은 1280 px 이하이고, 동영상에는 소리 트랙을 넣지 않는다.
  GIF 는 handler 가 MP4 로 바꿔 보낸다. app 이 그릴 형식을 둘로 줄이려는 것이다.
- app 이 지키는 것:
  - 화면을 꽉 채우고, 넘치는 가장자리는 가운데를 기준으로 자른다. 동영상은 소리 없이 반복한다.
  - 대기 화면에서 첫 터치는 대기 화면만 닫는다. 그 터치로는 `press` 를 보내지 않는다.
  - 편집 모드와 확인 화면(페어링 코드, 호스트 교체)이 떠 있는 동안에는 띄우지 않는다.
  - 설정과 파일을 레이아웃과 함께 저장해서, 연결이 끊긴 동안에도 띄운다.
  - 파일은 `need_chunk` 로 받는다. 다 받기 전에는 이전 파일을 쓰고, 이전 파일도 없으면 검은 화면을 띄운다.
    파일을 읽지 못해도 검은 화면을 띄운다.
  - 지금 layout 의 파일과 받는 중인 파일만 남기고 나머지는 지운다.

### asset, need_assets

```json
{"type":"need_assets","hashes":["9c41…","1d07…"]}
{"type":"asset","hash":"9c41…","data":"<base64>"}
```

- `hash` 는 이미지 바이트의 SHA-256(16진수 소문자)이다. app 은 받은 뒤 해시를 확인하고, 다르면 버린다.
- 이미지는 PNG 또는 JPEG 이고 512 KiB 이하다. 넘으면 app 은 버린다. 키 아이콘은 256×256 을 권장한다.
- app 은 `layout`, `update`, `media` 가 캐시에 없는 해시를 가리킬 때 `need_assets` 를 보낸다.
  도착할 때까지는 아이콘 없이 그린다.
- handler 는 자기가 보낸 해시라면 언제든 다시 보낼 수 있어야 한다. app 은 캐시를 비울 수 있다.
- 대기 화면 파일은 asset 이 아니다. `need_chunk` 로 받는다.

### need_chunk, chunk

대기 화면 파일처럼 프레임 하나에 들어가지 않는 파일을 나눠 받는다.

```json
{"type":"need_chunk","hash":"4c7a…","offset":0}
{"type":"chunk","hash":"4c7a…","offset":0,"data":"<base64>"}
```

- app 은 layout 의 `idle.file` 을 다 갖고 있지 않으면 `need_chunk` 를 보낸다. `offset` 은 이미 받은 바이트 수다.
  끊겼다가 다시 접속하면 받은 데까지 이어서 받는다.
- handler 는 `need_chunk` 하나에 `chunk` 하나로 답한다. `data` 는 `offset` 부터의 바이트로, 1바이트 이상 512 KiB 이하다.
- app 은 `chunk` 를 받으면 다음 `need_chunk` 를 보낸다. 한 번에 하나씩만 오가므로 큰 파일을 받는 동안에도 `update` 와 `press` 가 밀리지 않는다.
- app 은 지금 받는 파일이 아니거나 `offset` 이 받은 바이트 수와 다른 `chunk` 를 버린다.
- 다 받으면 app 은 해시를 확인한다. 다르면 지우고 처음부터 다시 받는다. 한 연결에서 두 번 연달아 틀리면 그 연결에서는 더 받지 않는다.
- handler 는 지금 layout 의 파일이 아닌 `hash` 나 파일 크기 이상의 `offset` 에는 답하지 않는다.

### update

키 하나의 모양을 바꾼다. PC 상태 표시는 전부 이 메시지다.

```json
{"type":"update","id":"volume","value":"45%","level":0.45,"on":false}
```

- 들어 있는 필드만 바뀐다. `null` 을 넣으면 그 필드는 기본 모양으로 돌아간다.
- 값은 항상 현재 값 그대로 보낸다 (증감이 아니다). app 은 밀리면 같은 키의 중간 값을 건너뛴다.
- 모르는 `id` 와 음악 위젯의 `id` 는 무시한다.

### media

음악 재생 상태다. [음악 위젯](#음악-위젯)이 이 값을 그린다.

```json
{"type":"media","session":{
  "app":"Spotify","title":"곡 제목","artist":"아티스트","art":"5e2a…",
  "playing":true,"position_ms":63000,"duration_ms":215000}}

{"type":"media","session":null}
```

- 매번 전체 상태를 보낸다. `playing` 외에는 생략할 수 있다.
  handler 가 곡 정보를 읽지 못하는 환경에서는 창이 비고 버튼만 동작한다.
- 곡이 바뀔 때, 재생·일시정지할 때, 탐색할 때 보낸다. 매초 보내지 않는다.
  `playing` 이 `true` 인 동안 app 이 `position_ms` 를 스스로 늘려 그린다.
- layout 에 음악 위젯이 없어도 handler 는 보내도 된다. app 은 받아 두기만 한다.
- 어떤 프로그램을 음악 프로그램으로 볼지는 handler 설정이다.

### press

```json
{"type":"press","id":"browser"}
```

- 키를 눌렀다 뗐을 때 한 번 보낸다. 하나도 빠뜨리지 않고 순서대로 보낸다.
- 연결이 끊긴 동안의 입력은 보내지 않고 버린다. 나중에 한꺼번에 실행되면 안 되기 때문이다.
- 누른 결과는 app 이 미리 그리지 않는다. handler 가 `update` 로 알려 줄 때만 모양이 바뀐다.
- 음악 위젯의 버튼은 예약된 `id` 로 보낸다: `media.prev`, `media.toggle`, `media.next`.
- 길게 눌러 편집 모드에 들어간 누름과, 편집 모드에서의 누름은 보내지 않는다.

### editing, edit, edit_result

덱에서 키를 길게 누르면 편집 모드가 된다. 키를 옮기고, 크기를 바꾸고, 뺄 수 있다.
키를 더하거나 이름·모양을 바꾸는 것은 handler 에서만 한다. 덱에는 컴퓨터의 앱 목록이 없기 때문이다.

```json
{"type":"editing","active":true}
{"type":"edit","base":"b7e2…","pages":[
  {"keys":[{"id":"volume","x":1,"y":0,"w":2,"h":1},{"id":"cpu","x":0,"y":1,"w":1,"h":1},
           {"id":"browser","x":1,"y":1,"w":1,"h":1},{"id":"music","x":0,"y":3,"w":3,"h":2}]},
  {"keys":[{"id":"memory","x":0,"y":0,"w":1,"h":1}]}
]}
{"type":"edit_result","accepted":true}
{"type":"edit_result","accepted":false,"reason":"stale"}
```

- app 은 연결돼 있을 때만 편집 모드에 들어간다. 연결이 끊기면 편집을 끝내고 바꾼 것을 버린다.
- `editing` 은 편집 모드에 들어갈 때 `true`, 나올 때 `false` 로 보낸다. handler 는 설정 화면에 덱에서 편집 중이라고 보여 줄 수 있다.
- 덱에서 키를 옮기고 크기를 바꾸는 것은 [배치 규칙](#배치-규칙)의 놓기를 따른다.
  자리가 없어 넘친 키는 다음 쪽으로 가므로 쪽 수가 늘 수 있다.
- 완료를 눌렀고 바뀐 것이 있으면 app 은 `edit` 를 보내고, 그다음 `editing`(`false`)를 보낸다.
  - `base` 는 편집을 시작한 layout 의 `hash` 다.
  - `pages` 는 편집한 뒤의 모든 쪽이다. 키마다 `id`, `x`, `y`, `w`, `h` 만 넣고, 쪽 안에서 읽는 순서로 나열한다.
  - 빠진 `id` 는 덱에서 뺀 키다.
- handler 는 다음을 확인한다.
  - `base` 가 지금 layout 의 `hash` 와 같은가. 아니면 `reason` 은 `"stale"` 이다.
  - 모든 `id` 가 지금 layout 에 있고 한 번씩만 나오는가. 쪽이 하나 이상이고, 키가 칸 안에 있고 서로 겹치지 않는가.
    아니면 `reason` 은 `"invalid"` 다.
- 받아들이면 `edit_result`(`true`)를 보내고, 빠진 키를 지우고 자리와 크기를 바꿔 저장한 뒤, 새 `hash` 로 `layout` 을 보낸다.
- 거절하면 `edit_result`(`false`)만 보낸다.
- app 은 `edit` 를 보낸 뒤 편집한 배치를 그대로 보여 준다. 거절되거나 그 전에 연결이 끊기면 마지막으로 받은 layout 으로 돌아간다.

### ping, pong

```json
{"type":"ping"}
{"type":"pong"}
```

- handler 가 5초마다 `ping` 을 보내고 app 이 `pong` 으로 답한다.
- 어느 쪽이든 15초 동안 아무것도 받지 못하면 연결을 끊는다.

### error

```json
{"type":"error","code":"auth_failed","message":"사람이 읽을 설명"}
```

보낸 쪽이 바로 연결을 끊는다.

| code | 경우 |
|---|---|
| `unsupported_protocol` | `protocol` 값이 다름 |
| `not_paired` | Wi-Fi 접속인데 app 에 페어링 정보가 없음 |
| `auth_failed` | `auth` 값이 틀림 |
| `pair_failed` | 코드 페어링에서 `commitment` 가 맞지 않거나 공개 키가 잘못됨 |
| `pair_rejected` | 컴퓨터에서 사람이 코드 페어링을 거절함 |
| `bad_message` | 프레임을 해석할 수 없거나 순서에 맞지 않는 메시지 |

## 배치 규칙

키를 옮기거나 크기를 바꾸면 겹친 키만 비켜 나고, 일부러 비워 둔 칸은 그대로 남는다.
handler 와 app 이 같은 결과를 내도록 순서와 동점 처리까지 정한다. 구현은 `fixtures/arrange.json` 의 경우를 모두 통과해야 한다.

**용어**

- 키는 칸 단위 사각형 (`x`, `y`, `w`, `h`)이다. 두 키가 칸을 하나라도 같이 차지하면 겹친다고 한다.
- **읽는 순서**: `y` 가 작은 것이 먼저이고, 같으면 `x` 가 작은 것이 먼저다.
- **첫 빈자리**(`w`, `h`): `y` = 0 부터, 같은 `y` 안에서는 `x` = 0 부터 차례로 보며
  `w`×`h` 사각형이 칸 안에 들어가고 그 쪽의 어떤 키와도 겹치지 않는 첫 (`x`, `y`)다.
- **넘기기**: 넘친 키를 원래 쪽 다음 쪽부터 차례로 보며 첫 빈자리에 넣는다. 끝까지 없으면 맨 뒤에 빈 쪽을 만들어 넣는다.
  넣기 전에 `w` 는 `columns` 이하로, `h` 는 `rows` 이하로 줄인다.

**놓기** — 키 M 을 쪽 하나의 (`x`, `y`, `w`, `h`)에 둔다. 옮기기, 크기 바꾸기, 새 키 넣기가 모두 이것이다.

1. 크기 바꾸기는 왼쪽 위를 그대로 두고 `w` 를 1~(`columns` − `x`), `h` 를 1~(`rows` − `y`)로 자른다.
   그 밖에는 `w` 를 1~`columns`, `h` 를 1~`rows` 로 자른 뒤 `x` 를 0~(`columns` − `w`), `y` 를 0~(`rows` − `h`)로 자른다.
2. 그 쪽의 다른 키 가운데 M 과 겹치는 것을 읽는 순서로 줄 세운다. 겹치지 않는 키와 M 은 그 자리에 고정한다.
3. 줄의 앞에서부터 키 D 마다, D 의 크기 그대로 칸 안에 들어가고 고정된 키와 겹치지 않는 자리 가운데 가장 좋은 곳으로 옮기고 고정한다.
   좋은 자리를 고르는 기준은 다음 순서다.
   1. D 의 원래 (`x`, `y`)와의 거리 제곱 (Δx² + Δy²)이 작은 곳
   2. M 이 같은 쪽 안에서 옮겨진 경우, M 이 떠난 사각형과 겹치는 곳
   3. 읽는 순서로 앞선 곳
4. 자리가 없는 키는 줄 순서대로 넘긴다.

**쪽 p 부터 넣기** — 쪽 p 부터 차례로 첫 빈자리를 찾아 넣는다. 끝까지 없으면 맨 뒤에 빈 쪽을 만들어 넣는다.
handler 가 키를 다른 쪽으로 보낼 때(원래 쪽에서 뺀 뒤)와 새 키를 빈칸에 바로 넣을 때 쓴다.

**다시 놓기** — `columns`, `rows` 나 방향이 바뀌었을 때 쪽마다 한다.

1. 방향은 그대로이고 칸 수만 바뀌었으면, 새 칸 안에 그대로 들어가는 키는 그 자리에 둔다. 방향이 바뀌었으면 모두 다시 놓는다.
2. 남은 키는 `w` 를 `columns` 이하, `h` 를 `rows` 이하로 줄인 뒤 원래 읽는 순서대로 하나씩 첫 빈자리에 넣는다.
3. 그래도 못 들어간 키가 있으면 2 를 처음부터 다시 하되, 넓이(`w`×`h`)가 큰 키부터, 넓이가 같으면 원래 읽는 순서로 넣는다.
   못 들어간 키가 더 적은 쪽의 결과를 쓰고, 같으면 2 의 결과를 쓴다.
4. 모든 쪽을 마친 뒤, 못 들어간 키를 쪽 순서대로, 같은 쪽 안에서는 넣으려던 순서대로 넘긴다.

방향을 바꿨다가 되돌려도 원래 배치로 돌아오지는 않는다. 되돌리기는 handler 의 실행 취소로 한다.

## 연결이 끊겼을 때

- app 은 `update` 와 `media` 로 받은 상태를 모두 버리고, 캐시한 레이아웃을 기본 모양으로 흐리게 보여 준다.
- 편집 중이었으면 편집을 끝내고 덱에서 바꾼 것을 버린다.
- 대기 화면은 저장해 둔 설정과 파일로 계속 동작한다. 덜 받은 파일은 남겨 두었다가 다음 접속에서 이어 받는다.
- app 은 포트를 연 채로 다음 접속을 기다린다. 다시 접속하는 쪽은 handler 다.

## 예제 메시지

`fixtures/` 에 메시지마다 파일이 하나씩 있다. `handler/` 는 handler 가 보내는 것, `app/` 은 app 이 보내는 것이다.
app 의 테스트(`kiosk/app/src/test`)와 handler 의 테스트(`macos/Tests`)가 이 파일로 돈다. 그래서 세 구현이 어긋나지 않는다.

파일끼리 값이 맞물려 있다.

- `handler/auth.json`, `app/auth.json` 의 `mac` 은 `handler/pair.json` 의 `key` 와 두 `hello.json` 의 `nonce` 로 계산한 값이다.
- `handler/asset.json` 의 `hash` 는 그 `data` 의 SHA-256 이고, `handler/layout.json` 의 첫 번째 키가 이 아이콘을 쓴다.
- `app/need_assets.json` 은 캐시가 빈 app 이 `handler/layout.json` 을 받았을 때 보내는 것이다.
- `app/hello.json` 은 이 예제의 컴퓨터와 페어링돼 있고 `handler/layout.json` 을 저장해 둔 app 의 것이다.
- `handler/layout.json` 의 `idle.file` 은 `handler/chunk.json` 과 `handler/chunk_rest.json` 의 `data` 를 이은 PNG 다.
  `app/need_chunk.json` 은 처음 받을 때, `app/need_chunk_rest.json` 은 `handler/chunk.json` 을 받은 뒤 보내는 것이다.
- `app/edit.json` 은 `handler/layout.json` 의 1쪽에서 `mute` 를 빼고 `browser` 를 (1, 1)로 옮긴 결과다.
  `handler/edit_result.json` 은 이를 받아들인 답이고, `handler/edit_result_stale.json` 은 `base` 가 맞지 않을 때의 답이다.
- `pairing.json` 은 메시지가 아니라 코드 페어링 한 번의 값이다. 양쪽 비밀 키, ECDH 공유값, 코드, 만들어지는 키가 있다.
  `handler/pair_begin.json`, `app/pair_public.json`, `handler/pair_reveal.json` 은 이 비밀 키들과 `pair_reveal` 의 `nonce` 로 만든 것이다.
  테스트는 비밀 키를 주입해서 메시지와 코드, 키가 같은지 확인한다.
- `arrange.json` 은 메시지가 아니라 [배치 규칙](#배치-규칙)의 경우들이다. 경우마다 처음 배치, 한 일, 결과 배치, 넘긴 키 수가 있다.
  결과의 키는 쪽 안에서 읽는 순서로 나열돼 있다. 이 파일은 `tools/arrange.py` 로 만든다.

## v1 에서 바뀐 것

- `protocol` 과 mDNS TXT 의 `v` 가 2 다. v1 과는 접속하지 않는다.
- app 은 v1 에서 캐시한 레이아웃을 버리고, 처음 v2 로 접속할 때 `layout_hash` 를 `null` 로 보낸다.
- `layout` 의 키에 `x`, `y`, `w`, `h` 가 생겼고 `null` 빈칸이 없어졌다. 여러 칸을 차지하는 키를 쓸 수 있다.
- `columns`, `rows` 가 세로 기준에서 지금 방향 기준으로 바뀌었다. app 은 더 이상 맞바꾸지 않는다.
- 음악 패널이 저절로 뜨지 않는다. 음악은 `kind: "media"` 키(음악 위젯)로 놓는다.
- 대기 화면(`layout` 의 `idle`)과 파일을 나눠 받는 `need_chunk`, `chunk` 가 생겼다.
- 덱에서 편집하는 `editing`, `edit`, `edit_result` 와 [배치 규칙](#배치-규칙)이 생겼다.

## v2 에 없는 것

- 여러 컴퓨터에 동시에 페어링하기
- 프레임 암호화와 서명
- 슬라이더
- 대기 화면에 여러 파일을 번갈아 보여 주기
- 덱에서 키를 더하거나 이름·모양을 바꾸기
