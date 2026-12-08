import Control
import SwiftUI

/// 도구 막대의 연결 상태. 누르면 덱을 고르고 페어링하고 연결을 해제한다.
struct StatusButton: View {
    @Environment(Editor.self) private var editor
    @Environment(Guide.self) private var guide
    @State private var open = false

    var body: some View {
        Button {
            open.toggle()
        } label: {
            HStack(spacing: 6) {
                Circle().fill(color).frame(width: 8, height: 8)
                Text(title).contentTransition(.opacity)
            }
            .animation(.tfFade, value: title)
            .padding(.horizontal, 4)
        }
        .help("연결 정보")
        .popover(isPresented: $open, arrowEdge: .bottom) { StatusPopover().frame(width: 300) }
        .onChange(of: editor.state?.pairing) { _, step in
            // 처음 설정 안내에서 페어링하면 숫자는 안내 안에 보인다
            if case .code = step, !guide.onboarding { open = true }
        }
    }

    private var title: String {
        if editor.unreachable != nil { return "백그라운드 꺼짐" }
        if editor.reconnecting { return "다시 연결하는 중" }
        if editor.state?.pairing != nil { return "페어링 중" }
        if editor.state?.deckUpdate?.required == true { return "덱 앱 업데이트 필요" }
        return switch editor.state?.link {
        case .connected: "덱 연결됨"
        case .searching: "덱 찾는 중"
        case .notPaired: "덱 연결 안 됨"
        case nil: "연결하는 중"
        }
    }

    private var color: Color {
        if editor.unreachable != nil { return .red }
        if editor.reconnecting || editor.state?.deckUpdate?.required == true { return .orange }
        return switch editor.state?.link {
        case .connected: .green
        case .searching, nil: .orange
        case .notPaired: .secondary
        }
    }
}

private struct StatusPopover: View {
    @Environment(Editor.self) private var editor
    @Environment(\.openSettings) private var openSettings
    @AppStorage("settingsTab") private var settingsTab = SettingsTab.connection
    @State private var choosing = false
    @State private var confirmUnpair = false

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            if let message = editor.unreachable {
                heading("백그라운드 프로그램에 연결하지 못했어요")
                caption("\(message). 설정의 일반 탭에서 덱 연결을 켜 주세요.")
            } else if editor.state?.pairing != nil {
                PairPicker()
            } else {
                switch editor.state?.link {
                case .connected(let deck) where editor.state?.deckUpdate?.required == true:
                    heading("덱 앱을 업데이트해야 해요")
                    caption("\(deck)의 덱 앱이 이 Mac 프로그램보다 옛것이라 키가 동작하지 않아요.")
                    update
                    paired
                case .connected(let deck):
                    heading("덱이 Wi-Fi로 연결돼 있어요")
                    caption("\(deck) · 여기서 바꾼 내용은 바로 덱에 보여요. 저장 버튼은 따로 없어요.")
                    update
                    paired
                case .searching(let deck):
                    heading("덱을 찾고 있어요")
                    caption("\(deck)이 켜져 있고 이 Mac과 같은 Wi-Fi에 있으면 저절로 다시 연결돼요. 그동안 바꾼 내용은 저장해 두었다가 연결되면 보내요.")
                    update
                    Link("덱이 보이지 않나요?", destination: URL(string: "help:p-notfound")!).font(.callout)
                    paired
                case .notPaired:
                    heading("연결할 덱을 골라 주세요")
                    caption("덱 앱이 켜져 있고 이 Mac과 같은 Wi-Fi에 있으면 여기에 보여요.")
                    PairPicker()
                    Link("덱이 보이지 않나요?", destination: URL(string: "help:p-notfound")!).font(.callout)
                case nil:
                    HStack { ProgressView().controlSize(.small); Text("백그라운드 프로그램에 연결하는 중이에요") }
                }
            }
            if editor.state != nil {
                Divider()
                Button("연결 설정…") {
                    settingsTab = .connection
                    openSettings()
                }
                .buttonStyle(.link)
            }
        }
        .padding(16)
    }

    @ViewBuilder
    private var update: some View {
        if let state = editor.state, let update = state.deckUpdate {
            Divider()
            DeckUpdateView(update: update, current: state.connection?.appVersion)
        }
    }

    @ViewBuilder
    private var paired: some View {
        Divider()
        DisclosureGroup("다른 덱으로 바꾸기", isExpanded: $choosing) { PairPicker().padding(.top, 6) }
        Button("이 덱과 연결 해제…", role: .destructive) { confirmUnpair = true }
            .confirmationDialog("이 덱과 연결을 해제할까요?", isPresented: $confirmUnpair) {
                Button("연결 해제", role: .destructive) { Task { await editor.send(.unpair) } }
            } message: {
                Text("덱의 키가 더는 이 Mac에서 동작하지 않아요. 다시 쓰려면 덱을 골라 숫자를 맞춰야 해요.")
            }
    }
}

