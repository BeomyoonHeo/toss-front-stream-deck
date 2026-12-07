import AVFoundation
import AppKit
import Deck
import SwiftUI
import UniformTypeIdentifiers

/// 오른쪽: 꾸미기와 대기 화면
struct InspectorView: View {
    @Environment(Editor.self) private var editor

    var body: some View {
        @Bindable var editor = editor
        VStack(spacing: 0) {
            Picker("", selection: $editor.tab) {
                Text("꾸미기").tag(InspectorTab.look)
                Text("대기 화면").tag(InspectorTab.idle)
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .padding(12)
            ScrollView {
                // 탭을 바꾸면 두 칸이 겹쳐 흐려지도록 ZStack 에 둔다
                ZStack(alignment: .topLeading) {
                    switch editor.tab {
                    case .look: LookPane()
                    case .idle: IdlePane()
                    }
                }
                .animation(.tfFade, value: editor.tab)
                .padding(.horizontal, 14)
                .padding(.bottom, 16)
            }
        }
    }
}

private struct LookPane: View {
    @Environment(Editor.self) private var editor

    var body: some View {
        let p = editor.profile
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline) {
                Text("테마").font(.headline)
                Text("올리면 미리 보고, 누르면 적용").font(.caption).foregroundStyle(.secondary)
            }
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible(), spacing: 10)], spacing: 10) {
                ForEach(DeckTheme.all) { theme in
                    ThemeCard(theme: theme, on: theme.id == (p.theme ?? DeckTheme.all.first?.id))
                        .onTapGesture { editor.setTheme(theme.id) }
                        .onHover { inside in
                            if inside { editor.hoverTheme = theme.id } else if editor.hoverTheme == theme.id { editor.hoverTheme = nil }
                        }
                }
            }
            Divider().padding(.vertical, 6)
            Text("배치").font(.headline)
            Picker("", selection: Binding(get: { p.rotation }, set: { editor.setRotation($0) })) {
                Text("세로").tag(0)
                Text("왼쪽").tag(90)
                Text("오른쪽").tag(270)
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            Text(p.rotation == 90 ? "덱 위쪽이 왼쪽으로 가게 눕혀요." : p.rotation == 270 ? "덱 위쪽이 오른쪽으로 가게 눕혀요." : "덱을 세워서 써요.")
                .font(.caption)
                .foregroundStyle(.secondary)
            Stepper(value: Binding(get: { p.columns }, set: { editor.setGrid(columns: $0, rows: p.rows) }), in: editor.columnRange) {
                HStack { Text("가로 칸"); Spacer(); Text("\(p.columns)").monospacedDigit().rollingNumber(Double(p.columns)) }
            }
            Stepper(value: Binding(get: { p.rows }, set: { editor.setGrid(columns: p.columns, rows: $0) }), in: editor.rowRange) {
                HStack { Text("세로 칸"); Spacer(); Text("\(p.rows)").monospacedDigit().rollingNumber(Double(p.rows)) }
            }
            Text("칸을 줄여도 키는 지우지 않아요. 넘치는 키는 다음 쪽으로 옮겨요.")
                .font(.caption)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }
}

