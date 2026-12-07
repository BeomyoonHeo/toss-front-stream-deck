import AppKit
import Deck
import SwiftUI

/// 이 Mac 의 앱 하나
struct AppEntry: Identifiable, Hashable {
    let path: String
    let name: String
    var running: Bool
    var id: String { path }
}

/// 덱에 넣을 수 있는 앱 목록. 앱 폴더를 훑고, 실행 중인 앱을 앞에 둔다.
@MainActor
@Observable
final class AppLibrary {
    private(set) var apps: [AppEntry] = []

    func load() {
        Task {
            let found = await Task.detached { Self.scan() }.value
            apps = found
            markRunning()
        }
        NotificationCenter.default.addObserver(forName: NSApplication.didBecomeActiveNotification, object: nil, queue: .main) { _ in
            Task { @MainActor in self.markRunning() }
        }
    }

    private func markRunning() {
        let running = Set(NSWorkspace.shared.runningApplications.filter { $0.activationPolicy == .regular }.compactMap { $0.bundleURL?.path })
        for i in apps.indices { apps[i].running = running.contains(apps[i].path) }
    }

    func matching(_ query: String) -> [AppEntry] {
        let q = query.trimmingCharacters(in: .whitespaces)
        return q.isEmpty ? apps : apps.filter { $0.name.localizedCaseInsensitiveContains(q) }
    }

    private nonisolated static func scan() -> [AppEntry] {
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        let folders = ["/Applications", "/Applications/Utilities", "/System/Applications", "/System/Applications/Utilities", home + "/Applications"]
        var seen = Set<String>()
        var result: [AppEntry] = []
        for folder in folders {
            for name in (try? FileManager.default.contentsOfDirectory(atPath: folder)) ?? [] where name.hasSuffix(".app") {
                let path = folder + "/" + name
                guard seen.insert(path).inserted, Bundle(path: path)?.bundleIdentifier != "dev.tfdeck.mac" else { continue }
                let shown = FileManager.default.displayName(atPath: path).replacing(#/\.app$/#, with: "")
                result.append(AppEntry(path: path, name: shown, running: false))
            }
        }
        return result.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }
}

/// 왼쪽 목록: 앱과 위젯. 끌어서 덱에 놓거나, 두 번 눌러 첫 빈칸에 넣는다.
struct LibraryView: View {
    @Environment(Editor.self) private var editor
    @Environment(AppLibrary.self) private var library
    @State private var tab = 0
    @State private var query = ""

    var body: some View {
        VStack(spacing: 0) {
            Picker("", selection: $tab) {
                Text("앱").tag(0)
                Text("위젯").tag(1)
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .padding(.horizontal, 12)
            .padding(.top, 8)
            TextField(tab == 0 ? "앱 찾기" : "위젯 찾기", text: $query)
                .textFieldStyle(.roundedBorder)
                .padding(12)
            List {
                if tab == 0 { apps } else { widgets }
            }
            .listStyle(.sidebar)
            Text(tab == 0 ? "Finder나 Dock에서 앱을 끌어와도 돼요" : "두 번 누르면 첫 빈칸에 바로 들어가요")
                .font(.caption)
                .foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(12)
        }
    }

    @ViewBuilder
    private var apps: some View {
        let onDeck = Set(editor.keys.compactMap { if case .app(let path) = $0.action { path } else { nil } })
        let found = library.matching(query)
        let running = found.filter(\.running)
        if !running.isEmpty && query.isEmpty {
            Section("실행 중") {
                ForEach(running) { AppRow(app: $0, onDeck: onDeck.contains($0.path)) }
            }
        }
        Section(query.isEmpty ? "모든 앱" : "찾은 앱") {
            if found.isEmpty {
                Text("\"\(query)\"에 맞는 앱이 없어요").foregroundStyle(.secondary)
            }
            ForEach(found) { AppRow(app: $0, onDeck: onDeck.contains($0.path)) }
        }
    }

    @ViewBuilder
    private var widgets: some View {
        let q = query.trimmingCharacters(in: .whitespaces)
        Section("Mac 상태와 조작") {
            ForEach(WidgetInfo.listed.filter { q.isEmpty || $0.action.defaultLabel.localizedCaseInsensitiveContains(q) }) { widget in
                WidgetRow(widget: widget, onDeck: editor.keys.contains { $0.action == widget.action })
            }
        }
        Section {
            Text("놓은 뒤에 키를 누르고 오른쪽 아래 손잡이를 끌면 크기가 바뀌어요. 겹치는 키는 옆으로 비켜요.")
                .font(.caption)
                .foregroundStyle(.secondary)
        }
    }
}

private struct AppRow: View {
    @Environment(Editor.self) private var editor
    let app: AppEntry
    let onDeck: Bool
    @State private var hovering = false

    var body: some View {
        HStack(spacing: 8) {
            Image(nsImage: NSWorkspace.shared.icon(forFile: app.path)).resizable().frame(width: 22, height: 22)
            Text(app.name).lineLimit(1)
            Spacer(minLength: 4)
            if hovering {
                AddButton { editor.quickAdd(.app(path: app.path)) }
            } else if onDeck {
                Text("덱에 있음").font(.caption).foregroundStyle(.secondary)
            }
        }
        .animation(.tfFade, value: hovering)
        .libraryItem(.app(path: app.path), editor: editor)
        .onHover { hovering = $0 }
    }
}

private struct WidgetRow: View {
    @Environment(Editor.self) private var editor
    let widget: WidgetInfo
    let onDeck: Bool
    @State private var hovering = false

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: widget.symbol)
                .frame(width: 22, height: 22)
                .background(.quaternary, in: RoundedRectangle(cornerRadius: 5))
            VStack(alignment: .leading, spacing: 1) {
                HStack(spacing: 4) {
                    Text(widget.action.defaultLabel)
                    let size = WidgetInfo.size(widget.action)
                    if size != (1, 1) { Text("\(size.w)×\(size.h)").font(.caption2).foregroundStyle(.secondary) }
                }
                Text(widget.short).font(.caption).foregroundStyle(.secondary).lineLimit(2)
            }
            Spacer(minLength: 4)
            if hovering {
                AddButton { editor.quickAdd(.widget(widget.action)) }
            } else if onDeck && widget.single {
                Text("덱에 있음").font(.caption).foregroundStyle(.secondary)
            }
        }
        .animation(.tfFade, value: hovering)
        .libraryItem(.widget(widget.action), editor: editor)
        .onHover { hovering = $0 }
    }
}

private struct AddButton: View {
    let action: () -> Void

    var body: some View {
        Button(action: action) { Image(systemName: "plus.circle.fill") }
            .buttonStyle(.borderless)
            .help("첫 빈칸에 넣기")
    }
}

private extension View {
    /// 끌어서 덱에 놓고, 두 번 눌러 첫 빈칸에 넣는다.
    func libraryItem(_ item: LibraryItem, editor: Editor) -> some View {
        contentShape(Rectangle())
            .onTapGesture(count: 2) { editor.quickAdd(item) }
            .onDrag {
                // 끄는 동안 덱에 자리를 미리 보이려고 무엇을 끄는지 적어 둔다
                editor.libraryDrag = item
                return NSItemProvider(object: "tfdeck-library" as NSString)
            }
    }
}
