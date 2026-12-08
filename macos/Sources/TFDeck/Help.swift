import AppKit
import Control
import SwiftUI

/// 도움말 글 하나. 글 안의 문장은 마크다운(굵게, 링크)이고, 링크는 [GuideLinks] 가 연다.
struct HelpArticle: Identifiable {
    enum Group: String, CaseIterable {
        case start = "시작하기", front = "토스 프론트", app = "설정 앱", link = "연결", trouble = "문제 해결"
    }

    enum Block {
        case lead(String)
        case heading(String)
        case text(String)
        case steps([String])
        case bullets([String])
        case note(String)
        case warning(String)
        case table([String], [[String]])
        /// 손동작: (SF Symbol, 제목, 설명)
        case gestures([(String, String, String)])
        /// 덱 앱 · 백그라운드 프로그램 · 설정 앱
        case parts
        /// 1·1.5세대와 2세대 그림
        case models
        /// 이 Mac 의 지금 상태
        case liveStatus
        case button(String, URL)
    }

    let id: String
    let group: Group
    let icon: String
    let title: String
    let blocks: [Block]
    var related: [String] = []

    static func find(_ id: String) -> HelpArticle? { all.first { $0.id == id } }

    /// 찾기에 쓰는 글자
    var searchText: String {
        blocks.map { block in
            switch block {
            case .lead(let s), .heading(let s), .text(let s), .note(let s), .warning(let s), .button(let s, _): s
            case .steps(let items), .bullets(let items): items.joined(separator: " ")
            case .table(let head, let rows): (head + rows.flatMap { $0 }).joined(separator: " ")
            case .gestures(let items): items.map { "\($0.1) \($0.2)" }.joined(separator: " ")
            case .parts, .models, .liveStatus: ""
            }
        }
        .joined(separator: " ")
    }
}

private let install = Guide.installURL.absoluteString

