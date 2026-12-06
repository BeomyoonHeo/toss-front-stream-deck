// swift-tools-version: 6.0
import PackageDescription

// 타깃 하나가 레이어 하나다. 의존 방향은 여기서만 정한다.
// system 레이어는 Apple 의 System 모듈과 이름이 겹쳐 MacSystem 이다.
let package = Package(
    name: "TFDeck",
    platforms: [.macOS(.v14)],
    targets: [
        .target(name: "Deck"),
        .target(name: "Transport"),
        .target(name: "Session", dependencies: ["Deck", "Transport"]),
        .target(name: "MacSystem", dependencies: ["Deck"]),
        .target(name: "Store", dependencies: ["Deck"]),
        // 설정 앱 ↔ 에이전트 (XPC)
        .target(name: "Control", dependencies: ["Deck"]),
        .executableTarget(
            name: "TFDeckAgent",
            dependencies: ["Deck", "Transport", "Session", "MacSystem", "Store", "Control"],
            // 권한 문구가 든 Info.plist 를 실행 파일 안에 넣는다
            linkerSettings: [.unsafeFlags(["-Xlinker", "-sectcreate", "-Xlinker", "__TEXT", "-Xlinker", "__info_plist", "-Xlinker", "Bundle/Agent-Info.plist"])]
        ),
        // 설정 앱. scripts/bundle.sh 가 에이전트와 함께 TFDeck.app 으로 묶는다.
        .executableTarget(name: "TFDeck", dependencies: ["Deck", "Control"]),

        .testTarget(name: "DeckTests", dependencies: ["Deck"]),
        .testTarget(name: "TransportTests", dependencies: ["Transport"]),
        .testTarget(name: "SessionTests", dependencies: ["Session", "Deck", "Transport"]),
        .testTarget(name: "MacSystemTests", dependencies: ["MacSystem", "Deck"]),
        .testTarget(name: "StoreTests", dependencies: ["Store", "Deck"]),
        .testTarget(name: "ControlTests", dependencies: ["Control", "Deck"]),
    ]
)
