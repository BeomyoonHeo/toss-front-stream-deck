import AppKit
import Control
import Deck
import ServiceManagement
import SwiftUI
import UserNotifications

enum SettingsTab: String {
    case general, connection, diagnostics
}

/// 설정 창 (⌘,): 일반 · 연결 · 진단
struct SettingsView: View {
    @Environment(Editor.self) private var editor
    @AppStorage("settingsTab") private var tab = SettingsTab.connection

    var body: some View {
        TabView(selection: $tab) {
            GeneralPane().frame(width: 580, height: 440)
                .tabItem { Label("일반", systemImage: "gearshape") }.tag(SettingsTab.general)
            pane { ConnectionPane() }.frame(width: 580, height: 680)
                .tabItem { Label("연결", systemImage: "wifi") }.tag(SettingsTab.connection)
            pane { DiagnosticsPane() }.frame(width: 580, height: 640)
                .tabItem { Label("진단", systemImage: "waveform.path.ecg") }.tag(SettingsTab.diagnostics)
        }
    }

    /// 에이전트의 상태가 있어야 그릴 수 있는 탭
    @ViewBuilder
    private func pane(_ content: () -> some View) -> some View {
        if editor.state != nil {
            content()
        } else {
            ContentUnavailableView("백그라운드 프로그램에 연결하지 못했어요", systemImage: "bolt.horizontal.circle",
                                   description: Text("일반 탭에서 ‘로그인할 때 덱 연결 켜기’를 켜 주세요."))
        }
    }
}

// MARK: - 일반

private struct GeneralPane: View {
    @Environment(Background.self) private var background
    @Environment(Guide.self) private var guide
    @Environment(\.openWindow) private var openWindow
    @State private var confirmOff = false

    var body: some View {
        Form {
            Section {
                Toggle(isOn: Binding(get: { background.state != .off }, set: { on in
                    if on { background.enable() } else { confirmOff = true }
                })) {
                    Text("로그인할 때 덱 연결 켜기")
                    Text("덱의 키를 받는 프로그램이에요. 이 창을 닫아도 덱은 계속 동작해요.")
                }
                .confirmationDialog("덱 연결을 끌까요?", isPresented: $confirmOff) {
                    Button("끄기", role: .destructive) { background.disable() }
                } message: {
                    Text("끄면 덱의 키가 동작하지 않고, 이 창에서 바꾼 내용도 덱에 가지 않아요.")
                }
            } header: {
                Text("백그라운드")
            } footer: {
                VStack(alignment: .leading, spacing: 6) {
                    switch background.state {
                    case .on: Text("로그인 항목에 TF Deck이 들어가 있어요.")
                    case .off: Text("꺼져 있어요. 덱의 키가 동작하지 않고, 바꾼 내용도 덱에 가지 않아요.").foregroundStyle(.orange)
                    case .needsApproval:
                        Text("시스템 설정의 로그인 항목에서 TF Deck을 허용해 주세요.").foregroundStyle(.orange)
                        Button("로그인 항목 열기") { SMAppService.openSystemSettingsLoginItems() }
                    }
                    if let error = background.error { Text(error).foregroundStyle(.red) }
                }
                .font(.callout)
                .foregroundStyle(.secondary)
            }
            Section("이 Mac") {
                LabeledContent {
                    Text(Host.current().localizedName ?? "Mac")
                } label: {
                    Text("덱에 보이는 이름")
                    Text("페어링할 때 덱 화면에 나와요. 시스템 설정 → 일반 → 정보에서 바꿔요.")
                }
            }
            Section("안내") {
                LabeledContent("처음 설정 안내") {
                    Button("다시 보기") {
                        guide.onboarding = true
                        openWindow(id: "main")
                    }
                }
                LabeledContent("도움말") {
                    Button("열기") {
                        guide.show("intro")
                        openWindow(id: "help")
                    }
                }
            }
        }
        .formStyle(.grouped)
    }
}

// MARK: - 연결

private struct ConnectionPane: View {
    @Environment(Editor.self) private var editor
    @State private var choosing = false
    @State private var confirmUnpair = false
    @State private var renaming = false
    @State private var newName = ""
    @State private var manual = false
    @State private var address = ""
    @State private var probing = false
    @State private var probe: ControlReply?
    @State private var notifyNote: String?

    private var state: ControlState { editor.state! }

