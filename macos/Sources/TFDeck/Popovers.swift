import AppKit
import Deck
import SwiftUI
import UniformTypeIdentifiers

/// 키를 누르면 뜨는 창: 이름, 크기, 하는 일, 빼기
struct KeyPopover: View {
    @Environment(Editor.self) private var editor
    let id: String
    @State private var name = ""
    @State private var renamed = false

    var body: some View {
        if let (_, key) = editor.find(id) {
            let p = editor.profile
            let widget = WidgetInfo.of(key.action)
            VStack(alignment: .leading, spacing: 14) {
                HStack(spacing: 10) {
                    head(key, widget)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(key.action.defaultLabel).font(.headline)
                        Text("\(widget == nil ? "앱" : "위젯") · \(key.w)×\(key.h)").font(.caption).foregroundStyle(.secondary)
                    }
                }
                if key.action != .media && key.action != .system {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("덱에 보이는 이름").font(.caption).foregroundStyle(.secondary)
                        HStack {
                            TextField(key.action.defaultLabel, text: $name)
                                .textFieldStyle(.roundedBorder)
                                .onChange(of: name) { _, text in
                                    guard text != (editor.find(id)?.key.label ?? "") else { return }
                                    editor.rename(id, String(text.prefix(16)), first: !renamed)
                                    renamed = true
                                }
                                .onSubmit { editor.popover = nil }
                            if key.label != nil {
                                Button("원래대로") { name = "" }.buttonStyle(.borderless).font(.caption)
                            }
                        }
                    }
                }
                VStack(alignment: .leading, spacing: 6) {
                    Text("크기 (칸)").font(.caption).foregroundStyle(.secondary)
                    Stepper(value: Binding(get: { key.w }, set: { editor.resize(id, w: $0, h: key.h) }), in: 1...max(1, p.columns - key.x)) {
                        Text("가로 \(key.w)").monospacedDigit().rollingNumber(Double(key.w))
                    }
                    Stepper(value: Binding(get: { key.h }, set: { editor.resize(id, w: key.w, h: $0) }), in: 1...max(1, p.rows - key.y)) {
                        Text("세로 \(key.h)").monospacedDigit().rollingNumber(Double(key.h))
                    }
                }
                if key.action == .media {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("재생 버튼").font(.caption).foregroundStyle(.secondary)
                        Picker("재생 버튼", selection: Binding(get: { key.buttons ?? .large }, set: { editor.setButtons(id, $0) })) {
                            ForEach(MediaButtons.allCases, id: \.self) { Text($0.name).tag($0) }
                        }
                        .pickerStyle(.segmented)
                        .labelsHidden()
                        Text("버튼을 줄이면 곡 정보 창이 커져요.").font(.caption).foregroundStyle(.secondary)
                    }
                }
                VStack(alignment: .leading, spacing: 8) {
                    if case .app = key.action {
                        let shown = editor.name(of: key)
                        Text("누르면 \(shown)\(objectParticle(shown)) 열어요. 이미 열려 있으면 앞으로 가져와요.")
                        Button("다른 앱으로 바꾸기…") { chooseApp() }
                    } else if let widget {
                        Text(widget.does)
                    }
                }
                .font(.callout)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
                Divider()
                HStack {
                    Button("키 빼기", role: .destructive) { editor.remove(id) }
                    Spacer()
                    Text("Delete 키로도 뺄 수 있어요").font(.caption).foregroundStyle(.tertiary)
                }
            }
            .padding(16)
            .frame(width: 270)
            .onAppear { name = key.label ?? "" }
        }
    }

    @ViewBuilder
    private func head(_ key: Key, _ widget: WidgetInfo?) -> some View {
        if case .app(let path) = key.action {
            Image(nsImage: NSWorkspace.shared.icon(forFile: path)).resizable().frame(width: 34, height: 34)
        } else {
            Image(systemName: widget?.symbol ?? "square")
                .font(.system(size: 16))
                .frame(width: 34, height: 34)
                .background(.quaternary, in: RoundedRectangle(cornerRadius: 8))
        }
    }

    private func chooseApp() {
        let panel = NSOpenPanel()
        panel.directoryURL = URL(fileURLWithPath: "/Applications")
        panel.allowedContentTypes = [.application]
        panel.prompt = "바꾸기"
        editor.popover = nil
        if panel.runModal() == .OK, let url = panel.url {
            editor.replaceApp(id, with: url.path)
        }
    }
}

/// 빈칸을 누르면 뜨는 창: 그 칸에 넣을 위젯이나 앱을 고른다.
struct PickerPopover: View {
    @Environment(Editor.self) private var editor
    @Environment(AppLibrary.self) private var library
    let cell: Cell
    @State private var query = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("\(editor.page + 1)쪽 빈칸에 넣기").font(.headline)
            TextField("앱이나 위젯 찾기", text: $query)
                .textFieldStyle(.roundedBorder)
                .onSubmit { if let first = items.first { pick(first.item) } }
            List {
                let groups = Dictionary(grouping: items, by: \.group)
                ForEach(["위젯", "실행 중인 앱", "다른 앱"], id: \.self) { group in
                    if let rows = groups[group] {
                        Section(group) {
                            ForEach(rows) { row in
                                HStack(spacing: 8) {
                                    row.icon.frame(width: 20, height: 20)
                                    Text(row.name).lineLimit(1)
                                    Spacer()
                                }
                                .contentShape(Rectangle())
                                .onTapGesture { pick(row.item) }
                            }
                        }
                    }
                }
                if items.isEmpty { Text("맞는 것이 없어요").foregroundStyle(.secondary) }
            }
            .listStyle(.plain)
            .frame(height: 300)
        }
        .padding(14)
        .frame(width: 280)
    }

    private struct Row: Identifiable {
        let id: String
        let item: LibraryItem
        let name: String
        let group: String
        let icon: AnyView
    }

    private var items: [Row] {
        let q = query.trimmingCharacters(in: .whitespaces)
        let widgets = WidgetInfo.listed.filter { q.isEmpty || $0.action.defaultLabel.localizedCaseInsensitiveContains(q) }.map { w in
            Row(id: "w:" + w.id, item: .widget(w.action), name: w.action.defaultLabel, group: "위젯",
                icon: AnyView(Image(systemName: w.symbol).foregroundStyle(.secondary)))
        }
        let apps = library.matching(q).sorted { $0.running && !$1.running }.map { a in
            Row(id: a.path, item: .app(path: a.path), name: a.name, group: a.running ? "실행 중인 앱" : "다른 앱",
                icon: AnyView(Image(nsImage: NSWorkspace.shared.icon(forFile: a.path)).resizable()))
        }
        return widgets + apps
    }

    private func pick(_ item: LibraryItem) {
        editor.picker = nil
        editor.place(item, at: cell)
    }
}

/// 받침에 맞춘 '을/를'. 한글이 아니면 둘 다 쓴다.
func objectParticle(_ word: String) -> String {
    guard let last = word.unicodeScalars.last, (0xAC00...0xD7A3).contains(last.value) else { return "을(를)" }
    return (last.value - 0xAC00) % 28 == 0 ? "를" : "을"
}

private extension MediaButtons {
    var name: String {
        switch self {
        case .large: "크게"
        case .medium: "보통"
        case .small: "작게"
        }
    }
}