/// 테마 견본: 같은 키 네 개를 그 테마로 그린다.
private struct ThemeCard: View {
    let theme: DeckTheme
    let on: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private static let size = CGSize(width: 284, height: 210)
    private static let sample: [ShownKey] = [
        ShownKey(key: Key(id: "a", action: .volume, x: 0, y: 0), look: Appearance(tint: true, label: "볼륨", value: "45%", level: 0.45),
                 icon: .symbol("speaker.wave.2.fill"), index: 0),
        ShownKey(key: Key(id: "b", action: .mic, x: 1, y: 0), look: Appearance(tint: true, label: "마이크", on: true),
                 icon: .symbol("mic.fill"), index: 1),
        ShownKey(key: Key(id: "c", action: .app(path: "/Applications/Safari.app"), x: 0, y: 1), look: Appearance(label: "Safari"),
                 icon: .app(path: "/Applications/Safari.app"), index: 2),
        // 계기 모양을 보이려는 견본이라 동작은 상관없다
        ShownKey(key: Key(id: "d", action: .mic, x: 1, y: 1), look: Appearance(tint: true, label: "메모리", value: "78%", level: 0.78),
                 icon: .symbol("memorychip"), index: 3),
    ]

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            GeometryReader { box in
                let scale = box.size.width / Self.size.width
                DeckScreenView(theme: theme, columns: 2, rows: 2, keys: Self.sample)
                    .frame(width: Self.size.width, height: Self.size.height)
                    .scaleEffect(scale, anchor: .topLeading)
                    .allowsHitTesting(false)
            }
            .aspectRatio(Self.size.width / Self.size.height, contentMode: .fit)
            .clipShape(RoundedRectangle(cornerRadius: 6))
            .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(on ? Color.accentColor : Color.primary.opacity(0.12), lineWidth: on ? 2.5 : 1)
                .animation(.tfFade, value: on))
            HStack(spacing: 3) {
                if on {
                    Image(systemName: "checkmark").font(.caption2.weight(.bold)).foregroundStyle(Color.accentColor)
                        .transition(.tfPop(scale: 0.5, reduceMotion: reduceMotion))
                }
                Text(theme.name).font(.caption).lineLimit(1)
            }
            .animation(reduceMotion ? .tfFade : .tfAppear, value: on)
        }
        .contentShape(Rectangle())
    }
}

private struct IdlePane: View {
    @Environment(Editor.self) private var editor
    @State private var targeted = false
    /// 막대를 끄는 동안의 칸. 놓을 때 한 번만 바꾼다.
    @State private var dragging: Int?

