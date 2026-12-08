using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace TFDeck.App;

public enum HelpGroup { Start, Front, App, Link, Trouble }

/// <summary>도움말 글의 한 덩이. 글 안의 문장은 마크다운(굵게, 링크)이고, 링크는 App.OpenLink 가 연다.</summary>
public abstract record HelpBlock
{
    public sealed record Lead(string Text) : HelpBlock;
    public sealed record Heading(string Text) : HelpBlock;
    public sealed record Body(string Text) : HelpBlock;
    public sealed record Steps(params string[] Items) : HelpBlock;
    public sealed record Bullets(params string[] Items) : HelpBlock;
    public sealed record Note(string Text) : HelpBlock;
    public sealed record Warning(string Text) : HelpBlock;
    public sealed record Table(string[] Head, string[][] Rows) : HelpBlock;
    /// <summary>손동작: (기호, 제목, 설명)</summary>
    public sealed record Gestures(params (string Glyph, string Title, string Text)[] Items) : HelpBlock;
    /// <summary>덱 앱 · 백그라운드 프로그램 · 설정 앱</summary>
    public sealed record Parts : HelpBlock;
    /// <summary>1·1.5세대와 2세대 그림</summary>
    public sealed record Models : HelpBlock;
    /// <summary>이 PC 의 지금 상태</summary>
    public sealed record LiveStatus : HelpBlock;
    public sealed record Action(string Title, string Url) : HelpBlock;
}

/// <summary>도움말 글 하나 (Mac 의 HelpArticle)</summary>
public sealed record HelpArticle(string Id, HelpGroup Group, string Glyph, string Title, HelpBlock[] Blocks, string[]? Related = null)
{
    public static string GroupName(HelpGroup group) => group switch
    {
        HelpGroup.Start => "시작하기",
        HelpGroup.Front => "토스 프론트",
        HelpGroup.App => "설정 앱",
        HelpGroup.Link => "연결",
        _ => "문제 해결",
    };

    public static HelpArticle? Find(string id) => All.FirstOrDefault(a => a.Id == id);

    /// <summary>찾기에 쓰는 글자</summary>
    public string SearchText => string.Join(" ", Blocks.Select(block => block switch
    {
        HelpBlock.Lead b => b.Text,
        HelpBlock.Heading b => b.Text,
        HelpBlock.Body b => b.Text,
        HelpBlock.Note b => b.Text,
        HelpBlock.Warning b => b.Text,
        HelpBlock.Action b => b.Title,
        HelpBlock.Steps b => string.Join(" ", b.Items),
        HelpBlock.Bullets b => string.Join(" ", b.Items),
        HelpBlock.Table b => string.Join(" ", b.Head.Concat(b.Rows.SelectMany(r => r))),
        HelpBlock.Gestures b => string.Join(" ", b.Items.Select(i => $"{i.Title} {i.Text}")),
        _ => "",
    }));

    private const string Install = App.InstallUrl;
    private const string Question = "";