extension HelpArticle {
    static let all: [HelpArticle] = [
        // MARK: 시작하기
        HelpArticle(id: "intro", group: .start, icon: "book", title: "TF Deck은 무엇인가요", blocks: [
            .lead("TF Deck은 매장 계산대용 결제 단말인 **토스 프론트**를 Mac의 스트림덱처럼 쓰게 해 줘요. 덱의 키를 누르면 Mac에서 앱을 열고 소리를 조절하고, 덱은 Mac의 상태를 보여 줘요."),
            .heading("세 부분으로 나뉘어요"),
            .parts,
            .text("그래서 이 창을 닫아도 덱의 키는 동작해요. 덱의 키가 멈추는 건 백그라운드 프로그램을 껐을 때뿐이에요."),
        ], related: ["start", "deck-use", "background"]),
        HelpArticle(id: "start", group: .start, icon: "play.circle", title: "처음 설정 다시 하기", blocks: [
            .lead("처음 실행할 때 본 안내를 다시 열어요. 덱을 새로 연결하거나 다른 덱으로 바꿀 때 써요."),
            .button("처음 설정 안내 열기", URL(string: "tfdeck:onboarding")!),
            .steps([
                "토스 프론트에 덱 앱이 떠 있는지 확인해요.",
                "Mac에서 로그인 항목과 로컬 네트워크를 허용해요.",
                "덱을 골라 양쪽 화면의 6자리 숫자를 맞춰요.",
                "덱에서 다루는 법을 확인해요.",
            ]),
        ], related: ["pairing", "models"]),

        // MARK: 토스 프론트
        HelpArticle(id: "models", group: .front, icon: "rectangle.portrait", title: "쓸 수 있는 기종", blocks: [
            .lead("토스 프론트에 LineageOS를 설치하고 덱 앱을 올려서 써요. 설치는 Windows PC나 Mac에서 설치 도구로 해요."),
            .models,
            .table(["기종", "모델", "설치하는 OS", "덱 앱"], [
                ["1세대", "PLF00WH", "LineageOS 18.1", "아직 설치해 보지 않음"],
                ["1.5세대", "PLF02WH", "LineageOS 18.1", "확인"],
                ["2세대", "PLF20WH", "LineageOS 23.2", "OS 설치까지 확인"],
            ]),
            .warning("**설치하면 결제 기능과 기기의 앱·데이터가 지워져요.** 시작하기 전에 설치 도구로 기기 전체를 백업하세요."),
            .text("설치 순서와 기종별 방법은 [설치 안내 (GitHub)](\(install))에 있어요."),
        ], related: ["deck-use", "deck-screen"]),
        HelpArticle(id: "deck-use", group: .front, icon: "hand.tap", title: "덱에서 하는 것", blocks: [
            .lead("덱 화면에서 하는 손동작은 네 가지예요. 키를 넣거나 꾸미는 건 Mac의 설정 앱에서 해요."),
            .gestures([
                ("hand.tap", "누르기 — 키 동작", "키를 누르면 Mac에서 동작해요. 앱 키는 앱을 열고, 볼륨 위젯은 누르면 옆에 조절 창이 떠요. 키마다 하는 일은 [위젯](help:widgets)에 있어요."),
                ("arrow.left.and.right", "옆으로 밀기 — 쪽 넘기기", "쪽이 둘 이상이면 화면을 옆으로 밀어 넘겨요. 맨 윗줄 오른쪽 점이 몇 번째 쪽인지 알려 줘요."),
                ("hand.point.up.left", "길게 누르기 — 편집 모드", "키를 길게 누르면 편집 모드가 돼요. 끌어서 옮기고, 오른쪽 아래 모서리를 당겨 크기를 바꾸고, 왼쪽 위 **−**로 빼요. 겹친 키는 가까운 빈칸으로 비켜요. **완료**를 누르면 Mac에 저장돼요."),
                ("sidebar.left", "왼쪽 손잡이 — 덱 메뉴", "화면 왼쪽 가장자리의 손잡이를 누르면 메뉴가 열려요. **Wi-Fi**와 **기기 설정**으로 갈 수 있고, 설정에서 뒤로 가면 덱으로 돌아와요. 덱에는 소리 단추가 없어서 덱 자체의 **소리 크기**도 여기서 바꿔요. 메뉴에는 이 덱의 이름과 주소도 나와요. 손잡이는 위아래로 끌어 옮길 수 있어요."),
            ]),
            .note("편집은 Mac과 연결돼 있을 때만 돼요. 덱에서는 자리·크기·빼기만 할 수 있고, 키를 새로 넣는 건 Mac에서 해요."),
        ], related: ["deck-screen", "keys", "idle"]),
        HelpArticle(id: "deck-screen", group: .front, icon: "info.circle", title: "덱 화면 읽기", blocks: [
            .lead("덱 화면 맨 윗줄은 연결 상태를 알려 줘요. 키 동작이 이상하면 먼저 여기를 보세요."),
            .bullets([
                "**연결됨** — 점이 채워져 있고 ‘…에 Wi-Fi로 연결됨’이 보여요.",
                "**연결 끊김** — 점이 비어 있고 아래에 ‘컴퓨터와 연결이 끊겼어요’가 떠요. 키를 눌러도 Mac에 가지 않아요. 저절로 다시 이어져요.",
                "**어두워짐** — 끊긴 채로 60초 동안 만지지 않으면 화면을 가장 어둡게 해요. 만지면 밝아져요.",
                "**꺼짐** — Mac 화면이 꺼지거나 Mac이 잠들거나 꺼지면 덱 화면도 꺼져요. 만져도 켜지지 않고, Mac 화면이 켜지면 같이 켜져요.",
                "**연결한 적 없음** — ‘컴퓨터를 기다리고 있어요’가 보여요. Mac에서 이 덱을 골라 연결하세요.",
            ]),
            .heading("대기 화면"),
            .text("Mac에서 대기 화면을 켜 두면, 덱을 마지막으로 만진 뒤 정한 시간이 지나 사진이나 동영상이 떠요. 대기 화면에서 처음 누르면 덱 화면으로만 돌아오고 키는 눌리지 않아요."),
        ], related: ["t-dark", "idle", "t-drop"]),
        HelpArticle(id: "landscape", group: .front, icon: "rotate.right", title: "가로로 세워 쓰기", blocks: [
            .lead("덱에는 방향 센서가 없어서 기기를 눕혀도 화면이 저절로 돌지 않아요. 덱 메뉴나 Mac에서 방향을 바꿔요."),
            .steps([
                "덱 왼쪽 가장자리의 손잡이를 눌러 **화면 방향**에서 **왼쪽**이나 **오른쪽**을 누르거나, 설정 앱 오른쪽 **꾸미기**의 배치에서 골라요.",
                "**왼쪽**은 덱 위쪽이 왼쪽으로, **오른쪽**은 덱 위쪽이 오른쪽으로 가게 눕히는 방향이에요.",
                "덱 화면이 바로 가로로 바뀌어요. 세로에서 가로로 바꾸면 가로 칸과 세로 칸 수가 맞바뀌고, 넘치는 키는 다음 쪽으로 가요. 왼쪽과 오른쪽 사이를 바꾸면 키 배치는 그대로예요.",
                "기기를 화면 방향에 맞게 눕혀 세워요.",
            ]),
        ], related: ["look"]),

        // MARK: 설정 앱
        HelpArticle(id: "keys", group: .app, icon: "plus.square", title: "키 넣기·옮기기", blocks: [
            .lead("바꾼 것은 저장 버튼 없이 바로 덱에 가요. 덱이 꺼져 있으면 저장해 두었다가 연결되면 보내요."),
            .heading("키 넣기"),
            .bullets([
                "왼쪽 목록의 앱이나 위젯을 가운데 덱 그림으로 끌어 놓아요.",
                "목록에서 두 번 누르면 첫 빈칸에 들어가요.",
                "덱 그림의 빈칸을 눌러 넣을 것을 고를 수도 있어요.",
                "Finder나 Dock의 앱을 끌어 와도 돼요.",
            ]),
            .heading("옮기기·크기·빼기"),
            .bullets([
                "키를 끌어 옮겨요. 겹치는 키는 옆으로 비키고, 자리가 없으면 다음 쪽으로 가요.",
                "키를 누른 뒤 오른쪽 아래 손잡이를 끌면 크기가 바뀌어요.",
                "키를 누르면 이름·크기를 고치거나 뺄 수 있어요. Delete 키로도 빼요.",
                "⌘Z로 되돌리고 ⇧⌘Z로 다시 해요.",
            ]),
        ], related: ["widgets", "pages", "deck-use"]),
        HelpArticle(id: "widgets", group: .app, icon: "square.grid.2x2", title: "위젯", blocks: [
            .lead("앱 말고도 Mac의 상태를 보여 주거나 조작하는 키를 넣을 수 있어요."),
            .table(["키", "하는 일"], [
                ["앱", "누르면 그 앱을 열어요. 이미 열려 있으면 앞으로 가져와요."],
                ["볼륨", "소리 크기를 보여 주고 바꿔요. 크기에 따라 모양이 바뀌어요."],
                ["마이크", "누르면 마이크를 끄고 켜요."],
                ["시스템", "CPU·메모리·GPU·온도·프레임·팬·전력·네트워크·디스크·배터리 가운데 이 Mac에서 읽을 수 있는 것을 1초마다 작은 칸으로 보여 줘요. 클수록 많이 보여요. 눌러도 아무 일도 없어요. 덱에 하나만 놓을 수 있어요."],
                ["음악", "곡 정보와 재생 버튼이에요. 크기에 따라 모양이 바뀌어요. 덱에 하나만 놓을 수 있어요."],
            ]),
            .bullets([
                "시스템 위젯은 너비가 1칸이면 키 한 칸에 두 개씩 위아래로, 2칸 이상이면 한 줄에 여러 개(2칸 3개, 3칸 5개)를 보여 줘요.",
                "음악 위젯을 누르면 뜨는 창에서 재생 버튼 크기(크게·보통·작게)를 골라요. 줄이면 곡 정보 창이 커져요.",
                "예전의 CPU·메모리 키는 시스템 위젯 하나로 바뀌었어요. 둘이 나란히 있었으면 두 칸을 차지해요.",
                "볼륨 위젯이 1×1 이면 누를 때 옆에 조절 창이 떠요. 막대를 끌거나 −·+ 로 바꾸고, 음소거 단추로 소리를 꺼요. 3초 동안 만지지 않으면 닫혀요.",
                "볼륨 위젯을 크게 놓으면 위젯 안에 −·+ 단추가 생기고, 가로 3칸이나 2×2 이상이면 음소거 단추도 생겨요. 이름과 숫자 부분을 누르면 같은 조절 창이 떠요.",
                "예전의 볼륨 작게·크게 키는 이제 새로 놓을 수 없어요. 이미 놓인 키는 그대로 쓸 수 있어요.",
            ]),
            .note("프레임은 화면이 1초에 몇 번 바뀌었는지예요. 화면 미러링을 쓰려고 화면 기록을 허용했을 때만 보이고, 프레임 때문에 권한을 묻지는 않아요. 덱이 연결돼 있을 때만 세요."),
        ], related: ["keys", "t-music"]),
        HelpArticle(id: "pages", group: .app, icon: "rectangle.on.rectangle", title: "쪽", blocks: [
            .lead("키가 많으면 쪽을 나눠요. 덱에서는 옆으로 밀어 넘겨요."),
            .bullets([
                "덱 그림 아래에서 쪽을 고르고, 더하거나 지워요.",
                "키를 쪽 단추에 끌어 놓으면 그 쪽으로 옮겨요.",
                "칸 수를 줄여도 키는 지우지 않아요. 넘치는 키는 다음 쪽으로 옮겨요.",
            ]),
        ], related: ["keys", "deck-use"]),
        HelpArticle(id: "look", group: .app, icon: "paintpalette", title: "꾸미기", blocks: [
            .lead("테마, 세로·가로, 칸 수를 바꿔요. 설정 앱 오른쪽 **꾸미기**에 있어요."),
            .bullets([
                "테마에 마우스를 올리면 덱 그림에서 미리 보고, 누르면 덱에 적용해요.",
                "세로·가로를 바꾸면 덱 화면이 바로 돌아가요.",
                "칸 수를 줄여도 키는 지우지 않아요. 넘치는 키는 다음 쪽으로 옮겨요.",
            ]),
        ], related: ["landscape", "idle"]),
        HelpArticle(id: "idle", group: .app, icon: "photo", title: "대기 화면", blocks: [
            .lead("덱을 한동안 만지지 않으면 사진이나 동영상을 띄워요. 설정 앱 오른쪽 **대기 화면** 탭에서 정해요."),
            .steps([
                "대기 화면을 켜요.",
                "기다릴 시간을 골라요. 버튼으로 30초·1분·5분·10분·30분을 바로 고르거나, 아래 막대를 끌어 10초부터 60분 사이로 맞춰요. 덱을 마지막으로 만진 뒤부터 세요.",
                "사진·GIF·동영상을 끌어 놓아요. 하나만 쓸 수 있어요.",
            ]),
            .bullets([
                "Mac이 덱에 맞게 바꿔 보내요. 긴 변 1280px, GIF는 동영상으로, 동영상은 소리 없이 반복해요.",
                "바꾼 파일이 64MB를 넘으면 쓸 수 없어요.",
                "아무것도 고르지 않으면 화면을 검게 둬요.",
            ]),
        ], related: ["deck-screen"]),

        // MARK: 연결
        HelpArticle(id: "pairing", group: .link, icon: "lock", title: "페어링과 보안", blocks: [
            .lead("덱과 Mac은 처음 한 번 6자리 숫자를 맞춰 서로를 기억해요. 그 뒤로는 저절로 이어져요."),
            .steps([
                "오른쪽 위 연결 상태를 누르고 덱을 골라 **연결**해요. 설정(⌘,) → **연결**의 **덱 연결하기**에서도 돼요.",
                "덱 화면과 Mac에 같은 6자리 숫자가 나오면 Mac에서 **같아요**, 덱에서 **연결**을 눌러요.",
            ]),
            .warning("숫자가 다르면 연결하지 마세요. 같은 Wi-Fi에 있는 다른 기기가 끼어든 것일 수 있어요."),
            .heading("연결된 뒤"),
            .text("오가는 메시지는 모두 암호화돼요. 같은 Wi-Fi에 있는 다른 기기는 키 이름, 곡 정보, 미러링 화면을 볼 수 없어요. 키 누름을 끼워 넣거나 바꿔치기하면 덱과 Mac이 알아채고 연결을 끊어요."),
        ], related: ["switch", "p-notfound"]),
        HelpArticle(id: "switch", group: .link, icon: "arrow.left.arrow.right", title: "다른 덱으로 바꾸기·연결 해제", blocks: [
            .lead("한 Mac에는 덱 하나를 연결해요."),
            .bullets([
                "설정(⌘,) → **연결**의 **다른 덱으로 바꾸기**에서 새 덱을 골라요. 오른쪽 위 연결 상태에서도 돼요.",
                "**연결 해제**를 누르면 덱의 키가 더는 이 Mac에서 동작하지 않아요. 다시 쓰려면 숫자를 다시 맞춰요.",
                "덱 이름 옆 연필을 누르면 이 Mac에서 부르는 이름을 바꿔요. 덱에 보이는 이름은 그대로예요.",
                "덱이 다른 컴퓨터와 연결하려 하면 덱이 ‘연결할 컴퓨터를 바꿀까요?’를 물어요. 바꾸면 이전 컴퓨터와의 페어링은 지워져요.",
            ]),
        ], related: ["pairing"]),
        HelpArticle(id: "manual", group: .link, icon: "network", title: "주소로 직접 연결하기", blocks: [
            .lead("공유기가 기기 찾기(mDNS)를 막으면 덱이 목록에 보이지 않아요. 같은 Wi-Fi라면 덱 주소를 직접 넣어 연결할 수 있어요."),
            .steps([
                "덱 화면 왼쪽 가장자리의 손잡이를 눌러 메뉴를 열고, ‘이 덱:’ 옆의 주소(예: 192.168.0.23)를 확인해요.",
                "Mac에서 [설정(⌘,) → 연결](tfdeck:settings)로 가서 덱을 찾는 방법을 **주소 직접 입력**으로 바꿔요.",
                "주소를 넣고 **확인**을 눌러요. 덱이 응답하면 그 주소로 찾기 시작해요.",
                "처음 연결하는 덱이면 **덱 연결하기**에서 그 덱을 골라 6자리 숫자를 맞춰요.",
            ]),
            .note("공유기가 덱에 주는 주소는 바뀔 수 있어요. 자주 바뀌면 공유기 설정에서 덱에 고정 주소(DHCP 예약)를 주세요. 게스트 Wi-Fi처럼 기기끼리 통신을 막는 곳에서는 주소를 넣어도 연결되지 않아요."),
        ], related: ["p-notfound", "pairing"]),
        HelpArticle(id: "background", group: .link, icon: "moon", title: "백그라운드 프로그램", blocks: [
            .lead("덱과의 연결은 늘 떠 있는 백그라운드 프로그램이 맡아요. 이 창을 닫아도 덱의 키는 동작해요."),
            .bullets([
                "Mac에 로그인하면 저절로 시작해요.",
                "멈추면 macOS가 몇 초 안에 다시 띄워요.",
                "설정(⌘,) → **일반**에서 끌 수 있어요. 끄면 덱의 키가 동작하지 않고, 설정 앱에서 바꾼 것도 덱에 가지 않아요.",
                "‘승인 필요’가 뜨면 **시스템 설정 → 일반 → 로그인 항목**에서 TF Deck을 허용해요.",
            ]),
        ], related: ["intro", "t-nokey"]),
        HelpArticle(id: "deck-update", group: .link, icon: "arrow.down.circle", title: "덱 앱 업데이트", blocks: [
            .lead("Mac 프로그램에는 같은 때 만든 덱 앱이 들어 있어요. 덱의 덱 앱이 그보다 옛것이면 Wi-Fi로 보내 올릴 수 있어요."),
            .steps([
                "Mac 프로그램을 새 버전으로 설치해요.",
                "설정(⌘,) → **연결**의 **덱 앱 업데이트**에서 **덱 앱 업데이트**를 눌러요. 도구 막대의 연결 상태를 눌러도 같은 버튼이 있어요.",
                "덱 화면에 받는 정도가 보여요. 다 받으면 덱이 설치하고 덱 앱이 다시 시작돼요. 그다음 저절로 다시 연결돼요.",
            ]),
            .bullets([
                "Mac 프로그램의 앞자리가 덱 앱보다 높아도 덱 앱은 올릴 수 있어요. 올리기 전에는 덱 화면에 업데이트하라는 안내만 떠요.",
                "덱 앱이 Mac 프로그램보다 새것이면 Mac 프로그램을 새로 설치해요.",
                "덱이 10초 동안 답하지 않으면 덱 앱이 이 기능보다 옛것이에요. 덱 앱을 USB로 한 번 다시 설치해요.",
            ]),
        ], related: ["t-version"]),

        // MARK: 문제 해결
        HelpArticle(id: "p-notfound", group: .trouble, icon: "questionmark.circle", title: "덱이 목록에 안 보여요", blocks: [
            .lead("위에서부터 하나씩 확인해 보세요. 지금 이 Mac의 상태도 같이 보여 드려요."),
            .liveStatus,
            .steps([
                "**덱 앱이 떠 있나요?** 덱 화면에 ‘컴퓨터를 기다리고 있어요’나 키가 보여야 해요.",
                "**같은 Wi-Fi인가요?** 덱 왼쪽 손잡이를 눌러 메뉴 → **Wi-Fi**에서 확인해요. 같은 공유기라도 게스트 Wi-Fi나 ‘기기 간 통신 차단’이 켜진 Wi-Fi에서는 서로 찾지 못해요.",
                "**로컬 네트워크를 허용했나요?** **시스템 설정 → 개인정보 보호 및 보안 → 로컬 네트워크**에서 TFDeckAgent를 켜요.",
                "**덱 연결이 켜져 있나요?** 설정(⌘,) → **일반**에서 ‘로그인할 때 덱 연결 켜기’를 확인해요.",
                "**그래도 안 보이면** 공유기가 기기 찾기를 막고 있을 수 있어요. [주소로 직접 연결하기](help:manual)를 따라 해 보세요.",
            ]),
        ], related: ["t-version", "background", "pairing"]),
        HelpArticle(id: "t-drop", group: .trouble, icon: "questionmark.circle", title: "연결이 자꾸 끊겨요", blocks: [
            .lead("끊겨도 저절로 다시 이어져요. 오래 걸리면 아래를 확인해 보세요."),
            .bullets([
                "덱이 15초 동안 응답하지 않으면 끊고 다시 찾아요. 덱 쪽 Wi-Fi 신호가 약하면 자주 끊길 수 있어요.",
                "Mac이 잠자기에서 깨어나면 바로 다시 연결해요.",
                "덱을 다시 켰다면 덱 앱이 뜬 뒤 다시 찾을 때까지 잠깐 걸려요.",
                "설정(⌘,) → **진단**에서 최근 연결 기록과 끊긴 까닭을 볼 수 있어요.",
                "설정(⌘,) → **연결**에서 ‘덱 연결이 끊기면 알리기’를 켜면, 끊긴 뒤 1분 안에 다시 이어지지 않을 때 macOS 알림을 한 번 보내요.",
            ]),
        ], related: ["deck-screen", "p-notfound"]),
        HelpArticle(id: "t-version", group: .trouble, icon: "questionmark.circle", title: "덱이 연결을 거절해요", blocks: [
            .lead("덱 앱과 Mac 프로그램이 서로 다른 통신 규격을 쓰면 키가 동작하지 않아요."),
            .bullets([
                "덱 앱과 Mac 프로그램은 버전 앞자리가 같아야 해요. 덱 앱 버전은 덱 메뉴(왼쪽 가장자리 손잡이)에, Mac 프로그램 버전은 설정(⌘,) → **진단**에 나와요.",
                "덱 앱이 옛것이면 [덱 앱 업데이트](help:deck-update)로 올려요. Mac 프로그램이 옛것이면 Mac 프로그램을 새로 설치해요.",
                "덱 앱 설치 방법은 [설치 안내 (GitHub)](\(install))의 ‘덱 앱 설치’에 있어요.",
                "덱에서 이 Mac과의 페어링을 지웠다면 다시 페어링해야 해요. 설정(⌘,) → **진단**의 기록에 까닭이 나와요.",
            ]),
        ], related: ["deck-update", "p-notfound"]),
        HelpArticle(id: "t-nokey", group: .trouble, icon: "questionmark.circle", title: "키를 눌러도 Mac이 반응하지 않아요", blocks: [
            .bullets([
                "덱 맨 윗줄의 점이 채워져 있는지 봐요. 비어 있으면 연결이 끊긴 상태예요.",
                "설정(⌘,) → **일반**에서 덱 연결이 켜져 있는지 확인해요.",
                "앱 키라면 그 앱이 지워지거나 옮겨지지 않았는지 확인해요.",
                "대기 화면이 떠 있었다면 첫 누름은 깨우기만 해요. 한 번 더 눌러요.",
            ]),
        ], related: ["deck-screen", "background"]),
        HelpArticle(id: "t-dark", group: .trouble, icon: "questionmark.circle", title: "덱 화면이 어두워요", blocks: [
            .lead("Mac과 연결이 끊긴 채로 60초 동안 만지지 않으면 화면을 가장 어둡게 해요."),
            .bullets([
                "화면을 만지거나 다시 연결되면 원래 밝기로 돌아와요.",
                "계속 어둡다면 연결이 끊긴 것이니 [덱이 목록에 안 보여요](help:p-notfound)를 따라 확인해요.",
                "화면이 아예 꺼져 있다면 Mac 화면이 꺼졌거나 Mac이 잠든 거예요. Mac을 깨우면 같이 켜져요.",
            ]),
        ], related: ["deck-screen"]),
        HelpArticle(id: "t-music", group: .trouble, icon: "questionmark.circle", title: "곡 정보가 안 보여요", blocks: [
            .lead("음악 위젯은 macOS 제어 센터의 ‘지금 재생 중’에 뜨는 곡을 보여 줘요."),
            .bullets([
                "제어 센터에 아무것도 없으면 덱에도 ‘재생 중인 음악이 없어요’가 떠요.",
                "음악 위젯은 덱에 하나만 놓을 수 있어요.",
            ]),
        ], related: ["widgets"]),
    ]
}