/// 찾은 덱 목록. 페어링하는 동안에는 그 단계를 보여 준다. 연결 팝오버와 설정 창이 같이 쓴다.
struct PairPicker: View {
    @Environment(Editor.self) private var editor
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        if let step = editor.state?.pairing {
            pairing(step)
        } else {
            deckList
        }
    }

    @ViewBuilder
    private var deckList: some View {
        let decks = (editor.state?.decks ?? []).filter { !$0.paired }
        if decks.isEmpty {
            HStack(spacing: 8) {
                ProgressView().controlSize(.small)
                Text("같은 Wi-Fi에서 덱을 찾고 있어요").font(.callout).foregroundStyle(.secondary)
            }
        }
        ForEach(decks) { deck in
            HStack {
                Image(systemName: "rectangle.portrait")
                Text(deck.name).lineLimit(1)
                Spacer()
                Button("연결") { Task { await reply(editor.send(.pair(deckId: deck.id))) } }
            }
            .transition(.tfPop(offset: CGSize(width: 0, height: 6), reduceMotion: reduceMotion))
        }
    }

    @ViewBuilder
    private func pairing(_ step: PairingStep) -> some View {
        switch step {
        case .connecting(let deck):
            heading("\(deck)에 연결하는 중이에요")
            HStack { ProgressView().controlSize(.small); Spacer(); cancel }
        case .code(let code):
            heading("덱 화면의 숫자와 같나요?")
            // 세 자리씩 띄워 읽기 쉽게 한다
            Text(code.enumerated().map { $0.offset == 3 ? " \($0.element)" : "\($0.element)" }.joined())
                .font(.system(size: 34, weight: .semibold, design: .rounded))
                .monospacedDigit()
                .arrive(scale: 0.92)
                .frame(maxWidth: .infinity)
                .padding(.vertical, 4)
            caption("같을 때만 연결하세요. 다르면 같은 Wi-Fi에 있는 다른 기기가 끼어든 것일 수 있어요.")
            HStack {
                Button("달라요") { Task { await editor.send(.answerPair(false)) } }
                Spacer()
                Button("같아요") { Task { await editor.send(.answerPair(true)) } }.keyboardShortcut(.defaultAction)
            }
        case .waitingDeck:
            heading("덱에서 ‘연결’을 눌러 주세요")
            caption("덱 화면에도 같은 숫자가 떠 있어요.")
            HStack { ProgressView().controlSize(.small); Spacer(); cancel }
        case .failed(let message):
            heading("연결하지 못했어요")
            caption(message)
            Button("다시 고르기") { Task { await editor.send(.cancelPair) } }
        }
    }

    private var cancel: some View {
        Button("그만두기") { Task { await editor.send(.cancelPair) } }
    }

    private func reply(_ reply: ControlReply) {
        if case .failed(let message) = reply { editor.show(message, undoable: false) }
    }
}

private func heading(_ text: String) -> some View {
    Text(text).font(.headline).fixedSize(horizontal: false, vertical: true)
}

private func caption(_ text: String) -> some View {
    Text(text).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
}

/// 덱 앱 업데이트. 설정의 연결 탭과 도구 막대의 연결 정보에 같은 것을 보인다.
struct DeckUpdateView: View {
    @Environment(Editor.self) private var editor
    let update: DeckUpdate
    /// 지금 덱에 있는 덱 앱 버전. 알리지 않는 옛 덱 앱이면 nil
    let current: String?

    var body: some View {
        Group {
            switch update.step {
            case .ready:
                HStack(alignment: .firstTextBaseline, spacing: 12) {
                    Text(update.required
                         ? "덱 앱을 \(update.version)으로 올리면 다시 쓸 수 있어요."
                         : "덱 앱 \(update.version)이 있어요. 지금 덱은 \(current ?? "4.0.0")이에요.")
                        .fixedSize(horizontal: false, vertical: true)
                    Spacer(minLength: 0)
                    send("덱 앱 업데이트")
                }
            case .sending(let progress):
                ProgressView(value: progress) {
                    Text("덱에 보내는 중 · \(Int(progress * 100))%").monospacedDigit()
                }
            case .installing:
                HStack(spacing: 8) {
                    ProgressView().controlSize(.small)
                    Text("덱이 설치하고 있어요. 덱 앱이 다시 시작되면 저절로 다시 연결돼요.").fixedSize(horizontal: false, vertical: true)
                }
            case .failed(let message):
                HStack(alignment: .firstTextBaseline, spacing: 12) {
                    Label {
                        Text(message).fixedSize(horizontal: false, vertical: true)
                    } icon: {
                        Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                    }
                    Spacer(minLength: 0)
                    send("다시 보내기")
                }
            }
        }
        .font(.callout)
        .animation(.tfFade, value: update.step)
    }

    private func send(_ title: String) -> some View {
        Button(title) { Task { await editor.send(.updateDeckApp) } }
            .help("이 Mac 프로그램에 든 덱 앱을 Wi-Fi로 덱에 보내 설치해요")
    }
}