    public static readonly HelpArticle[] All =
    [
        // MARK: 시작하기
        new("intro", HelpGroup.Start, "", "TF Deck은 무엇인가요", [
            new HelpBlock.Lead("TF Deck은 매장 계산대용 결제 단말인 **토스 프론트**를 PC의 스트림덱처럼 쓰게 해 줘요. 덱의 키를 누르면 PC에서 앱을 열고 소리를 조절하고, 덱은 PC의 상태를 보여 줘요."),
            new HelpBlock.Heading("세 부분으로 나뉘어요"),
            new HelpBlock.Parts(),
            new HelpBlock.Body("그래서 이 창을 닫아도 덱의 키는 동작해요. 덱의 키가 멈추는 건 백그라운드 프로그램을 껐을 때뿐이에요."),
        ], ["start", "deck-use", "background"]),
        new("start", HelpGroup.Start, "", "처음 설정 다시 하기", [
            new HelpBlock.Lead("처음 실행할 때 본 안내를 다시 열어요. 덱을 새로 연결하거나 다른 덱으로 바꿀 때 써요."),
            new HelpBlock.Action("처음 설정 안내 열기", "tfdeck:onboarding"),
            new HelpBlock.Steps(
                "토스 프론트에 덱 앱이 떠 있는지 확인해요.",
                "PC에서 덱 연결을 켜고, 네트워크 프로필이 개인 네트워크인지 확인해요.",
                "덱을 골라 양쪽 화면의 6자리 숫자를 맞춰요.",
                "덱에서 다루는 법을 확인해요."),
        ], ["pairing", "models"]),

        // MARK: 토스 프론트
        new("models", HelpGroup.Front, "", "쓸 수 있는 기종", [
            new HelpBlock.Lead("토스 프론트에 LineageOS를 설치하고 덱 앱을 올려서 써요. 설치는 Windows PC나 Mac에서 설치 도구로 해요."),
            new HelpBlock.Models(),
            new HelpBlock.Table(["기종", "모델", "설치하는 OS", "덱 앱"], [
                ["1세대", "PLF00WH", "LineageOS 18.1", "아직 설치해 보지 않음"],
                ["1.5세대", "PLF02WH", "LineageOS 18.1", "확인"],
                ["2세대", "PLF20WH", "LineageOS 23.2", "OS 설치까지 확인"],
            ]),
            new HelpBlock.Warning("**설치하면 결제 기능과 기기의 앱·데이터가 지워져요.** 시작하기 전에 설치 도구로 기기 전체를 백업하세요."),
            new HelpBlock.Body($"설치 순서와 기종별 방법은 [설치 안내 (GitHub)]({Install})에 있어요."),
        ], ["deck-use", "deck-screen"]),
        new("deck-use", HelpGroup.Front, "", "덱에서 하는 것", [
            new HelpBlock.Lead("덱 화면에서 하는 손동작은 네 가지예요. 키를 넣거나 꾸미는 건 PC의 설정 앱에서 해요."),
            new HelpBlock.Gestures(
                ("", "누르기 — 키 동작", "키를 누르면 PC에서 동작해요. 앱 키는 앱을 열고, 볼륨 위젯은 누르면 옆에 조절 창이 떠요. 키마다 하는 일은 [위젯](help:widgets)에 있어요."),
                ("", "옆으로 밀기 — 쪽 넘기기", "쪽이 둘 이상이면 화면을 옆으로 밀어 넘겨요. 맨 윗줄 오른쪽 점이 몇 번째 쪽인지 알려 줘요."),
                ("", "길게 누르기 — 편집 모드", "키를 길게 누르면 편집 모드가 돼요. 끌어서 옮기고, 오른쪽 아래 모서리를 당겨 크기를 바꾸고, 왼쪽 위 **−**로 빼요. 겹친 키는 가까운 빈칸으로 비켜요. **완료**를 누르면 PC에 저장돼요."),
                ("", "왼쪽 손잡이 — 덱 메뉴", "화면 왼쪽 가장자리의 손잡이를 누르면 메뉴가 열려요. **Wi-Fi**와 **기기 설정**으로 갈 수 있고, 설정에서 뒤로 가면 덱으로 돌아와요. 덱에는 소리 단추가 없어서 덱 자체의 **소리 크기**도 여기서 바꿔요. 메뉴에는 이 덱의 이름과 주소도 나와요. 손잡이는 위아래로 끌어 옮길 수 있어요.")),
            new HelpBlock.Note("편집은 PC와 연결돼 있을 때만 돼요. 덱에서는 자리·크기·빼기만 할 수 있고, 키를 새로 넣는 건 PC에서 해요."),
        ], ["deck-screen", "keys", "idle"]),
        new("deck-screen", HelpGroup.Front, "", "덱 화면 읽기", [
            new HelpBlock.Lead("덱 화면 맨 윗줄은 연결 상태를 알려 줘요. 키 동작이 이상하면 먼저 여기를 보세요."),
            new HelpBlock.Bullets(
                "**연결됨** — 점이 채워져 있고 ‘…에 Wi-Fi로 연결됨’이 보여요.",
                "**연결 끊김** — 점이 비어 있고 아래에 ‘컴퓨터와 연결이 끊겼어요’가 떠요. 키를 눌러도 PC에 가지 않아요. 저절로 다시 이어져요.",
                "**어두워짐** — 끊긴 채로 60초 동안 만지지 않으면 화면을 가장 어둡게 해요. 만지면 밝아져요.",
                "**꺼짐** — PC 화면이 꺼지거나 PC가 절전 모드로 들어가거나 꺼지면 덱 화면도 꺼져요. 만져도 켜지지 않고, PC 화면이 켜지면 같이 켜져요.",
                "**연결한 적 없음** — ‘컴퓨터를 기다리고 있어요’가 보여요. PC에서 이 덱을 골라 연결하세요."),
            new HelpBlock.Heading("대기 화면"),
            new HelpBlock.Body("PC에서 대기 화면을 켜 두면, 덱을 마지막으로 만진 뒤 정한 시간이 지나 사진이나 동영상이 떠요. 대기 화면에서 처음 누르면 덱 화면으로만 돌아오고 키는 눌리지 않아요."),
        ], ["t-dark", "idle", "t-drop"]),
        new("landscape", HelpGroup.Front, "", "가로로 세워 쓰기", [
            new HelpBlock.Lead("덱에는 방향 센서가 없어서 기기를 눕혀도 화면이 저절로 돌지 않아요. 덱 메뉴나 PC에서 방향을 바꿔요."),
            new HelpBlock.Steps(
                "덱 왼쪽 가장자리의 손잡이를 눌러 **화면 방향**에서 **왼쪽**이나 **오른쪽**을 누르거나, 설정 앱 오른쪽 **꾸미기**의 배치에서 골라요.",
                "**왼쪽**은 덱 위쪽이 왼쪽으로, **오른쪽**은 덱 위쪽이 오른쪽으로 가게 눕히는 방향이에요.",
                "덱 화면이 바로 가로로 바뀌어요. 세로에서 가로로 바꾸면 가로 칸과 세로 칸 수가 맞바뀌고, 넘치는 키는 다음 쪽으로 가요. 왼쪽과 오른쪽 사이를 바꾸면 키 배치는 그대로예요.",
                "기기를 화면 방향에 맞게 눕혀 세워요."),
        ], ["look"]),

        // MARK: 설정 앱
        new("keys", HelpGroup.App, "", "키 넣기·옮기기", [
            new HelpBlock.Lead("바꾼 것은 저장 버튼 없이 바로 덱에 가요. 덱이 꺼져 있으면 저장해 두었다가 연결되면 보내요."),
            new HelpBlock.Heading("키 넣기"),
            new HelpBlock.Bullets(
                "왼쪽 목록의 앱이나 위젯을 가운데 덱 그림으로 끌어 놓아요.",
                "목록에서 두 번 누르면 첫 빈칸에 들어가요.",
                "덱 그림의 빈칸을 눌러 넣을 것을 고를 수도 있어요.",
                "파일 탐색기나 바탕 화면의 앱을 끌어 와도 돼요."),
            new HelpBlock.Heading("옮기기·크기·빼기"),
            new HelpBlock.Bullets(
                "키를 끌어 옮겨요. 겹치는 키는 옆으로 비키고, 자리가 없으면 다음 쪽으로 가요.",
                "키를 누른 뒤 오른쪽 아래 손잡이를 끌면 크기가 바뀌어요.",
                "키를 누르면 이름·크기를 고치거나 뺄 수 있어요. Delete 키로도 빼요.",
                "Ctrl+Z로 되돌리고 Ctrl+Y로 다시 해요."),
        ], ["widgets", "pages", "deck-use"]),
        new("widgets", HelpGroup.App, "", "위젯", [
            new HelpBlock.Lead("앱 말고도 PC의 상태를 보여 주거나 조작하는 키를 넣을 수 있어요."),
            new HelpBlock.Table(["키", "하는 일"], [
                ["앱", "누르면 그 앱을 열어요. 이미 열려 있으면 앞으로 가져와요."],
                ["볼륨", "소리 크기를 보여 주고 바꿔요. 크기에 따라 모양이 바뀌어요."],
                ["마이크", "누르면 마이크를 끄고 켜요."],
                ["시스템", "CPU·메모리·GPU·네트워크·디스크·배터리 가운데 이 PC에서 읽을 수 있는 것을 1초마다 작은 칸으로 보여 줘요. 클수록 많이 보여요. 눌러도 아무 일도 없어요. 덱에 하나만 놓을 수 있어요."],
                ["음악", "곡 정보와 재생 버튼이에요. 크기에 따라 모양이 바뀌어요. 덱에 하나만 놓을 수 있어요."],
            ]),
            new HelpBlock.Bullets(
                "시스템 위젯은 너비가 1칸이면 키 한 칸에 두 개씩 위아래로, 2칸 이상이면 한 줄에 여러 개(2칸 3개, 3칸 5개)를 보여 줘요.",
                "음악 위젯을 누르면 뜨는 창에서 재생 버튼 크기(크게·보통·작게)를 골라요. 줄이면 곡 정보 창이 커져요.",
                "예전의 CPU·메모리 키는 시스템 위젯 하나로 바뀌었어요. 둘이 나란히 있었으면 두 칸을 차지해요.",
                "볼륨 위젯이 1×1 이면 누를 때 옆에 조절 창이 떠요. 막대를 끌거나 −·+ 로 바꾸고, 음소거 단추로 소리를 꺼요. 3초 동안 만지지 않으면 닫혀요.",
                "볼륨 위젯을 크게 놓으면 위젯 안에 −·+ 단추가 생기고, 가로 3칸이나 2×2 이상이면 음소거 단추도 생겨요. 이름과 숫자 부분을 누르면 같은 조절 창이 떠요.",
                "예전의 볼륨 작게·크게 키는 이제 새로 놓을 수 없어요. 이미 놓인 키는 그대로 쓸 수 있어요.",
                "온도·팬·전력·프레임은 Windows에서는 보여 주지 않아요. 관리자 권한 없이 읽을 방법이 없어서예요."),
        ], ["keys", "t-music"]),
        new("pages", HelpGroup.App, "", "쪽", [
            new HelpBlock.Lead("키가 많으면 쪽을 나눠요. 덱에서는 옆으로 밀어 넘겨요."),
            new HelpBlock.Bullets(
                "덱 그림 아래에서 쪽을 고르고, 더하거나 지워요.",
                "키를 쪽 단추에 끌어 놓으면 그 쪽으로 옮겨요.",
                "칸 수를 줄여도 키는 지우지 않아요. 넘치는 키는 다음 쪽으로 옮겨요."),
        ], ["keys", "deck-use"]),
        new("look", HelpGroup.App, "", "꾸미기", [
            new HelpBlock.Lead("테마, 세로·가로, 칸 수를 바꿔요. 설정 앱 오른쪽 **꾸미기**에 있어요."),
            new HelpBlock.Bullets(
                "테마에 마우스를 올리면 덱 그림에서 미리 보고, 누르면 덱에 적용해요.",
                "세로·가로를 바꾸면 덱 화면이 바로 돌아가요.",
                "칸 수를 줄여도 키는 지우지 않아요. 넘치는 키는 다음 쪽으로 옮겨요."),
        ], ["landscape", "idle"]),
        new("idle", HelpGroup.App, "", "대기 화면", [
            new HelpBlock.Lead("덱을 한동안 만지지 않으면 사진이나 동영상을 띄워요. 설정 앱 오른쪽 **대기 화면** 탭에서 정해요."),
            new HelpBlock.Steps(
                "대기 화면을 켜요.",
                "기다릴 시간을 골라요. 버튼으로 30초·1분·5분·10분·30분을 바로 고르거나, 아래 막대를 끌어 10초부터 60분 사이로 맞춰요. 덱을 마지막으로 만진 뒤부터 세요.",
                "사진·GIF·동영상을 끌어 놓아요. 하나만 쓸 수 있어요."),
            new HelpBlock.Bullets(
                "PC가 덱에 맞게 바꿔 보내요. 긴 변 1280px, GIF는 동영상으로, 동영상은 소리 없이 반복해요.",
                "바꾼 파일이 64MB를 넘으면 쓸 수 없어요.",
                "아무것도 고르지 않으면 화면을 검게 둬요."),
        ], ["deck-screen"]),

        // MARK: 연결
        new("pairing", HelpGroup.Link, "", "페어링과 보안", [
            new HelpBlock.Lead("덱과 PC는 처음 한 번 6자리 숫자를 맞춰 서로를 기억해요. 그 뒤로는 저절로 이어져요."),
            new HelpBlock.Steps(
                "오른쪽 위 연결 상태를 누르고 덱을 골라 **연결**해요. 설정(Ctrl+,) → **연결**의 **덱 연결하기**에서도 돼요.",
                "덱 화면과 PC에 같은 6자리 숫자가 나오면 PC에서 **같아요**, 덱에서 **연결**을 눌러요."),
            new HelpBlock.Warning("숫자가 다르면 연결하지 마세요. 같은 Wi-Fi에 있는 다른 기기가 끼어든 것일 수 있어요."),
            new HelpBlock.Heading("연결된 뒤"),
            new HelpBlock.Body("오가는 메시지는 모두 암호화돼요. 같은 Wi-Fi에 있는 다른 기기는 키 이름, 곡 정보, 미러링 화면을 볼 수 없어요. 키 누름을 끼워 넣거나 바꿔치기하면 덱과 PC가 알아채고 연결을 끊어요."),
        ], ["switch", "p-notfound"]),
        new("switch", HelpGroup.Link, "", "다른 덱으로 바꾸기·연결 해제", [
            new HelpBlock.Lead("한 PC에는 덱 하나를 연결해요."),
            new HelpBlock.Bullets(
                "설정(Ctrl+,) → **연결**의 **다른 덱으로 바꾸기**에서 새 덱을 골라요. 오른쪽 위 연결 상태에서도 돼요.",
                "**연결 해제**를 누르면 덱의 키가 더는 이 PC에서 동작하지 않아요. 다시 쓰려면 숫자를 다시 맞춰요.",
                "덱 이름 옆 연필을 누르면 이 PC에서 부르는 이름을 바꿔요. 덱에 보이는 이름은 그대로예요.",
                "덱이 다른 컴퓨터와 연결하려 하면 덱이 ‘연결할 컴퓨터를 바꿀까요?’를 물어요. 바꾸면 이전 컴퓨터와의 페어링은 지워져요."),
        ], ["pairing"]),
        new("manual", HelpGroup.Link, "", "주소로 직접 연결하기", [
            new HelpBlock.Lead("공유기가 기기 찾기(mDNS)를 막으면 덱이 목록에 보이지 않아요. 같은 Wi-Fi라면 덱 주소를 직접 넣어 연결할 수 있어요."),
            new HelpBlock.Steps(
                "덱 화면 왼쪽 가장자리의 손잡이를 눌러 메뉴를 열고, ‘이 덱:’ 옆의 주소(예: 192.168.0.23)를 확인해요.",
                "PC에서 [설정(Ctrl+,) → 연결](tfdeck:settings)로 가서 덱을 찾는 방법을 **주소 직접 입력**으로 바꿔요.",
                "주소를 넣고 **확인**을 눌러요. 덱이 응답하면 그 주소로 찾기 시작해요.",
                "처음 연결하는 덱이면 **덱 연결하기**에서 그 덱을 골라 6자리 숫자를 맞춰요."),
            new HelpBlock.Note("공유기가 덱에 주는 주소는 바뀔 수 있어요. 자주 바뀌면 공유기 설정에서 덱에 고정 주소(DHCP 예약)를 주세요. 게스트 Wi-Fi처럼 기기끼리 통신을 막는 곳에서는 주소를 넣어도 연결되지 않아요."),
        ], ["p-notfound", "pairing"]),
        new("background", HelpGroup.Link, "", "백그라운드 프로그램", [
            new HelpBlock.Lead("덱과의 연결은 늘 떠 있는 백그라운드 프로그램이 맡아요. 이 창을 닫아도 덱의 키는 동작해요."),
            new HelpBlock.Bullets(
                "PC에 로그인하면 저절로 시작해요.",
                "멈추면 몇 초 안에 다시 떠요.",
                "떠 있는 동안 작업 표시줄 오른쪽 알림 영역에 TF Deck 아이콘이 있어요. 누르면 이 앱이 열리고, 오른쪽 클릭 → **TF Deck 끝내기**를 누르면 이 앱과 함께 꺼져요. 다음에 로그인하거나 이 앱을 열면 다시 켜져요.",
                "설정(Ctrl+,) → **일반**에서 끌 수 있어요. 끄면 덱의 키가 동작하지 않고, 설정 앱에서 바꾼 것도 덱에 가지 않아요.",
                "Windows 설정의 시작 프로그램에서 TF Deck을 껐다면 **Windows 설정 → 앱 → 시작 프로그램**에서 다시 켜요."),
        ], ["intro", "t-nokey"]),
        new("deck-update", HelpGroup.Link, "\uE896", "덱 앱 업데이트", [
            new HelpBlock.Lead("PC 프로그램에는 같은 때 만든 덱 앱이 들어 있어요. 덱의 덱 앱이 그보다 옛것이면 Wi-Fi로 보내 올릴 수 있어요."),
            new HelpBlock.Steps(
                "PC 프로그램을 새 버전으로 설치해요.",
                "설정(Ctrl+,) → **연결**의 **덱 앱 업데이트**에서 **덱 앱 업데이트**를 눌러요. 명령 막대의 연결 상태를 눌러도 같은 버튼이 있어요.",
                "덱 화면에 받는 정도가 보여요. 다 받으면 덱이 설치하고 덱 앱이 다시 시작돼요. 그다음 저절로 다시 연결돼요."),
            new HelpBlock.Bullets(
                "PC 프로그램의 앞자리가 덱 앱보다 높아도 덱 앱은 올릴 수 있어요. 올리기 전에는 덱 화면에 업데이트하라는 안내만 떠요.",
                "덱 앱이 PC 프로그램보다 새것이면 PC 프로그램을 새로 설치해요.",
                "덱이 10초 동안 답하지 않으면 덱 앱이 이 기능보다 옛것이에요. 덱 앱을 USB로 한 번 다시 설치해요."),
        ], ["t-version"]),

        // MARK: 문제 해결
        new("p-notfound", HelpGroup.Trouble, Question, "덱이 목록에 안 보여요", [
            new HelpBlock.Lead("위에서부터 하나씩 확인해 보세요. 지금 이 PC의 상태도 같이 보여 드려요."),
            new HelpBlock.LiveStatus(),
            new HelpBlock.Steps(
                "**덱 앱이 떠 있나요?** 덱 화면에 ‘컴퓨터를 기다리고 있어요’나 키가 보여야 해요.",
                "**같은 Wi-Fi인가요?** 덱 왼쪽 손잡이를 눌러 메뉴 → **Wi-Fi**에서 확인해요. 같은 공유기라도 게스트 Wi-Fi나 ‘기기 간 통신 차단’이 켜진 Wi-Fi에서는 서로 찾지 못해요.",
                "**네트워크 프로필이 개인 네트워크인가요?** 공용 네트워크에서는 Windows 방화벽이 덱 찾기를 막을 수 있어요. **Windows 설정 → 네트워크 및 인터넷 → Wi-Fi(또는 이더넷) → 속성**에서 네트워크 프로필 유형을 **개인 네트워크**로 바꿔요.",
                "**덱 연결이 켜져 있나요?** 설정(Ctrl+,) → **일반**에서 ‘로그인할 때 덱 연결 켜기’를 확인해요.",
                "**그래도 안 보이면** 공유기나 회사 네트워크가 기기 찾기를 막고 있을 수 있어요. [주소로 직접 연결하기](help:manual)를 따라 해 보세요."),
        ], ["t-version", "background", "pairing"]),
        new("t-drop", HelpGroup.Trouble, Question, "연결이 자꾸 끊겨요", [
            new HelpBlock.Lead("끊겨도 저절로 다시 이어져요. 오래 걸리면 아래를 확인해 보세요."),
            new HelpBlock.Bullets(
                "덱이 15초 동안 응답하지 않으면 끊고 다시 찾아요. 덱 쪽 Wi-Fi 신호가 약하면 자주 끊길 수 있어요.",
                "PC가 절전 모드에서 깨어나면 바로 다시 연결해요.",
                "덱을 다시 켰다면 덱 앱이 뜬 뒤 다시 찾을 때까지 잠깐 걸려요.",
                "설정(Ctrl+,) → **진단**에서 최근 연결 기록과 끊긴 까닭을 볼 수 있어요.",
                "설정(Ctrl+,) → **연결**에서 ‘덱 연결이 끊기면 알리기’를 켜면, 끊긴 뒤 1분 안에 다시 이어지지 않을 때 Windows 알림을 한 번 보내요. 알림이 오지 않으면 **Windows 설정 → 시스템 → 알림**에서 TF Deck이 켜져 있는지 확인해요. 보내지 못했으면 진단의 기록에 ‘알림 못 보냄’이 남아요."),
        ], ["deck-screen", "p-notfound"]),
        new("t-version", HelpGroup.Trouble, Question, "덱이 연결을 거절해요", [
            new HelpBlock.Lead("덱 앱과 PC 프로그램이 서로 다른 통신 규격을 쓰면 키가 동작하지 않아요."),
            new HelpBlock.Bullets(
                "덱 앱과 PC 프로그램은 버전 앞자리가 같아야 해요. 덱 앱 버전은 덱 메뉴(왼쪽 가장자리 손잡이)에, PC 프로그램 버전은 설정(Ctrl+,) → **진단**에 나와요.",
                "덱 앱이 옛것이면 [덱 앱 업데이트](help:deck-update)로 올려요. PC 프로그램이 옛것이면 PC 프로그램을 새로 설치해요.",
                $"덱 앱 설치 방법은 [설치 안내 (GitHub)]({Install})의 ‘덱 앱 설치’에 있어요.",
                "덱에서 이 PC와의 페어링을 지웠다면 다시 페어링해야 해요. 설정(Ctrl+,) → **진단**의 기록에 까닭이 나와요."),
        ], ["deck-update", "p-notfound"]),
        new("t-nokey", HelpGroup.Trouble, Question, "키를 눌러도 PC가 반응하지 않아요", [
            new HelpBlock.Bullets(
                "덱 맨 윗줄의 점이 채워져 있는지 봐요. 비어 있으면 연결이 끊긴 상태예요.",
                "설정(Ctrl+,) → **일반**에서 덱 연결이 켜져 있는지 확인해요.",
                "앱 키라면 그 앱이 지워지거나 옮겨지지 않았는지 확인해요.",
                "대기 화면이 떠 있었다면 첫 누름은 깨우기만 해요. 한 번 더 눌러요."),
        ], ["deck-screen", "background"]),
        new("t-dark", HelpGroup.Trouble, Question, "덱 화면이 어두워요", [
            new HelpBlock.Lead("PC와 연결이 끊긴 채로 60초 동안 만지지 않으면 화면을 가장 어둡게 해요."),
            new HelpBlock.Bullets(
                "화면을 만지거나 다시 연결되면 원래 밝기로 돌아와요.",
                "계속 어둡다면 연결이 끊긴 것이니 [덱이 목록에 안 보여요](help:p-notfound)를 따라 확인해요.",
                "화면이 아예 꺼져 있다면 PC 화면이 꺼졌거나 PC가 절전 모드인 거예요. PC를 깨우면 같이 켜져요."),
        ], ["deck-screen"]),
        new("t-music", HelpGroup.Trouble, Question, "곡 정보가 안 보여요", [
            new HelpBlock.Lead("음악 위젯은 Windows가 ‘지금 재생 중’으로 아는 곡을 보여 줘요. 볼륨을 바꿀 때나 빠른 설정(Win+A)에 뜨는 미디어 칸의 곡이에요."),
            new HelpBlock.Bullets(
                "거기에 아무것도 없으면 덱에도 ‘재생 중인 음악이 없어요’가 떠요.",
                "음악 위젯은 덱에 하나만 놓을 수 있어요."),
        ], ["widgets"]),
    ];
}