    var body: some View {
        Form {
            Section("덱") { deck }
            if let update = state.deckUpdate {
                Section("덱 앱 업데이트") { DeckUpdateView(update: update, current: state.connection?.appVersion) }
            }
            Section {
                finding
            } header: {
                Text("덱을 찾는 방법")
            } footer: {
                Text(rich(manual
                     ? "덱 주소는 덱 왼쪽 가장자리의 손잡이를 누르면 나오는 메뉴에 있어요. 주소가 자주 바뀌면 공유기 설정에서 덱에 고정 주소를 주세요. [주소로 직접 연결하기](help:manual)"
                     : "덱이 목록에 안 보이면 [덱이 목록에 안 보여요](help:p-notfound)를 먼저 확인해 보세요."))
                    .font(.callout)
                    .foregroundStyle(.secondary)
            }
            Section("알림") { notify }
        }
        .formStyle(.grouped)
        .onAppear {
            manual = state.settings.address != nil
            address = state.settings.address ?? state.connection?.address ?? ""
            Task { await checkNotifications() }
        }
        .sheet(isPresented: $choosing) { PairSheet() }
        .confirmationDialog("이 덱과 연결을 해제할까요?", isPresented: $confirmUnpair) {
            Button("연결 해제", role: .destructive) { Task { await editor.send(.unpair) } }
        } message: {
            Text("덱의 키가 더는 이 Mac에서 동작하지 않아요. 다시 쓰려면 덱을 골라 숫자를 맞춰야 해요.")
        }
    }

    // MARK: 덱

    @ViewBuilder
    private var deck: some View {
        switch state.link {
        case .notPaired:
            VStack(spacing: 6) {
                Image(systemName: "rectangle.portrait").font(.system(size: 28)).foregroundStyle(.secondary)
                Text("연결한 덱이 없어요").font(.headline)
                Text("같은 Wi-Fi에 있는 덱을 골라 6자리 숫자를 맞추면 연결돼요.").font(.callout).foregroundStyle(.secondary)
                Button("덱 연결하기…") { choosing = true }.padding(.top, 4)
            }
            .frame(maxWidth: .infinity)
            .padding(.vertical, 10)
        case .searching(let name), .connected(let name):
            let on = if case .connected = state.link { true } else { false }
            HStack(spacing: 12) {
                Image(systemName: on ? "rectangle.portrait.fill" : "rectangle.portrait").font(.system(size: 26)).foregroundStyle(.secondary)
                VStack(alignment: .leading, spacing: 2) {
                    if renaming {
                        TextField("덱 이름", text: $newName)
                            .textFieldStyle(.roundedBorder)
                            .onSubmit(rename)
                            .onExitCommand { renaming = false }
                    } else {
                        HStack(spacing: 4) {
                            Text(name).font(.headline)
                            Button {
                                newName = name
                                renaming = true
                            } label: {
                                Image(systemName: "pencil")
                            }
                            .buttonStyle(.borderless)
                            .help("이 Mac에서 부르는 이름 바꾸기")
                        }
                    }
                    Text(on ? "토스 프론트 · Wi-Fi로 연결됨" : "토스 프론트 · 찾는 중").font(.callout).foregroundStyle(.secondary)
                }
                Spacer()
                StatusPill(on: on, text: on ? "연결됨" : "찾는 중")
                Button("다시 연결") { Task { await editor.send(.reconnect) } }
                    .help("연결을 끊고 바로 다시 찾아요")
            }
            .contentTransition(.opacity)
            .animation(.tfFade, value: on)
            if !on, let drop = lastDrop {
                Label {
                    Text("\(drop.time.formatted(date: .omitted, time: .shortened))에 끊겼어요 (\(drop.detail)). 덱이 켜져 있고 같은 Wi-Fi에 있으면 저절로 다시 이어져요.")
                        .fixedSize(horizontal: false, vertical: true)
                } icon: {
                    Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                }
                .font(.callout)
            }
            if let info = state.connection {
                if on {
                    LabeledContent("찾은 방법", value: info.manual ? "입력한 주소" : "자동으로 찾음")
                    LabeledContent("덱 주소", value: info.address)
                    LabeledContent("연결된 지") { Text(info.since, style: .relative) }
                    LabeledContent("응답 시간", value: info.rttMs.map { "\($0)ms" } ?? "재는 중")
                        .rollingNumber(Double(info.rttMs ?? 0))
                    LabeledContent("통신 규격", value: "v\(info.protocolVersion) · 암호화")
                    LabeledContent("덱 앱 버전", value: info.appVersion ?? "모름")
                    // 통신 규격이 다른 덱은 화면 크기를 알리지 않을 수 있다
                    if info.screenWidth > 0 { LabeledContent("덱 화면", value: "\(info.screenWidth)×\(info.screenHeight)") }
                } else if let until = info.until {
                    LabeledContent("마지막 주소", value: info.address)
                    LabeledContent("마지막 연결", value: "\(until.formatted(date: .abbreviated, time: .shortened))까지 \(Duration.seconds(until.timeIntervalSince(info.since)).formatted(.units(allowed: [.hours, .minutes, .seconds], width: .narrow, maximumUnitCount: 2)))")
                }
            }
            if let pairedAt = state.pairedAt {
                LabeledContent("페어링한 날", value: pairedAt.formatted(date: .long, time: .omitted))
            }
            HStack {
                Button("다른 덱으로 바꾸기…") { choosing = true }
                Spacer()
                Button("연결 해제…", role: .destructive) { confirmUnpair = true }
            }
        }
    }

