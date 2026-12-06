import Control
import ServiceManagement
import SwiftUI

/// 도구 막대의 연결 상태. 누르면 덱을 고르고 페어링하고 연결을 해제한다.
struct StatusButton: View {
    @Environment(Editor.self) private var editor
    @State private var open = false
    @State private var asked = false

    var body: some View {
        Button {
            open.toggle()
        } label: {
            HStack(spacing: 6) {
                Circle().fill(color).frame(width: 8, height: 8)
                Text(title)
            }
            .padding(.horizontal, 4)
        }
        .help("연결 정보")
        .popover(isPresented: $open, arrowEdge: .bottom) { StatusPopover().frame(width: 300) }
        .onChange(of: editor.state?.link) { _, link in
            // 페어링한 덱이 없으면 처음에 한 번 덱 고르기를 열어 둔다
            if link == .notPaired, !asked {
                asked = true
                open = true
            }
        }
        .onChange(of: editor.state?.pairing) { _, step in
            if case .code = step { open = true }
        }
    }

    private var title: String {
        if editor.unreachable != nil { return "백그라운드 꺼짐" }
        if editor.reconnecting { return "다시 연결하는 중" }
        if editor.state?.pairing != nil { return "페어링 중" }
        return switch editor.state?.link {
        case .connected: "덱 연결됨"
        case .searching: "덱 찾는 중"
        case .notPaired: "덱 연결 안 됨"
        case nil: "연결하는 중"
        }
    }

    private var color: Color {
        if editor.unreachable != nil { return .red }
        if editor.reconnecting { return .orange }
        return switch editor.state?.link {
        case .connected: .green
        case .searching, nil: .orange
        case .notPaired: .secondary
        }
    }
}

private struct StatusPopover: View {
    @Environment(Editor.self) private var editor
    @State private var choosing = false
    @State private var confirmUnpair = false

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            if let message = editor.unreachable {
                title("백그라운드 프로그램에 연결하지 못했어요")
                note("\(message). 오른쪽 위 톱니바퀴에서 덱 연결을 켜 주세요.")
            } else if let step = editor.state?.pairing {
                pairing(step)
            } else {
                switch editor.state?.link {
                case .connected(let deck):
                    title("덱이 Wi-Fi로 연결돼 있어요")
                    note("\(deck) · 여기서 바꾼 내용은 바로 덱에 보여요. 저장 버튼은 따로 없어요.")
                    paired
                case .searching(let deck):
                    title("덱을 찾고 있어요")
                    note("\(deck)이 켜져 있고 이 Mac과 같은 Wi-Fi에 있으면 저절로 다시 연결돼요. 그동안 바꾼 내용은 저장해 두었다가 연결되면 보내요.")
                    paired
                case .notPaired:
                    title("연결할 덱을 골라 주세요")
                    note("덱 앱이 켜져 있고 이 Mac과 같은 Wi-Fi에 있으면 여기에 보여요.")
                    deckList
                case nil:
                    HStack { ProgressView().controlSize(.small); Text("백그라운드 프로그램에 연결하는 중이에요") }
                }
            }
        }
        .padding(16)
    }

    @ViewBuilder
    private var paired: some View {
        Divider()
        DisclosureGroup("다른 덱으로 바꾸기", isExpanded: $choosing) { deckList.padding(.top, 6) }
        Button("이 덱과 연결 해제…", role: .destructive) { confirmUnpair = true }
            .confirmationDialog("이 덱과 연결을 해제할까요?", isPresented: $confirmUnpair) {
                Button("연결 해제", role: .destructive) { Task { await editor.send(.unpair) } }
            } message: {
                Text("덱의 키가 더는 이 Mac에서 동작하지 않아요. 다시 쓰려면 덱을 골라 숫자를 맞춰야 해요.")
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
        }
    }

    @ViewBuilder
    private func pairing(_ step: PairingStep) -> some View {
        switch step {
        case .connecting(let deck):
            title("\(deck)에 연결하는 중이에요")
            HStack { ProgressView().controlSize(.small); Spacer(); cancel }
        case .code(let code):
            title("덱 화면의 숫자와 같나요?")
            // 세 자리씩 띄워 읽기 쉽게 한다
            Text(code.enumerated().map { $0.offset == 3 ? " \($0.element)" : "\($0.element)" }.joined())
                .font(.system(size: 34, weight: .semibold, design: .rounded))
                .monospacedDigit()
                .frame(maxWidth: .infinity)
                .padding(.vertical, 4)
            note("같을 때만 연결하세요. 다르면 같은 Wi-Fi에 있는 다른 기기가 끼어든 것일 수 있어요.")
            HStack {
                Button("달라요") { Task { await editor.send(.answerPair(false)) } }
                Spacer()
                Button("같아요") { Task { await editor.send(.answerPair(true)) } }.keyboardShortcut(.defaultAction)
            }
        case .waitingDeck:
            title("덱에서 ‘연결’을 눌러 주세요")
            note("덱 화면에도 같은 숫자가 떠 있어요.")
            HStack { ProgressView().controlSize(.small); Spacer(); cancel }
        case .failed(let message):
            title("연결하지 못했어요")
            note(message)
            Button("다시 고르기") { Task { await editor.send(.cancelPair) } }
        }
    }

    private var cancel: some View {
        Button("그만두기") { Task { await editor.send(.cancelPair) } }
    }

    private func reply(_ reply: ControlReply) {
        if case .failed(let message) = reply { editor.show(message, undoable: false) }
    }

    private func title(_ text: String) -> some View {
        Text(text).font(.headline).fixedSize(horizontal: false, vertical: true)
    }

    private func note(_ text: String) -> some View {
        Text(text).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
    }
}

/// 도구 막대의 톱니바퀴: 백그라운드 켜기와 끄기
struct BackgroundButton: View {
    @Environment(Background.self) private var background
    @State private var open = false
    @State private var confirmOff = false

    var body: some View {
        Button {
            open.toggle()
        } label: {
            Image(systemName: "gearshape")
        }
        .help("설정")
        .popover(isPresented: $open, arrowEdge: .bottom) {
            VStack(alignment: .leading, spacing: 12) {
                Text("백그라운드").font(.headline)
                Text("이 창을 닫아도 덱은 계속 동작해요. 덱 연결은 Mac에 로그인하면 저절로 시작돼요.")
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                Toggle("로그인할 때 덱 연결 켜기", isOn: Binding(get: { background.state != .off }, set: { on in
                    if on { background.enable() } else { confirmOff = true }
                }))
                .toggleStyle(.switch)
                .confirmationDialog("덱 연결을 끌까요?", isPresented: $confirmOff) {
                    Button("끄기", role: .destructive) { background.disable() }
                } message: {
                    Text("끄면 덱의 키가 동작하지 않고, 이 창에서 바꾼 내용도 덱에 가지 않아요.")
                }
                if background.state == .needsApproval {
                    Text("시스템 설정의 로그인 항목에서 TF Deck을 허용해 주세요.")
                        .font(.callout).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true)
                    Button("로그인 항목 열기") { SMAppService.openSystemSettingsLoginItems() }
                }
                if let error = background.error {
                    Text(error).font(.callout).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
                }
            }
            .padding(16)
            .frame(width: 290)
        }
    }
}