// MARK: - 창

/// <summary>도움말 창: 왼쪽 목차와 찾기, 오른쪽 글. 뒤로·앞으로 간 글을 기억한다 (Mac 의 Guide).</summary>
public sealed class HelpWindow : Window
{
    private readonly SearchBox search = new("도움말 찾기");
    private readonly ListBox list = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly TextBlock empty = Ui.Note("").With(t => t.Margin = new Thickness(12, 16, 12, 0));
    private readonly ScrollViewer page = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly Button back;
    private readonly Button forward;
    private readonly List<string> history = [];
    private int position = -1;
    private bool selecting;

    public HelpWindow()
    {
        Title = "TF Deck 도움말";
        Width = 900;
        Height = 660;
        MinWidth = 680;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        back = Ui.Subtle(Ui.Glyph("", 14), () => Go(-1), "뒤로");
        forward = Ui.Subtle(Ui.Glyph("", 14), () => Go(1), "앞으로");
        search.Box.TextChanged += (_, _) => Fill();
        list.SelectionChanged += (_, _) =>
        {
            if (!selecting && list.SelectedItem is ListBoxItem { Tag: string id }) Open(id);
        };
        var side = new DockPanel { Margin = new Thickness(8, 8, 8, 8) };
        var top = Ui.VStack(8, Ui.HStack(2, back, forward), search);
        DockPanel.SetDock(top, Dock.Top);
        side.Children.Add(top);
        side.Children.Add(Ui.Layers(list, empty).With(g => g.Margin = new Thickness(0, 8, 0, 0)));
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var line = new Border().Res(Border.BackgroundProperty, "DividerStrokeColorDefaultBrush");
        Grid.SetColumn(line, 1);
        Grid.SetColumn(page, 2);
        root.Children.Add(new Border { Child = side }.Res(Border.BackgroundProperty, "LayerFillColorDefaultBrush"));
        root.Children.Add(line);
        root.Children.Add(page);
        Content = root;
        Guide.HelpKey(this);
        Fill();
    }