    /// 마지막으로 연결된 뒤에 끊긴 기록
    private var lastDrop: LinkEvent? {
        guard let drop = state.events.last(where: { $0.kind == .dropped }) else { return nil }
        let connected = state.events.last(where: { $0.kind == .connected })
        return connected.map { $0.time <= drop.time } ?? true ? drop : nil
    }

    private func rename() {
        renaming = false
        Task { reply(await editor.send(.renameDeck(newName))) }
    }

    // MARK: 찾는 방법

    @ViewBuilder
    private var finding: some View {
        Picker("", selection: $manual) {
            option("자동으로 찾기", "같은 Wi-Fi에서 덱을 찾아요. 덱 주소가 바뀌어도 따라가요. 대부분 이걸로 충분해요.").tag(false)
            option("주소 직접 입력", "공유기가 기기 찾기를 막아 덱이 목록에 안 보일 때 써요.").tag(true)
        }
        .pickerStyle(.radioGroup)
        .labelsHidden()
        .onChange(of: manual) { _, on in
            probe = nil
            if !on, state.settings.address != nil { save(address: nil) }
        }
        if manual {
            HStack {
                TextField("덱 주소", text: $address, prompt: Text("192.168.0.23"))
                    .textFieldStyle(.roundedBorder)
                    .onSubmit(check)
                Button("확인", action: check).disabled(address.trimmingCharacters(in: .whitespaces).isEmpty || probing)
            }
            if probing {
                HStack(spacing: 6) { ProgressView().controlSize(.small); Text("덱에 인사하는 중이에요") }.font(.callout)
            } else if let probe {
                switch probe {
                case .succeeded(let message):
                    Label("\(message). 이 주소로 연결해요.", systemImage: "checkmark.circle.fill").foregroundStyle(.green).font(.callout)
                        .arrive(offset: CGSize(width: 0, height: 4))
                case .failed(let message):
                    Label(message, systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange).font(.callout)
                        .arrive(offset: CGSize(width: 0, height: 4))
                case .ok:
                    EmptyView()
                }
            } else if let saved = state.settings.address {
                Text("\(saved)로 찾고 있어요.").font(.callout).foregroundStyle(.secondary)
            }
        }
    }

    private func option(_ title: String, _ detail: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(title)
            Text(detail).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        .padding(.vertical, 3)
    }

    /// 주소에 덱이 있는지 보고, 응답하면 그 주소로 찾게 저장한다.
    private func check() {
        let typed = address.trimmingCharacters(in: .whitespaces)
        guard !typed.isEmpty, !probing else { return }
        probing = true
        probe = nil
        Task {
            let answer = await editor.send(.probe(address: typed))
            probing = false
            probe = answer
            if case .succeeded = answer { save(address: typed) }
        }
    }

    private func save(address: String?) {
        var next = state.settings
        next.address = address
        Task { reply(await editor.send(.setConnection(next))) }
    }

    // MARK: 알림

    @ViewBuilder
    private var notify: some View {
        Toggle(isOn: Binding(get: { state.settings.notify }, set: setNotify)) {
            Text("덱 연결이 끊기면 알리기")
            Text("끊긴 뒤 1분 안에 다시 이어지지 않으면 macOS 알림을 한 번 보내요.")
        }
        if let notifyNote {
            HStack {
                Label(notifyNote, systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange).font(.callout)
                Spacer()
                Button("알림 설정 열기") {
                    NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.Notifications-Settings.extension?id=dev.tfdeck.mac")!)
                }
            }
        }
    }