// MARK: - 창

/// 도움말 창: 왼쪽 목차와 찾기, 오른쪽 글
struct HelpView: View {
    @Environment(Guide.self) private var guide
    @State private var query = ""

    var body: some View {
        NavigationSplitView {
            List(selection: Binding(get: { guide.article }, set: { if let id = $0 { guide.show(id) } })) {
                ForEach(HelpArticle.Group.allCases, id: \.self) { group in
                    let items = matches.filter { $0.group == group }
                    if !items.isEmpty {
                        Section(group.rawValue) {
                            ForEach(items) { article in
                                Label(article.title, systemImage: article.icon).tag(article.id)
                            }
                        }
                    }
                }
            }
            .overlay {
                if matches.isEmpty { ContentUnavailableView.search(text: query) }
            }
            .searchable(text: $query, placement: .sidebar, prompt: "도움말 찾기")
            .navigationSplitViewColumnWidth(min: 220, ideal: 240, max: 300)
        } detail: {
            if let article = HelpArticle.find(guide.article) {
                ArticleView(article: article).id(article.id)
            }
        }
        .toolbar {
            ToolbarItemGroup(placement: .navigation) {
                Button { guide.back() } label: { Image(systemName: "chevron.left") }.help("뒤로").disabled(!guide.canGoBack)
                Button { guide.forward() } label: { Image(systemName: "chevron.right") }.help("앞으로").disabled(!guide.canGoForward)
            }
        }
        .navigationTitle(HelpArticle.find(guide.article)?.title ?? "TF Deck 도움말")
        .guideLinks()
    }