    /// <summary>이 글을 보이고 창을 앞으로 가져온다. 모르는 글이면 지금 글 그대로다.</summary>
    public void Open(string id)
    {
        if (HelpArticle.Find(id) is not null && (position < 0 || history[position] != id))
        {
            history.RemoveRange(position + 1, history.Count - position - 1);
            history.Add(id);
            position = history.Count - 1;
            Render();
        }
        else if (position < 0)
        {
            history.Add("intro");
            position = 0;
            Render();
        }
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void Go(int step)
    {
        var next = position + step;
        if (next < 0 || next >= history.Count) return;
        position = next;
        Render();
    }

    private string Current => history[position];

    /// <summary>찾는 말에 맞는 글을 묶음별로 늘어놓는다</summary>
    private void Fill()
    {
        var query = search.Text.Trim();
        var matches = HelpArticle.All.Where(a => query.Length == 0
            || a.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || a.SearchText.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        selecting = true;
        list.Items.Clear();
        foreach (var group in Enum.GetValues<HelpGroup>())
        {
            var items = matches.Where(a => a.Group == group).ToList();
            if (items.Count == 0) continue;
            list.Items.Add(new ListBoxItem
            {
                Content = Ui.Text(HelpArticle.GroupName(group), 12, FontWeights.SemiBold).Secondary(),
                IsHitTestVisible = false,
                Focusable = false,
                Margin = new Thickness(0, list.Items.Count > 0 ? 10 : 0, 0, 0),
            });
            foreach (var article in items)
            {
                list.Items.Add(new ListBoxItem
                {
                    Tag = article.Id,
                    Content = Ui.HStack(10, Ui.Glyph(article.Glyph, 14), Ui.Text(article.Title, 13)),
                });
            }
        }
        selecting = false;
        empty.Text = matches.Count == 0 ? $"‘{query}’에 맞는 글이 없어요" : "";
        empty.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (position >= 0) Highlight();
    }

    private void Highlight()
    {
        selecting = true;
        list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag as string == Current);
        list.SelectedItem?.With(i => list.ScrollIntoView(i));
        selecting = false;
    }

    private void Render()
    {
        back.IsEnabled = position > 0;
        forward.IsEnabled = position < history.Count - 1;
        Highlight();
        if (HelpArticle.Find(Current) is not { } article) return;
        page.Content = new ArticleView(article);
        page.ScrollToTop();
    }
}

/// <summary>글 하나</summary>
internal sealed class ArticleView : Stack
{
    public ArticleView(HelpArticle article) : base(Orientation.Vertical, 14)
    {
        MaxWidth = 640;
        Margin = new Thickness(36, 28, 36, 28);
        HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(Ui.Text(HelpArticle.GroupName(article.Group), 13, FontWeights.SemiBold).Secondary());
        Children.Add(Ui.Para(article.Title, 28).With(t =>
        {
            t.FontWeight = FontWeights.SemiBold;
            t.Margin = new Thickness(0, 0, 0, 2);
        }));
        foreach (var block in article.Blocks) Children.Add(Block(block));
        if (article.Related is { Length: > 0 } related)
        {
            Children.Add(Ui.Divider().With(d => d.Margin = new Thickness(0, 10, 0, 0)));
            Children.Add(Ui.Heading("관련 글"));
            foreach (var id in related)
            {
                if (HelpArticle.Find(id) is not { } other) continue;
                var link = new Button
                {
                    Content = Ui.HStack(6, Ui.Glyph("", 10), Ui.Text(other.Title)),
                }.Res(StyleProperty, "LinkButtonStyle");
                link.Click += (_, _) => App.OpenLink(new Uri($"help:{id}"));
                Children.Add(link);
            }
        }
    }

