import AppKit
import Control
import ServiceManagement
import SwiftUI

/// 처음 설정 안내. 처음 열었는데 페어링한 덱이 없을 때 메인 창 위에 띄운다. 도움말 메뉴에서 다시 열 수 있다.
struct OnboardingSheet: View {
    @Environment(Editor.self) private var editor
    @Environment(Background.self) private var background
    @Environment(Guide.self) private var guide
    @AppStorage("onboarded") private var onboarded = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    /// 개발용: TFDECK_SNAPSHOT_OPEN=onboarding-<0…4> 이면 그 단계부터 보인다
    @State private var step = Int(ProcessInfo.processInfo.environment["TFDECK_SNAPSHOT_OPEN"]?.split(separator: "-").last ?? "") ?? 0

    private static let steps = ["소개", "덱 준비", "Mac 준비", "연결", "다루는 법"]

    var body: some View {
        VStack(spacing: 0) {
            stepsBar.padding(.vertical, 14)
            Divider()
            Group {
                switch step {
                case 0: intro
                case 1: deckReady
                case 2: macReady
                case 3: connect
                default: gestures
                }
            }
            .padding(.horizontal, 36)
            .padding(.vertical, 26)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .modifier(SlideIn(value: step, distance: 24))
            Divider()
            HStack {
                if step < Self.steps.count - 1 { Button("건너뛰기") { finish() }.buttonStyle(.borderless) }
                Spacer()
                if step > 0 { Button("이전") { step -= 1 } }
                if step == 3, !connected {
                    Button("나중에 연결하기") { step += 1 }
                } else {
                    Button(step == Self.steps.count - 1 ? "덱 꾸미기 시작" : step == 1 ? "준비됐어요" : "다음") {
                        if step == Self.steps.count - 1 { finish() } else { step += 1 }
                    }
                    .keyboardShortcut(.defaultAction)
                }
            }
            .padding(16)
        }
        .frame(width: 800, height: 620)
        .guideLinks()
    }

    private var connected: Bool {
        if case .connected = editor.state?.link { true } else { false }
    }

    private func finish() {
        onboarded = true
        guide.onboarding = false
    }

    private var stepsBar: some View {
        HStack(spacing: 10) {
            ForEach(Array(Self.steps.enumerated()), id: \.offset) { i, title in
                if i > 0 { Rectangle().fill(.quaternary).frame(width: 22, height: 1) }
                HStack(spacing: 6) {
                    ZStack {
                        Circle().fill(i <= step ? Color.accentColor : Color.secondary.opacity(0.25)).frame(width: 20, height: 20)
                        if i < step {
                            Image(systemName: "checkmark").font(.caption2.weight(.bold)).foregroundStyle(.white)
                        } else {
                            Text("\(i + 1)").font(.caption.weight(.semibold)).foregroundStyle(i == step ? .white : .secondary)
                        }
                    }
                    Text(title).font(.callout.weight(i == step ? .semibold : .regular)).foregroundStyle(i == step ? .primary : .secondary)
                }
            }
        }
        .animation(.tfFade, value: step)
    }

    // MARK: 1 소개