    private var matches: [HelpArticle] {
        let q = query.trimmingCharacters(in: .whitespaces)
        guard !q.isEmpty else { return HelpArticle.all }
        return HelpArticle.all.filter { $0.title.localizedCaseInsensitiveContains(q) || $0.searchText.localizedCaseInsensitiveContains(q) }
    }
}

private struct ArticleView: View {
    let article: HelpArticle

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text(article.group.rawValue).font(.callout.weight(.semibold)).foregroundStyle(.secondary)
                Text(article.title).font(.largeTitle.weight(.bold)).padding(.bottom, 2)
                ForEach(Array(article.blocks.enumerated()), id: \.offset) { _, block in BlockView(block: block) }
                if !article.related.isEmpty {
                    Divider().padding(.top, 10)
                    Text("관련 글").font(.headline)
                    ForEach(article.related, id: \.self) { id in
                        if let other = HelpArticle.find(id) {
                            Link(destination: URL(string: "help:\(id)")!) { Label(other.title, systemImage: "chevron.right") }
                        }
                    }
                }
            }
            .frame(maxWidth: 640, alignment: .leading)
            // 글을 바꾸면 새 글이 조금 아래에서 떠오른다
            .arrive(offset: CGSize(width: 0, height: 8), animation: .tfSlide)
            .padding(.horizontal, 36)
            .padding(.vertical, 28)
            .frame(maxWidth: .infinity, alignment: .leading)
            .textSelection(.enabled)
        }
    }
}