    /// 켤 때 macOS 에 알림 허용을 묻는다. 알림은 에이전트가 TF Deck 이름으로 보낸다.
    private func setNotify(_ on: Bool) {
        var next = state.settings
        next.notify = on
        guard on else {
            notifyNote = nil
            Task { reply(await editor.send(.setConnection(next))) }
            return
        }
        guard Bundle.main.bundleURL.pathExtension == "app" else {
            notifyNote = "앱 번들로 실행해야 알림을 쓸 수 있어요"
            return
        }
        Task {
            let granted = (try? await UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound])) ?? false
            notifyNote = granted ? nil : "macOS 알림 설정에서 TF Deck 알림이 꺼져 있어요"
            if granted { reply(await editor.send(.setConnection(next))) }
        }
    }

    private func checkNotifications() async {
        guard state.settings.notify, Bundle.main.bundleURL.pathExtension == "app" else { return }
        let settings = await UNUserNotificationCenter.current().notificationSettings()
        if settings.authorizationStatus == .denied { notifyNote = "macOS 알림 설정에서 TF Deck 알림이 꺼져 있어요" }
    }

    private func reply(_ reply: ControlReply) {
        if case .failed(let message) = reply { editor.show(message, undoable: false) }
    }
}

/// 덱을 고르고 페어링하는 시트. 새 덱과 연결되면 닫힌다.
private struct PairSheet: View {
    @Environment(Editor.self) private var editor
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("덱 고르기").font(.title3.weight(.semibold))
            Text("덱 앱이 켜져 있고 이 Mac과 같은 Wi-Fi에 있으면 여기에 보여요. 주소를 직접 입력해 확인한 덱도 여기에 보여요.")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            PairPicker()
            HStack {
                Spacer()
                Button("닫기") {
                    if editor.state?.pairing != nil { Task { await editor.send(.cancelPair) } }
                    dismiss()
                }
                .keyboardShortcut(.cancelAction)
            }
        }
        .padding(20)
        .frame(width: 380)
        .onChange(of: editor.state?.link) { _, link in
            if case .connected = link, editor.state?.pairing == nil { dismiss() }
        }
    }
}

// MARK: - 진단

private struct DiagnosticsPane: View {
    @Environment(Editor.self) private var editor
    @Environment(Background.self) private var background
    @State private var copied = false

    private var state: ControlState { editor.state! }

