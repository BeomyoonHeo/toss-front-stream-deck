import SwiftUI

// 움직임 값. 덱 앱(kiosk/…/ui/Motion.kt)과 같은 값을 쓰고, 이 밖의 곡선은 쓰지 않는다.
// 손쉬운 사용의 '동작 줄이기'를 켜면 움직이거나 커지는 것은 흐려지기만 하거나 바로 바뀐다.

extension Animation {
    /// 누를 때: 바로 내려간다
    static var tfPress: Animation { .easeOut(duration: 0.07) }
    /// 뗄 때: 살짝 튀며 올라온다
    static var tfRelease: Animation { .spring(response: 0.30, dampingFraction: 0.60) }
    /// 떠오르는 것(창, 표시, 고른 테두리): 빠르게 시작해 부드럽게 멈추고 끝에 아주 조금 넘친다
    static var tfAppear: Animation { .spring(response: 0.32, dampingFraction: 0.82) }
    /// 바꿔 보이기, 색이 바뀔 때
    static var tfFade: Animation { .easeOut(duration: 0.18) }
    /// 막대, 숫자, 진행
    static var tfValue: Animation { .easeOut(duration: 0.32) }
    /// 쪽·단계 넘기기, 키가 새 자리로 갈 때
    static var tfSlide: Animation { .spring(response: 0.28, dampingFraction: 0.90) }
    /// 사라지는 것
    static var tfLeave: Animation { .easeIn(duration: 0.14) }
}

// 전환에 곡선을 붙여 두어, 상태를 애니메이션 없이 바꿔도 나타나고 사라질 때 움직인다.
extension AnyTransition {
    /// 나타나는 것은 [Arrive] 가 맡고, 사라질 때만 빨리 흐려진다
    static var tfLeave: AnyTransition { .asymmetric(insertion: .identity, removal: .opacity.animation(.tfLeave)) }

    /// 상태가 바뀌어 새로 생긴 것이 [scale] 크기로, [offset] 만큼 떨어져 흐리게 시작해 떠오르고, 사라질 때는 빨리 흐려진다.
    /// [Arrive] 와 달리 화면을 처음 그릴 때는 움직이지 않는다. 동작 줄이기를 켜면 흐려지기만 한다.
    static func tfPop(scale: CGFloat = 1, offset: CGSize = .zero, reduceMotion: Bool) -> AnyTransition {
        .asymmetric(
            insertion: reduceMotion ? .opacity.animation(.tfFade)
                : .scale(scale: scale).combined(with: .offset(offset)).combined(with: .opacity).animation(.tfAppear),
            removal: .opacity.animation(.tfLeave)
        )
    }
}

/// 처음 그릴 때 [scale] 크기로, [offset] 만큼 떨어져 흐리게 시작해 제자리로 온다. 방금 놓은 키나 고른 테두리처럼
/// 새로 생긴 것에 쓴다. [active] 가 아니면 그대로 그린다. 동작 줄이기를 켜면 흐려졌다 보이기만 한다.
struct Arrive: ViewModifier {
    let scale: CGFloat
    let offset: CGSize
    let animation: Animation
    @State private var waiting: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    init(active: Bool, scale: CGFloat, offset: CGSize, animation: Animation) {
        self.scale = scale
        self.offset = offset
        self.animation = animation
        _waiting = State(initialValue: active)
    }

    func body(content: Content) -> some View {
        let moving = waiting && !reduceMotion
        content
            .scaleEffect(moving ? scale : 1)
            .offset(moving ? offset : .zero)
            .opacity(waiting ? 0 : 1)
            .onAppear {
                guard waiting else { return }
                withAnimation(reduceMotion ? .tfFade : animation) { waiting = false }
            }
    }
}

/// [value] 가 바뀌면 새 내용이 그쪽에서 [distance] 만큼 미끄러져 들어온다. 커지면 오른쪽에서, 작아지면 왼쪽에서 온다.
/// 앞 내용은 바로 사라진다. 동작 줄이기를 켜면 바로 바뀐다.
struct SlideIn<Value: Comparable & Hashable>: ViewModifier {
    let value: Value
    let distance: CGFloat
    /// 1 이면 오른쪽 [distance] 에서, -1 이면 왼쪽에서 출발한다
    @State private var shift: CGFloat = 0
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func body(content: Content) -> some View {
        content
            .id(value)
            .offset(x: shift * distance)
            .opacity(1 - min(abs(shift), 1) * 0.7)
            .onChange(of: value) { old, new in
                guard !reduceMotion, old != new else { return }
                shift = new > old ? 1 : -1
                // 출발 자리를 한 번 그린 뒤에 움직여야 한다
                Task { withAnimation(.tfSlide) { shift = 0 } }
            }
    }
}

/// 숫자가 바뀌면 자리마다 굴러 넘어간다. 커지면 위로, 작아지면 아래로. 동작 줄이기를 켜면 바로 바뀐다.
struct RollingNumber: ViewModifier {
    let value: Double
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    func body(content: Content) -> some View {
        content
            .contentTransition(.numericText(value: value))
            .animation(reduceMotion ? nil : .tfValue, value: value)
    }
}

extension View {
    func arrive(_ active: Bool = true, scale: CGFloat = 1, offset: CGSize = .zero, animation: Animation = .tfAppear) -> some View {
        modifier(Arrive(active: active, scale: scale, offset: offset, animation: animation))
    }

    func rollingNumber(_ value: Double) -> some View {
        modifier(RollingNumber(value: value))
    }
}