    private static UIElement Block(HelpBlock block) => block switch
    {
        HelpBlock.Lead b => Guide.Rich(b.Text, 16).Secondary(),
        HelpBlock.Heading b => Ui.Para(b.Text, 20).With(t =>
        {
            t.FontWeight = FontWeights.SemiBold;
            t.Margin = new Thickness(0, 8, 0, 0);
        }),
        HelpBlock.Body b => Guide.Rich(b.Text),
        HelpBlock.Steps b => List(b.Items.Select((_, i) => $"{i + 1}.").ToArray(), b.Items),
        HelpBlock.Bullets b => List(b.Items.Select(_ => "•").ToArray(), b.Items),
        HelpBlock.Note b => Callout(b.Text, "", "AccentFillColorDefaultBrush", "AccentTextFillColorPrimaryBrush"),
        HelpBlock.Warning b => Callout(b.Text, "", "SystemFillColorCautionBrush", "SystemFillColorCautionBrush"),
        HelpBlock.Table b => Table(b.Head, b.Rows),
        HelpBlock.Gestures b => Ui.VStack(16, b.Items.Select(item => (UIElement)Ui.Row(14,
            Ui.Auto(Guide.IconTile(item.Glyph, 44, 24)),
            Ui.Fill(Ui.VStack(4, Ui.Heading(item.Title), Guide.Rich(item.Text))))).ToArray()),
        HelpBlock.Parts => Parts(),
        HelpBlock.Models => Ui.HStack(28,
            Model(TossFrontFigure.Model.Gen1, "1세대", "흰색. 위쪽은 비어 있고,\n아래에 IC 카드 꽂는 곳"),
            Model(TossFrontFigure.Model.Gen15, "1.5세대", "1세대와 같은 모양에\n위쪽 가운데 가로 홈"),
            Model(TossFrontFigure.Model.Gen2, "2세대", "더 작아요. 위쪽 카메라 두 개,\n오른쪽 옆 마그네틱 카드 리더")).With(s =>
            {
                s.HorizontalAlignment = HorizontalAlignment.Center;
                s.Margin = new Thickness(0, 8, 0, 8);
            }),
        HelpBlock.LiveStatus => new LiveStatus(),
        HelpBlock.Action b => Ui.Button(b.Title, () => App.OpenLink(new Uri(b.Url)), accent: true).With(button =>
        {
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 4, 0, 4);
        }),
        _ => new Border(),
    };