    private var intro: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack(alignment: .center, spacing: 26) {
                TossFrontFigure(screen: .keys, width: 112)
                VStack(spacing: 6) {
                    Image(systemName: "wifi").font(.system(size: 22)).foregroundStyle(Color.accentColor)
                    Text("같은 Wi-Fi").font(.caption).foregroundStyle(.secondary)
                }
                Image(systemName: "laptopcomputer").font(.system(size: 92, weight: .thin)).foregroundStyle(.secondary)
            }
            .frame(maxWidth: .infinity)
            Text("토스 프론트를 Mac의 스트림덱으로 써요").font(.title.weight(.bold))
            lead("덱 화면의 키를 누르면 이 Mac에서 앱을 열고, 소리를 줄이고, 마이크를 꺼요. 덱은 Mac의 볼륨·CPU·재생 중인 곡을 실시간으로 보여 줘요.")
            HStack(alignment: .top, spacing: 12) {
                feature("wifi", "선 없이 Wi-Fi로", "덱과 Mac이 같은 Wi-Fi에 있으면 저절로 이어져요.")
                feature("moon.fill", "창을 닫아도 동작", "로그인하면 백그라운드에서 덱의 키를 받아요.")
                feature("bolt.fill", "바꾸면 바로 덱에", "저장 버튼 없이 고친 즉시 덱 화면이 바뀌어요.")
            }
            .fixedSize(horizontal: false, vertical: true)
        }
    }

    private func feature(_ icon: String, _ title: String, _ text: String) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Image(systemName: icon).font(.title3).foregroundStyle(Color.accentColor)
            Text(title).font(.headline)
            Text(text).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
        .padding(14)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(RoundedRectangle(cornerRadius: 10).fill(.quaternary.opacity(0.6)))
    }

    // MARK: 2 덱 준비

    private var deckReady: some View {
        HStack(alignment: .top, spacing: 30) {
            VStack(alignment: .leading, spacing: 16) {
                Text("덱이 준비됐는지 확인해 주세요").font(.title.weight(.bold))
                lead("토스 프론트에 덱 앱이 떠 있어야 이 Mac에서 찾을 수 있어요.")
                check(1, "토스 프론트에 LineageOS와 덱 앱을 설치했어요",
                      "아직이면 Windows PC나 Mac에서 설치 도구로 먼저 설치해요. [설치 안내 열기](\(Guide.installURL.absoluteString))",
                      warning: "설치하면 결제 기능과 기기의 앱·데이터가 지워져요. 설치 도구로 백업부터 받으세요.")
                check(2, "덱 화면에 ‘컴퓨터를 기다리고 있어요’가 보여요", "오른쪽 그림과 같은 화면이에요. 다른 화면이면 덱을 껐다 켜 보세요.")
                check(3, "덱이 이 Mac과 같은 Wi-Fi에 있어요", "덱의 Wi-Fi를 바꾸려면 화면 **왼쪽 가장자리의 손잡이**를 눌러 메뉴 → **Wi-Fi**로 가요.")
            }
            TossFrontFigure(screen: .waiting, width: 170)
        }
    }

    private func check(_ n: Int, _ title: String, _ text: String, warning: String? = nil) -> some View {
        HStack(alignment: .top, spacing: 12) {
            Text("\(n)").font(.callout.weight(.bold)).frame(width: 24, height: 24).background(Circle().fill(.quaternary))
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.headline)
                Text(rich(text)).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                if let warning {
                    Label(warning, systemImage: "exclamationmark.triangle.fill").font(.callout).foregroundStyle(.orange)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
        }
    }

    // MARK: 3 Mac 준비

    private var macReady: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Mac에서 두 가지를 허용해 주세요").font(.title.weight(.bold))
            lead("덱은 이 창이 아니라 백그라운드 프로그램과 이어져요. 그래서 창을 닫아도 키가 동작해요.")
            permission("moon.fill", "로그인할 때 덱 연결 켜기",
                       "백그라운드 프로그램을 로그인 항목에 넣어요. macOS가 ‘로그인 항목 추가됨’ 알림을 띄워요. 나중에 설정(⌘,) → 일반에서 끌 수 있어요.") {
                switch background.state {
                case .on: Pill(ok: true, text: "켜짐")
                case .off: Button("켜기") { background.enable(); editor.subscribe() }
                case .needsApproval: Button("로그인 항목 열기") { SMAppService.openSystemSettingsLoginItems() }
                }
            }
            permission("network", "로컬 네트워크",
                       "같은 Wi-Fi에 있는 덱을 찾는 데 필요해요. ‘TFDeckAgent’에서 로컬 네트워크의 기기를 찾고 연결하도록 허용할지 묻는 창이 뜨면 **허용**을 눌러 주세요.") {
                switch editor.state?.localNetwork {
                case true?: Pill(ok: true, text: "허용됨")
                case false?:
                    Button("시스템 설정 열기") {
                        NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_LocalNetwork")!)
                    }
                case nil: Pill(ok: nil, text: "기다리는 중")
                }
            }
            if background.state == .on, editor.state?.localNetwork == true {
                Label("준비가 끝났어요. 다음으로 넘어가세요.", systemImage: "checkmark.circle.fill").foregroundStyle(.green)
                    .transition(.tfPop(offset: CGSize(width: 0, height: 6), reduceMotion: reduceMotion))
            } else if editor.state?.localNetwork == false {
                Text("로컬 네트워크가 막혀 있어요. 시스템 설정 → 개인정보 보호 및 보안 → 로컬 네트워크에서 TFDeckAgent를 켜 주세요.")
                    .font(.callout).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    private func permission(_ icon: String, _ title: String, _ text: String, @ViewBuilder action: () -> some View) -> some View {
        HStack(alignment: .center, spacing: 14) {
            Image(systemName: icon).font(.title2).frame(width: 40, height: 40).background(RoundedRectangle(cornerRadius: 9).fill(.quaternary))
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.headline)
                Text(rich(text)).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 12)
            action()
        }
        .padding(14)
        .background(RoundedRectangle(cornerRadius: 10).fill(.quaternary.opacity(0.5)))
    }

    // MARK: 4 연결

    private var connect: some View {
        HStack(alignment: .top, spacing: 30) {
            VStack(alignment: .leading, spacing: 12) {
                if editor.state?.pairing != nil {
                    PairPicker()
                } else {
                    switch editor.state?.link {
                    case .connected(let deck):
                        Image(systemName: "checkmark.circle.fill").font(.system(size: 44)).foregroundStyle(.green)
                            .arrive(scale: 0.6)
                        Text("\(deck)에 연결됐어요").font(.title.weight(.bold))
                        lead("이제부터 이 창에서 바꾼 것은 바로 덱에 보여요. 오가는 메시지는 암호화돼 다른 기기가 엿보거나 끼어들 수 없어요.")
                    case .searching(let deck):
                        Text("덱을 찾고 있어요").font(.title.weight(.bold))
                        lead("\(deck)이 켜져 있고 이 Mac과 같은 Wi-Fi에 있으면 저절로 다시 연결돼요. 다른 덱을 쓰려면 아래에서 골라요.")
                        PairPicker()
                    default:
                        Text("연결할 덱을 골라 주세요").font(.title.weight(.bold))
                        lead("같은 Wi-Fi에서 찾은 덱이에요. 덱과 Mac에 같은 6자리 숫자가 나오면 Mac에서 **같아요**, 덱에서 **연결**을 눌러요.")
                        PairPicker()
                    }
                }
                if !connected, editor.state?.pairing == nil {
                    Text(rich("덱이 보이지 않나요? [덱이 목록에 안 보일 때](help:p-notfound) · [주소로 연결](help:manual)"))
                        .font(.callout).padding(.top, 10)
                }
            }
            .frame(maxWidth: .infinity, alignment: .topLeading)
            TossFrontFigure(screen: connected ? .keys : .waiting, width: 170)
        }
    }

    // MARK: 5 다루는 법

    private var gestures: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("덱에서는 이렇게 다뤄요").font(.title.weight(.bold))
            lead("키 배치는 이 창에서 바꾸는 게 편하지만, 덱에서도 바로 옮길 수 있어요.")
            Grid(horizontalSpacing: 12, verticalSpacing: 12) {
                GridRow {
                    gesture("hand.tap", "누르기", "키를 누르면 Mac에서 동작해요. 볼륨 위젯은 누르면 옆에 조절 창이 떠요.")
                    gesture("arrow.left.and.right", "옆으로 밀기", "쪽이 여러 개면 밀어서 넘겨요. 맨 윗줄 오른쪽 점이 지금 쪽이에요.")
                }
                GridRow {
                    gesture("hand.point.up.left", "길게 누르기", "편집 모드가 돼요. 끌어서 옮기고, 모서리로 크기를 바꾸고, **완료**를 눌러요.")
                    gesture("sidebar.left", "왼쪽 손잡이", "메뉴가 열려요. Wi-Fi와 기기 설정으로 갈 수 있고, 이 덱의 주소도 나와요.")
                }
            }
            .fixedSize(horizontal: false, vertical: true)
            Label("대기 화면이 떠 있을 때 처음 누르면 덱 화면으로만 돌아오고 키는 눌리지 않아요. 더 자세한 내용은 도움말(⌘?)에 있어요.", systemImage: "info.circle")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
    }

    private func gesture(_ icon: String, _ title: String, _ text: String) -> some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: icon).font(.system(size: 26)).frame(width: 52, height: 52).background(RoundedRectangle(cornerRadius: 10).fill(.quaternary))
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.headline)
                Text(rich(text)).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(RoundedRectangle(cornerRadius: 10).fill(.quaternary.opacity(0.5)))
    }

    private func lead(_ text: String) -> some View {
        Text(rich(text)).font(.title3).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
    }
}

/// 작은 상태 표시. ok 가 nil 이면 기다리는 중
private struct Pill: View {
    let ok: Bool?
    let text: String
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let tint: Color = ok == true ? .green : ok == false ? .red : .orange
        HStack(spacing: 5) {
            if ok == true { Image(systemName: "checkmark").font(.caption2.weight(.bold)) } else if ok == nil { ProgressView().controlSize(.mini) }
            Text(text)
        }
        .font(.caption.weight(.semibold))
        .padding(.horizontal, 9)
        .padding(.vertical, 4)
        .foregroundStyle(tint)
        .background(Capsule().fill(tint.opacity(0.14)))
        .transition(.tfPop(scale: 0.8, reduceMotion: reduceMotion))
    }
}
