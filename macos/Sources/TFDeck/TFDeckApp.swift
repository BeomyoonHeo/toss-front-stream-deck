import AppKit
import os
import ServiceManagement
import SwiftUI

let log = Logger(subsystem: "dev.tfdeck.mac", category: "app")

/// 설정 앱. 덱과의 연결은 늘 떠 있는 에이전트가 맡고, 이 앱은 켤 때만 뜬다.
@main
struct TFDeckApp: App {
    @NSApplicationDelegateAdaptor private var delegate: AppDelegate
    @State private var editor = Editor()
    @State private var background = Background()
    @State private var library = AppLibrary()

    init() {
        DeckFonts.register()
    }

    var body: some Scene {
        Window("TF Deck", id: "main") {
            MainView()
                .environment(editor)
                .environment(background)
                .environment(library)
                .task {
                    background.enableOnFirstLaunch()
                    editor.connect()
                    library.load()
                }
        }
        .defaultSize(width: 1180, height: 820)
        .commands {
            CommandGroup(replacing: .undoRedo) {
                Button("되돌리기") { editor.undo() }.keyboardShortcut("z").disabled(!editor.canUndo)
                Button("다시 하기") { editor.redo() }.keyboardShortcut("z", modifiers: [.command, .shift]).disabled(!editor.canRedo)
            }
        }
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    /// 창을 닫으면 끝낸다. 덱은 에이전트가 계속 맡는다.
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    func applicationDidFinishLaunching(_ notification: Notification) {
        // 개발용: TFDECK_SNAPSHOT=파일.png 로 띄우면 몇 초 뒤 창을 그림으로 남긴다 (화면 녹화 권한 없이 확인하려고)
        guard let path = ProcessInfo.processInfo.environment["TFDECK_SNAPSHOT"] else { return }
        let delay = Double(ProcessInfo.processInfo.environment["TFDECK_SNAPSHOT_AFTER"] ?? "") ?? 4
        DispatchQueue.main.asyncAfter(deadline: .now() + delay) {
            // 떠 있는 창(팝오버 포함)을 하나씩 남긴다: 파일.png, 파일-1.png, …
            for (i, window) in NSApp.windows.filter(\.isVisible).enumerated() {
                guard let view = window.contentView?.superview ?? window.contentView,
                      let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { continue }
                view.cacheDisplay(in: view.bounds, to: rep)
                let file = i == 0 ? path : path.replacingOccurrences(of: ".png", with: "-\(i).png")
                try? rep.representation(using: .png, properties: [:])?.write(to: URL(fileURLWithPath: file))
            }
        }
    }
}

private struct MainView: View {
    @Environment(Editor.self) private var editor
    @Environment(Background.self) private var background

    var body: some View {
        NavigationSplitView {
            LibraryView()
                .navigationSplitViewColumnWidth(min: 230, ideal: 260, max: 340)
        } detail: {
            content
                .inspector(isPresented: .constant(true)) {
                    InspectorView().inspectorColumnWidth(min: 260, ideal: 290, max: 360)
                }
        }
        .toolbar {
            ToolbarItemGroup(placement: .navigation) {
                Button { editor.undo() } label: { Image(systemName: "arrow.uturn.backward") }
                    .help("되돌리기 (⌘Z)").disabled(!editor.canUndo)
                Button { editor.redo() } label: { Image(systemName: "arrow.uturn.forward") }
                    .help("다시 하기 (⇧⌘Z)").disabled(!editor.canRedo)
            }
            ToolbarItemGroup(placement: .primaryAction) {
                StatusButton()
                BackgroundButton()
            }
        }
        .frame(minWidth: 980, minHeight: 680)
    }

    @ViewBuilder
    private var content: some View {
        if editor.state != nil {
            EditorCanvas()
        } else if let message = editor.unreachable {
            ContentUnavailableView {
                Label("덱 연결이 꺼져 있어요", systemImage: "bolt.horizontal.circle")
            } description: {
                Text("\(message). 덱 연결을 켜면 여기서 덱을 꾸밀 수 있어요.")
            } actions: {
                Button("덱 연결 켜기") {
                    background.enable()
                    editor.subscribe()
                }
                if background.state == .needsApproval {
                    Button("로그인 항목 열기") { SMAppService.openSystemSettingsLoginItems() }
                }
            }
        } else {
            ProgressView("백그라운드 프로그램에 연결하는 중이에요")
        }
    }
}

/// 덱의 키를 받는 백그라운드 에이전트 (로그인 항목)
@MainActor
@Observable
final class Background {
    enum State { case on, off, needsApproval }

    private let service = SMAppService.agent(plistName: "dev.tfdeck.mac.agent.plist")
    private(set) var state = State.off
    private(set) var error: String?

    init() { refresh() }

    /// 처음 열었을 때 한 번 켠다. 사용자가 끈 뒤에는 다시 켜지 않는다.
    func enableOnFirstLaunch() {
        let key = "backgroundEnabledOnce"
        guard !UserDefaults.standard.bool(forKey: key) else { return }
        UserDefaults.standard.set(true, forKey: key)
        // 한 번도 등록하지 않은 에이전트는 notRegistered 가 아니라 notFound 로 나온다
        if service.status != .enabled { enable() }
    }

    func enable() {
        error = nil
        do {
            try service.register()
        } catch {
            log.error("에이전트를 켜지 못함: \(String(describing: error), privacy: .public)")
            self.error = "켜지 못했어요: \(error.localizedDescription)"
        }
        refresh()
    }

    func disable() {
        error = nil
        do {
            try service.unregister()
        } catch {
            self.error = "끄지 못했어요: \(error.localizedDescription)"
        }
        refresh()
    }

    private func refresh() {
        state = switch service.status {
        case .enabled: .on
        case .requiresApproval: .needsApproval
        default: .off
        }
        log.notice("에이전트 상태: \(String(describing: self.service.status.rawValue), privacy: .public)")
    }
}