    /// <summary>번호나 점을 붙인 줄들</summary>
    private static Stack List(string[] marks, string[] items) => Ui.VStack(8, items.Select((item, i) => (UIElement)Ui.Row(8,
        Ui.Fixed(Ui.Text(marks[i]).Secondary().With(t =>
        {
            t.HorizontalAlignment = HorizontalAlignment.Right;
            t.VerticalAlignment = VerticalAlignment.Top;
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
        }), 20),
        Ui.Fill(Guide.Rich(item)))).ToArray());

    private static Grid Callout(string text, string glyph, string tint, string ink) => Guide.Tinted(new Border
    {
        Padding = new Thickness(12),
        Child = Ui.Row(10,
            Ui.Auto(Ui.Glyph(glyph).Res(TextBlock.ForegroundProperty, ink).With(t => t.VerticalAlignment = VerticalAlignment.Top)),
            Ui.Fill(Guide.Rich(text))),
    }, tint, 0.1, new CornerRadius(8));

    private static Border Table(string[] head, string[][] rows)
    {
        var grid = new Grid();
        for (var c = 0; c < head.Length; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = c == head.Length - 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        }
        void Cell(UIElement element, int row, int column)
        {
            if (element is FrameworkElement e) e.Margin = new Thickness(0, 0, column < head.Length - 1 ? 18 : 0, 8);
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < head.Length; c++) Cell(Ui.Text(head[c], 13, FontWeights.SemiBold).Secondary(), 0, c);
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var divider = Ui.Divider();
        Grid.SetRow(divider, 1);
        Grid.SetColumnSpan(divider, head.Length);
        divider.Margin = new Thickness(0, 0, 0, 8);
        grid.Children.Add(divider);
        for (var r = 0; r < rows.Length; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var c = 0; c < rows[r].Length; c++) Cell(Ui.Para(rows[r][c]), r + 2, c);
        }
        return Guide.Card(grid).With(b => b.Padding = new Thickness(14, 14, 14, 6));
    }

    private static Stack Model(TossFrontFigure.Model model, string title, string caption) => Ui.VStack(10,
        new TossFrontFigure(TossFrontFigure.Screen.Waiting, model, model == TossFrontFigure.Model.Gen2 ? 96 : 112),
        Ui.Heading(title).With(t => t.TextAlignment = TextAlignment.Center),
        Ui.Note(caption).With(t => t.TextAlignment = TextAlignment.Center)).With(s => s.VerticalAlignment = VerticalAlignment.Bottom);

    /// <summary>덱 앱 → 백그라운드 프로그램 → 설정 앱</summary>
    private static Grid Parts()
    {
        static UIElement Node(string glyph, string title, string place, string text) => Guide.Card(Ui.VStack(5,
            Ui.Glyph(glyph, 22).With(t => t.Height = 28),
            Ui.Heading(title).With(t => t.TextAlignment = TextAlignment.Center),
            Ui.Caption(place).With(t => t.TextAlignment = TextAlignment.Center),
            Ui.Para(text, 13).With(t =>
            {
                t.TextAlignment = TextAlignment.Center;
                t.Margin = new Thickness(0, 2, 0, 0);
            })), 12);
        static UIElement Edge(string label) => Ui.VStack(2,
            Ui.Text(label, 11).Secondary().With(t => t.HorizontalAlignment = HorizontalAlignment.Center),
            Ui.Glyph("", 14).Secondary()).With(s => s.Margin = new Thickness(0, 30, 0, 0));
        return Ui.Row(0,
            Ui.Fill(Node("", "덱 앱", "토스 프론트", "키를 그리고 누름을 PC에 보내요. 기기는 이 앱에 고정돼요.")),
            Ui.Fixed(Edge("Wi-Fi"), 54),
            Ui.Fill(Node("", "백그라운드 프로그램", "PC · 늘 켜짐", "덱과의 연결을 맡아요. 로그인하면 저절로 시작하고, 멈추면 다시 떠요.")),
            Ui.Fixed(Edge("PC 안"), 54),
            Ui.Fill(Node("", "설정 앱", "PC · 꾸밀 때만", "키를 넣고 꾸미는 창이에요. 닫아도 덱은 계속 동작해요.")));
    }
}

