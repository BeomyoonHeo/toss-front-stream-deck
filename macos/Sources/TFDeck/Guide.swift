import Control
import Deck
import SwiftUI

/// 처음 설정 안내와 도움말 창의 상태. 어디서든 글을 열 수 있게 앱에 하나만 둔다.
@MainActor
@Observable
final class Guide {
    /// 저장소의 설치 안내 (README)
    nonisolated static let installURL = URL(string: "https://github.com/BeomyoonHeo/toss-front-stream-deck#readme")!

    /// 처음 설정 안내 시트를 띄운다
    var onboarding = false
    private(set) var article = "intro"
    private var history = ["intro"]
    private var position = 0

    var canGoBack: Bool { position > 0 }
    var canGoForward: Bool { position < history.count - 1 }

    func show(_ id: String) {
        guard id != article, HelpArticle.find(id) != nil else { return }
        history = Array(history.prefix(position + 1)) + [id]
        position += 1
        article = id
    }

    func back() {
        guard canGoBack else { return }
        position -= 1
        article = history[position]
    }

    func forward() {
        guard canGoForward else { return }
        position += 1
        article = history[position]
    }
}

/// 글 안의 링크: `help:글` 은 도움말, `tfdeck:onboarding` 은 처음 설정 안내, `tfdeck:settings` 는 설정 창의 연결 탭
struct GuideLinks: ViewModifier {
    @Environment(Guide.self) private var guide
    @Environment(\.openWindow) private var openWindow
    @Environment(\.openSettings) private var openSettings
    @AppStorage("settingsTab") private var settingsTab = SettingsTab.connection

    func body(content: Content) -> some View {
        content.environment(\.openURL, OpenURLAction { url in
            switch url.scheme {
            case "help":
                guide.show(url.absoluteString.dropFirst("help:".count).description)
                openWindow(id: "help")
            case "tfdeck" where url.absoluteString == "tfdeck:onboarding":
                guide.onboarding = true
                openWindow(id: "main")
            case "tfdeck" where url.absoluteString == "tfdeck:settings":
                settingsTab = .connection
                openSettings()
            default:
                return .systemAction
            }
            return .handled
        })
    }
}

extension View {
    /// `help:`·`tfdeck:` 링크를 앱 안에서 연다
    func guideLinks() -> some View { modifier(GuideLinks()) }
}

/// 마크다운 한 줄 (굵게, 링크)
func rich(_ text: String) -> AttributedString {
    (try? AttributedString(markdown: text, options: .init(interpretedSyntax: .inlineOnlyPreservingWhitespace))) ?? AttributedString(text)
}

/// 토스 프론트 그림. 1·1.5세대는 두꺼운 흰 베젤에 아래 IC 카드 홈이 있고, 위쪽은 1세대는 비어 있고
/// 1.5세대는 가운데 가로 홈이 있다(실물 확인). 2세대는 검정이고 위 카메라 두 개와 오른쪽 옆 카드 리더가 있다.
struct TossFrontFigure: View {
    enum Screen { case keys, waiting }
    enum Model { case gen1, gen15, gen2 }

    var screen: Screen = .keys
    /// 덱 앱을 실기에서 확인한 1.5세대가 기본
    var model = Model.gen15
    var width: CGFloat = 150

    var body: some View {
        let gen2 = model == .gen2
        let base = DeckSize.base(landscape: false)
        let bezel = width * (gen2 ? 0.07 : 0.09)
        let top = width * (gen2 ? 0.1 : 0.14)
        let bottom = width * (gen2 ? 0.1 : 0.2)
        let screenWidth = width - bezel * 2
        let scale = screenWidth / base.width
        let body = gen2 ? Color(white: 0.13) : Color(white: 0.97)
        let detail = gen2 ? Color(white: 0.3) : Color(white: 0.78)
        VStack(spacing: 0) {
            Group {
                switch model {
                case .gen1: Color.clear.frame(width: 1)
                case .gen15: Capsule().fill(Color(white: 0.2)).frame(width: width * 0.16, height: width * 0.024)
                case .gen2:
                    HStack(spacing: width * 0.05) {
                        ForEach(0..<2, id: \.self) { _ in Circle().fill(Color(white: 0.2)).frame(width: width * 0.035) }
                    }
                }
            }
            .frame(height: top)
            DeckPicture(screen: screen)
                .frame(width: base.width, height: base.height)
                .scaleEffect(scale, anchor: .topLeading)
                .frame(width: screenWidth, height: base.height * scale, alignment: .topLeading)
                .clipShape(RoundedRectangle(cornerRadius: width * 0.02))
            Group {
                if gen2 { Color.clear.frame(width: 1) } else { Capsule().fill(detail).frame(width: width * 0.36, height: width * 0.02) }
            }
            .frame(height: bottom)
        }
        .padding(.horizontal, bezel)
        .background(RoundedRectangle(cornerRadius: width * 0.08).fill(body))
        .overlay(RoundedRectangle(cornerRadius: width * 0.08).strokeBorder(.black.opacity(0.18)))
        .overlay(alignment: .trailing) {
            if gen2 { Capsule().fill(detail).frame(width: width * 0.025, height: width * 0.5).offset(x: width * 0.012) }
        }
        .shadow(color: .black.opacity(0.25), radius: width * 0.06, y: width * 0.03)
        .accessibilityHidden(true)
    }
}

/// 덱 화면 그림. 키는 지금 배치의 첫 쪽을 지금 테마로 그린다.
private struct DeckPicture: View {
    @Environment(Editor.self) private var editor
    let screen: TossFrontFigure.Screen

    var body: some View {
        let theme = editor.theme ?? DeckTheme.all[0]
        // 연결되어 화면이 바뀌면 둘이 겹쳐 흐려지도록 ZStack 에 둔다
        ZStack {
            switch screen {
            case .keys:
                let p = editor.profile
                let readings = editor.state?.readings ?? Readings()
                DeckScreenView(
                    theme: theme, columns: p.columns, rows: p.rows,
                    keys: (p.pages.first?.keys ?? []).enumerated().map { i, key in
                        ShownKey(key: key, look: key.action.look(label: key.label, readings: readings), icon: KeyIcon(key.action.icon), index: i)
                    },
                    stats: readings.stats,
                    legend: LegendInfo(text: "\(Host.current().localizedName ?? "Mac")에 Wi-Fi로 연결됨", online: true, pages: 1, page: 0)
                )
            case .waiting:
                ZStack {
                    theme.colors.plate.color
                    VStack(spacing: 14) {
                        Text("컴퓨터를 기다리고 있어요").font(.system(size: 40, weight: .bold))
                        Text("같은 Wi-Fi에 있는 컴퓨터의\n덱 설정 앱에서 이 덱을 골라\n연결해 주세요.").font(.system(size: 26))
                    }
                    .multilineTextAlignment(.center)
                    .foregroundStyle(theme.colors.legend.color)
                }
            }
        }
        .animation(.tfFade, value: screen)
    }
}