private struct BlockView: View {
    let block: HelpArticle.Block

    var body: some View {
        switch block {
        case .lead(let s):
            Text(rich(s)).font(.title3).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        case .heading(let s):
            Text(s).font(.title2.weight(.semibold)).padding(.top, 8)
        case .text(let s):
            Text(rich(s)).fixedSize(horizontal: false, vertical: true)
        case .steps(let items):
            VStack(alignment: .leading, spacing: 8) {
                ForEach(Array(items.enumerated()), id: \.offset) { i, item in
                    HStack(alignment: .firstTextBaseline, spacing: 8) {
                        Text("\(i + 1).").monospacedDigit().foregroundStyle(.secondary).frame(width: 20, alignment: .trailing)
                        Text(rich(item)).fixedSize(horizontal: false, vertical: true)
                    }
                }
            }
        case .bullets(let items):
            VStack(alignment: .leading, spacing: 8) {
                ForEach(Array(items.enumerated()), id: \.offset) { _, item in
                    HStack(alignment: .firstTextBaseline, spacing: 8) {
                        Text("•").foregroundStyle(.secondary).frame(width: 20, alignment: .trailing)
                        Text(rich(item)).fixedSize(horizontal: false, vertical: true)
                    }
                }
            }
        case .note(let s):
            Callout(text: s, icon: "info.circle.fill", tint: .accentColor)
        case .warning(let s):
            Callout(text: s, icon: "exclamationmark.triangle.fill", tint: .orange)
        case .table(let head, let rows):
            Grid(alignment: .leading, horizontalSpacing: 18, verticalSpacing: 8) {
                GridRow { ForEach(head, id: \.self) { Text($0).font(.callout.weight(.semibold)).foregroundStyle(.secondary) } }
                Divider()
                ForEach(Array(rows.enumerated()), id: \.offset) { _, row in
                    GridRow {
                        ForEach(Array(row.enumerated()), id: \.offset) { _, cell in Text(cell).fixedSize(horizontal: false, vertical: true) }
                    }
                }
            }
            .padding(14)
            .background(RoundedRectangle(cornerRadius: 10).fill(.quaternary.opacity(0.5)))
        case .gestures(let items):
            VStack(alignment: .leading, spacing: 16) {
                ForEach(Array(items.enumerated()), id: \.offset) { _, item in
                    HStack(alignment: .top, spacing: 14) {
                        Image(systemName: item.0).font(.system(size: 24)).frame(width: 44, height: 44)
                            .background(RoundedRectangle(cornerRadius: 10).fill(.quaternary))
                        VStack(alignment: .leading, spacing: 4) {
                            Text(item.1).font(.headline)
                            Text(rich(item.2)).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                }
            }
        case .parts:
            PartsDiagram()
        case .models:
            HStack(alignment: .bottom, spacing: 28) {
                figure(.gen1, "1세대", "흰색. 위쪽은 비어 있고,\n아래에 IC 카드 꽂는 곳")
                figure(.gen15, "1.5세대", "1세대와 같은 모양에\n위쪽 가운데 가로 홈")
                figure(.gen2, "2세대", "더 작아요. 위쪽 카메라 두 개,\n오른쪽 옆 마그네틱 카드 리더")
            }
            .frame(maxWidth: .infinity)
            .padding(.vertical, 8)
        case .liveStatus:
            LiveStatus()
        case .button(let title, let url):
            Link(destination: url) { Text(title).padding(.horizontal, 6) }.buttonStyle(.borderedProminent).padding(.vertical, 4)
        }
    }

    private func figure(_ model: TossFrontFigure.Model, _ title: String, _ caption: String) -> some View {
        VStack(spacing: 10) {
            TossFrontFigure(screen: .waiting, model: model, width: model == .gen2 ? 96 : 112)
            Text(title).font(.headline)
            Text(caption).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
        }
    }
}

private struct Callout: View {
    let text: String
    let icon: String
    let tint: Color

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            Image(systemName: icon).foregroundStyle(tint)
            Text(rich(text)).fixedSize(horizontal: false, vertical: true)
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 10).fill(tint.opacity(0.1)))
    }
}