    var body: some View {
        let idle = editor.profile.idle
        let after = dragging.map { IdleTimes.stops[$0] } ?? idle?.afterS ?? 300
        VStack(alignment: .leading, spacing: 12) {
            Toggle(isOn: Binding(get: { editor.idleOn }, set: { editor.setIdleOn($0) })) {
                VStack(alignment: .leading, spacing: 2) {
                    Text("대기 화면").font(.headline)
                    Text("덱을 만지지 않으면 사진이나 동영상으로 바꿔요").font(.caption).foregroundStyle(.secondary)
                }
            }
            .toggleStyle(.switch)
            Group {
                VStack(alignment: .leading, spacing: 6) {
                    HStack {
                        Text("대기 시간 · 마지막으로 만진 뒤부터").foregroundStyle(.secondary)
                        Spacer()
                        Text(IdleTimes.label(after)).fontWeight(.semibold).monospacedDigit()
                    }
                    .font(.caption)
                    Picker("", selection: Binding(get: { after }, set: { editor.setIdleAfter($0) })) {
                        ForEach(IdleTimes.presets, id: \.self) { Text(IdleTimes.label($0)).tag($0) }
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                    // step 을 주면 칸마다 눈금이 그려져서, 눈금 없는 막대로 두고 값을 칸에 맞춰 끊는다
                    Slider(value: Binding(get: { Double(dragging ?? IdleTimes.stop(after)) }, set: {
                        let stop = Int($0.rounded())
                        if dragging != nil { dragging = stop } else { editor.setIdleAfter(IdleTimes.stops[stop]) }
                    }), in: 0...Double(IdleTimes.stops.count - 1)) {
                        Text("대기 시간")
                    } minimumValueLabel: {
                        Text(IdleTimes.label(IdleTimes.stops[0]))
                    } maximumValueLabel: {
                        Text(IdleTimes.label(IdleTimes.stops[IdleTimes.stops.count - 1]))
                    } onEditingChanged: { editing in
                        if editing {
                            dragging = IdleTimes.stop(after)
                        } else if let stop = dragging {
                            dragging = nil
                            editor.setIdleAfter(IdleTimes.stops[stop])
                        }
                    }
                    .labelsHidden()
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .padding(.top, 4)
                }
                VStack(alignment: .leading, spacing: 6) {
                    Text("보여 줄 것").font(.caption).foregroundStyle(.secondary)
                    media(idle?.file)
                }
                VStack(alignment: .leading, spacing: 5) {
                    ForEach([
                        "덱을 한 번 누르면 원래 화면으로 돌아와요. 이때 누른 키는 동작하지 않아요.",
                        "화면을 꽉 채우고, 넘치는 가장자리는 잘라요.",
                        "동영상과 GIF는 소리 없이 반복해요. 덱에 맞게 바꾼 파일이 64MB를 넘으면 쓸 수 없어요.",
                        "아무것도 고르지 않으면 화면을 검게 둬요.",
                    ], id: \.self) { Text($0) }
                }
                .font(.caption)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            }
            .disabled(!editor.idleOn)
            .opacity(editor.idleOn ? 1 : 0.45)
            .animation(.tfFade, value: editor.idleOn)
        }
    }

    @ViewBuilder
    private func media(_ file: IdleFile?) -> some View {
        let busy = editor.state?.preparingIdle == true
        Group {
            if busy {
                HStack(spacing: 10) {
                    ProgressView().controlSize(.small)
                    Text("덱에 맞게 바꾸는 중이에요").font(.callout)
                }
                .frame(maxWidth: .infinity, minHeight: 120)
            } else if let file {
                HStack(spacing: 12) {
                    Thumbnail(path: editor.state?.idlePath, kind: file.kind, landscape: editor.landscape)
                    VStack(alignment: .leading, spacing: 4) {
                        Text(file.kind == .video ? "동영상" : "사진").font(.callout.weight(.semibold))
                        Text(ByteCountFormatter.string(fromByteCount: Int64(file.size), countStyle: .file)).font(.caption).foregroundStyle(.secondary)
                        HStack {
                            Button("바꾸기…") { choose() }
                            Button("빼기", role: .destructive) { editor.setIdleFile(nil) }
                        }
                        .controlSize(.small)
                        .padding(.top, 4)
                    }
                    Spacer(minLength: 0)
                }
                .padding(10)
            } else {
                VStack(spacing: 8) {
                    Image(systemName: "photo.on.rectangle").font(.system(size: 26)).foregroundStyle(.secondary)
                    Text("사진, GIF, 동영상을\n여기로 끌어 놓으세요").font(.callout).multilineTextAlignment(.center).foregroundStyle(.secondary)
                    Button("파일 고르기…") { choose() }
                }
                .frame(maxWidth: .infinity, minHeight: 150)
            }
        }
        .background(RoundedRectangle(cornerRadius: 10).fill(targeted ? Color.accentColor.opacity(0.12) : Color.primary.opacity(0.04)))
        .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(targeted ? Color.accentColor : Color.primary.opacity(0.15),
                                                               style: StrokeStyle(lineWidth: 1.5, dash: file == nil ? [5, 4] : [])))
        .animation(.tfFade, value: targeted)
        .onDrop(of: [.fileURL], isTargeted: $targeted) { providers in
            guard let provider = providers.first else { return false }
            _ = provider.loadObject(ofClass: URL.self) { url, _ in
                guard let url else { return }
                Task { @MainActor in editor.setIdleFile(url) }
            }
            return true
        }
    }

    private func choose() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.image, .movie]
        panel.prompt = "고르기"
        if panel.runModal() == .OK, let url = panel.url { editor.setIdleFile(url) }
    }
}

private struct Thumbnail: View {
    let path: String?
    let kind: IdleKind
    let landscape: Bool
    @State private var image: NSImage?

    var body: some View {
        ZStack {
            Color.black
            if let image { Image(nsImage: image).resizable().scaledToFill() }
        }
        .animation(.tfFade, value: image)
        .frame(width: landscape ? 120 : 76, height: landscape ? 75 : 122)
        .clipShape(RoundedRectangle(cornerRadius: 6))
        .task(id: path) { image = await load() }
    }

    private func load() async -> NSImage? {
        guard let path else { return nil }
        if kind == .image { return NSImage(contentsOfFile: path) }
        let generator = AVAssetImageGeneratorBox(url: URL(fileURLWithPath: path))
        return await generator.first()
    }
}

/// 동영상의 첫 장면
private struct AVAssetImageGeneratorBox: Sendable {
    let url: URL

    func first() async -> NSImage? {
        let generator = AVAssetImageGenerator(asset: AVURLAsset(url: url))
        generator.appliesPreferredTrackTransform = true
        guard let (image, _) = try? await generator.image(at: .zero) else { return nil }
        return NSImage(cgImage: image, size: .zero)
    }
}