    var body: some View {
        Form {
            Section("점검") {
                LabeledContent("백그라운드 프로그램") {
                    StatusPill(on: background.state == .on, text: background.state == .on ? "켜짐" : "꺼짐", waiting: false)
                }
                LabeledContent("로컬 네트워크 권한") {
                    switch state.localNetwork {
                    case true?: StatusPill(on: true, text: "허용됨")
                    case false?:
                        HStack {
                            Button("시스템 설정 열기") {
                                NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_LocalNetwork")!)
                            }
                            StatusPill(on: false, text: "꺼짐", waiting: false)
                        }
                    case nil: StatusPill(on: false, text: "확인 중")
                    }
                }
                LabeledContent("이 Mac의 네트워크", value: state.network ?? "확인 중")
                LabeledContent {
                    Text(foundText)
                } label: {
                    Text("같은 Wi-Fi에서 찾은 덱")
                    Text("응답하지 않는 오래된 광고도 섞일 수 있어요")
                }
                LabeledContent("덱 연결") {
                    switch state.link {
                    case .connected: StatusPill(on: true, text: state.connection?.rttMs.map { "연결됨 · \($0)ms" } ?? "연결됨")
                    case .searching: StatusPill(on: false, text: "찾는 중")
                    case .notPaired: Text("페어링 없음").foregroundStyle(.secondary)
                    }
                }
            }
            Section("버전") {
                LabeledContent("설정 앱", value: appVersion ?? "개발 빌드")
                LabeledContent("백그라운드 프로그램", value: state.agentVersion ?? "개발 빌드")
                LabeledContent {
                    Text(state.connection?.appVersion ?? "모름")
                } label: {
                    Text("덱 앱")
                    Text("앞자리가 이 Mac과 다르면 덱 앱 업데이트만 할 수 있어요")
                }
                LabeledContent {
                    Text(state.bundledDeckApp ?? "없음")
                } label: {
                    Text("이 Mac에 든 덱 앱")
                    Text("덱의 것보다 새것이면 연결 탭에서 덱에 보낼 수 있어요")
                }
            }
            Section {
                if state.events.isEmpty {
                    Text("아직 기록이 없어요").foregroundStyle(.secondary)
                }
                ForEach(Array(state.events.reversed().enumerated()), id: \.offset) { _, event in
                    HStack(alignment: .firstTextBaseline, spacing: 10) {
                        Text(event.time.formatted(date: .omitted, time: .standard)).monospacedDigit().foregroundStyle(.secondary)
                        Circle().fill(event.kind.color).frame(width: 7, height: 7)
                        Text(event.title).frame(minWidth: 90, alignment: .leading)
                        Text(event.detail).foregroundStyle(.secondary).lineLimit(2)
                        Spacer(minLength: 0)
                    }
                    .font(.callout)
                }
            } header: {
                HStack {
                    Text("최근 연결 기록")
                    Spacer()
                    Text("백그라운드 프로그램이 다시 켜지면 지워져요").font(.caption).foregroundStyle(.secondary)
                }
            }
            Section {
                HStack(alignment: .top, spacing: 12) {
                    Button(copied ? "복사했어요" : "진단 정보 복사") { copy() }
                        .contentTransition(.opacity)
                        .animation(.tfFade, value: copied)
                    Text("위의 점검 결과와 기록, 덱 이름·주소·규격을 복사해요. 페어링 키와 키 배치는 넣지 않아요.")
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
            }
        }
        .formStyle(.grouped)
    }

    private var appVersion: String? { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String }

    private var foundText: String {
        let count = state.decks.count
        guard count > 0 else { return "없음" }
        switch state.link {
        case .notPaired: return "\(count)대"
        default: return "\(count)대 · " + (state.decks.contains(where: \.paired) ? "이 덱 포함" : "이 덱 없음")
        }
    }

    private func copy() {
        let link = switch state.link {
        case .connected(let deck): "연결됨 · \(deck)"
        case .searching(let deck): "찾는 중 · \(deck)"
        case .notPaired: "페어링 없음"
        }
        var lines = [
            "TF Deck 진단 · \(Date().formatted(date: .numeric, time: .standard))",
            "앱: \(appVersion ?? "개발 빌드") · 백그라운드 프로그램: \(state.agentVersion ?? "개발 빌드") · 덱 앱: \(state.connection?.appVersion ?? "모름") · 이 Mac에 든 덱 앱: \(state.bundledDeckApp ?? "없음") · macOS \(ProcessInfo.processInfo.operatingSystemVersionString)",
            "백그라운드 프로그램: \(background.state == .on ? "켜짐" : "꺼짐")",
            "로컬 네트워크 권한: \(state.localNetwork.map { $0 ? "허용됨" : "꺼짐" } ?? "모름")",
            "이 Mac의 네트워크: \(state.network ?? "모름")",
            "덱을 찾는 방법: \(state.settings.address.map { "입력한 주소 \($0)" } ?? "자동")",
            "끊김 알림: \(state.settings.notify ? "켜짐" : "꺼짐")",
            "같은 Wi-Fi에서 찾은 덱: \(state.decks.map(\.name).joined(separator: ", "))",
            "덱 연결: \(link)",
        ]
        if let info = state.connection {
            lines.append("연결: \(info.address) · \(info.manual ? "입력한 주소" : "자동") · 규격 v\(info.protocolVersion) · 화면 \(info.screenWidth)×\(info.screenHeight)"
                + " · \(info.since.formatted(date: .numeric, time: .standard))부터" + (info.until.map { " \($0.formatted(date: .numeric, time: .standard))까지" } ?? "")
                + (info.rttMs.map { " · \($0)ms" } ?? ""))
        }
        lines.append("기록:")
        lines += state.events.map { "\($0.time.formatted(date: .omitted, time: .standard)) \($0.title) \($0.detail)" }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(lines.joined(separator: "\n"), forType: .string)
        copied = true
        Task {
            try? await Task.sleep(for: .seconds(2))
            copied = false
        }
    }
}

// MARK: -

private struct StatusPill: View {
    let on: Bool
    let text: String
    /// 꺼진 상태를 기다리는 중으로 그린다
    var waiting = true

    var body: some View {
        HStack(spacing: 5) {
            if on {
                Image(systemName: "checkmark").font(.caption2.weight(.bold))
            } else if waiting {
                ProgressView().controlSize(.mini)
            }
            Text(text)
        }
        .font(.caption.weight(.semibold))
        .padding(.horizontal, 8)
        .padding(.vertical, 3)
        .foregroundStyle(on ? .green : waiting ? .orange : .red)
        .background(Capsule().fill((on ? Color.green : waiting ? .orange : .red).opacity(0.14)))
        .contentTransition(.opacity)
        .animation(.tfFade, value: on)
    }
}

private extension LinkEvent.Kind {
    var color: Color {
        switch self {
        case .connected: .green
        case .searching: .orange
        case .dropped: .red
        case .note: .secondary
        }
    }
}