/// 덱 앱 → 백그라운드 프로그램 → 설정 앱
private struct PartsDiagram: View {
    var body: some View {
        HStack(alignment: .top, spacing: 0) {
            node("rectangle.portrait", "덱 앱", "토스 프론트", "키를 그리고 누름을 Mac에 보내요. 기기는 이 앱에 고정돼요.")
            edge("Wi-Fi")
            node("moon.fill", "백그라운드 프로그램", "Mac · 늘 켜짐", "덱과의 연결을 맡아요. 로그인하면 저절로 시작하고, 오류로 멈추면 다시 떠요.")
            edge("Mac 안")
            node("macwindow", "설정 앱", "Mac · 꾸밀 때만", "키를 넣고 꾸미는 창이에요. 닫아도 덱은 계속 동작해요.")
        }
    }

    private func node(_ icon: String, _ title: String, _ place: String, _ text: String) -> some View {
        VStack(spacing: 5) {
            Image(systemName: icon).font(.system(size: 22)).frame(height: 28)
            Text(title).font(.headline)
            Text(place).font(.caption).foregroundStyle(.secondary)
            Text(text).font(.callout).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true).padding(.top, 2)
        }
        .padding(12)
        .frame(maxWidth: .infinity)
        .background(RoundedRectangle(cornerRadius: 10).fill(.quaternary.opacity(0.6)))
    }

    private func edge(_ label: String) -> some View {
        VStack(spacing: 2) {
            Text(label).font(.caption2).foregroundStyle(.secondary)
            Image(systemName: "arrow.left.and.right").foregroundStyle(.secondary)
        }
        .frame(width: 54)
        .padding(.top, 30)
    }
}