/// <summary>문제 해결 글에 붙이는 이 PC 의 지금 상태</summary>
internal sealed class LiveStatus : Border
{
    private readonly Editor editor = App.Editor;
    private readonly BackgroundAgent background = App.Background;
    private readonly Stack rows = Ui.VStack(10);
    private string shown = "";

    public LiveStatus()
    {
        Child = Guide.Card(Ui.VStack(10,
            Ui.HStack(8, Ui.Glyph(""), Ui.Heading("지금 상태")),
            rows));
        Watch.On(this, editor, Render, nameof(Editor.State));
        Watch.On(this, background, Render, nameof(BackgroundAgent.State));
    }

    private void Render()
    {
        var state = editor.State;
        var on = background.State == BackgroundAgent.Status.On;
        var count = state?.Decks.Count ?? 0;
        var next = $"{on}|{state?.Discovery}|{state?.PrivateNetwork}|{count}";
        if (next == shown) return;
        shown = next;
        rows.Children.Clear();
        rows.Children.Add(Row(on, on ? "켜짐" : "꺼짐", "덱 연결 (백그라운드 프로그램)"));
        rows.Children.Add(state?.Discovery switch
        {
            true => Row(true, "돌고 있음", "덱 찾기"),
            false => Row(false, "시작하지 못함", "덱 찾기 · 같은 네트워크에서 덱을 찾지 못하고 있어요"),
            null => Row(null, "모름", "덱 찾기"),
        });
        rows.Children.Add(state?.PrivateNetwork switch
        {
            true => Row(true, "개인", "네트워크 프로필"),
            false => Ui.Row(8,
                Ui.Fill(Row(false, "공용", "네트워크 프로필 · 공용이면 Windows 방화벽이 덱 찾기를 막을 수 있어요")),
                Ui.Auto(Ui.Button("네트워크 설정 열기", Guide.OpenNetworkSettings).With(b => b.VerticalAlignment = VerticalAlignment.Center))),
            null => Row(null, "모름", "네트워크 프로필"),
        });
        rows.Children.Add(Row(count > 0 ? true : null, count > 0 ? $"{count}대" : "찾는 중", "같은 Wi-Fi에서 찾은 덱"));
    }

    /// <summary>ok 가 null 이면 기다리는 중</summary>
    private static Grid Row(bool? ok, string value, string name) => Ui.Row(10,
        Ui.Fixed(Guide.Pill(ok, value, icon: false), 96),
        Ui.Fill(Ui.Para(name).With(t => t.VerticalAlignment = VerticalAlignment.Center)));
}