/// 문제 해결 글에 붙이는 이 Mac 의 지금 상태
private struct LiveStatus: View {
    @Environment(Editor.self) private var editor
    @Environment(Background.self) private var background

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label("지금 상태", systemImage: "waveform.path.ecg").font(.headline)
            row(background.state == .on, background.state == .on ? "켜짐" : "꺼짐", "덱 연결 (백그라운드 프로그램)")
            switch editor.state?.localNetwork {
            case true?: row(true, "허용됨", "로컬 네트워크")
            case false?:
                HStack {
                    row(false, "막힘", "로컬 네트워크 · TFDeckAgent가 로컬 네트워크를 쓰지 못하고 있어요")
                    Spacer()
                    Button("시스템 설정 열기") {
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_LocalNetwork")!)
                    }
                    .controlSize(.small)
                }
            case nil: row(nil, "확인 중", "로컬 네트워크")
            }
            let count = editor.state?.decks.count ?? 0
            row(count > 0 ? true : nil, count > 0 ? "\(count)대" : "찾는 중", "같은 Wi-Fi에서 찾은 덱")
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 10).fill(.quaternary.opacity(0.5)))
    }

    /// ok 가 nil 이면 기다리는 중
    private func row(_ ok: Bool?, _ value: String, _ name: String) -> some View {
        HStack(spacing: 10) {
            Text(value)
                .font(.caption.weight(.semibold))
                .padding(.horizontal, 8)
                .padding(.vertical, 2)
                .foregroundStyle(ok == true ? .green : ok == false ? .red : .orange)
                .background(Capsule().fill((ok == true ? Color.green : ok == false ? .red : .orange).opacity(0.14)))
                .frame(minWidth: 64, alignment: .leading)
            Text(name)
        }
    }
}
