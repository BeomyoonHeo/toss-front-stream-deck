import Foundation
import os
import Security

/// 에이전트가 내놓는 쪽. 요청 하나에 답 하나다.
@objc public protocol AgentControlXPC {
    func request(_ data: Data, reply: @escaping @Sendable (Data) -> Void)
}

/// 설정 앱이 내놓는 쪽. 에이전트가 상태를 밀어 넣는다.
@objc public protocol AppControlXPC {
    func stateChanged(_ data: Data)
}

/// 이 프로세스와 같은 팀 인증서로 서명된 [identifier] 만 받는 조건. 서명되지 않은 개발 빌드면 nil 이다.
public func sameTeamRequirement(identifier: String) -> String? {
    var code: SecCode?
    var staticCode: SecStaticCode?
    var info: CFDictionary?
    guard SecCodeCopySelf([], &code) == errSecSuccess, let code,
          SecCodeCopyStaticCode(code, [], &staticCode) == errSecSuccess, let staticCode,
          SecCodeCopySigningInformation(staticCode, SecCSFlags(rawValue: kSecCSSigningInformation), &info) == errSecSuccess,
          let team = (info as? [String: Any])?[kSecCodeInfoTeamIdentifier as String] as? String
    else { return nil }
    return #"anchor apple generic and identifier "\#(identifier)" and certificate leaf[subject.OU] = "\#(team)""#
}

/// 에이전트 쪽. 설정 앱의 연결을 받고, 구독한 연결 모두에 상태를 보낸다.
public final class ControlServer: NSObject, NSXPCListenerDelegate, @unchecked Sendable {
    public typealias Handler = @Sendable (ControlRequest) async -> ControlReply

    private let listener: NSXPCListener
    private let handle: Handler
    // 아래는 queue 에서만 만진다
    private let queue = DispatchQueue(label: "dev.tfdeck.control.server")
    private var subscribers: [ObjectIdentifier: NSXPCConnection] = [:]

    /// [requirement] 가 있으면 그 조건으로 서명된 프로세스만 받는다.
    public init(listener: NSXPCListener, requirement: String?, handle: @escaping Handler) {
        self.listener = listener
        self.handle = handle
        super.init()
        if let requirement { listener.setConnectionCodeSigningRequirement(requirement) }
        listener.delegate = self
    }

    public func start() {
        listener.resume()
    }

    /// 구독한 설정 앱 모두에 상태를 보낸다. 설정 앱이 닫혀 있으면 만들지도 않는다.
    public func publish(_ state: ControlState) {
        queue.async { [self] in
            guard !subscribers.isEmpty, let data = try? JSONEncoder().encode(state) else { return }
            for connection in subscribers.values {
                (connection.remoteObjectProxy as? AppControlXPC)?.stateChanged(data)
            }
        }
    }

    public func listener(_ listener: NSXPCListener, shouldAcceptNewConnection connection: NSXPCConnection) -> Bool {
        connection.exportedInterface = NSXPCInterface(with: AgentControlXPC.self)
        connection.remoteObjectInterface = NSXPCInterface(with: AppControlXPC.self)
        connection.exportedObject = Exported(server: self, connection: connection)
        let id = ObjectIdentifier(connection)
        connection.invalidationHandler = { [weak self] in self?.queue.async { self?.subscribers[id] = nil } }
        connection.resume()
        return true
    }

    fileprivate func received(_ data: Data, from connection: NSXPCConnection, reply: @escaping @Sendable (Data) -> Void) {
        guard let request = try? JSONDecoder().decode(ControlRequest.self, from: data) else {
            reply(Self.encode(.failed("알 수 없는 요청이에요")))
            return
        }
        let handle = handle
        let subscribe = {
            // 답을 주기 전에 구독자로 넣어, 처리하며 보내는 상태가 이 연결에도 가게 한다
            if request == .subscribe { self.subscribers[ObjectIdentifier(connection)] = connection }
        }
        queue.sync(execute: subscribe)
        Task { reply(Self.encode(await handle(request))) }
    }

    fileprivate static func encode(_ reply: ControlReply) -> Data {
        (try? JSONEncoder().encode(reply)) ?? Data()
    }
}

/// 연결마다 하나. 받은 요청을 어느 연결이 보냈는지 서버에 알린다.
private final class Exported: NSObject, AgentControlXPC, @unchecked Sendable {
    private weak var server: ControlServer?
    private weak var connection: NSXPCConnection?

    init(server: ControlServer, connection: NSXPCConnection) {
        self.server = server
        self.connection = connection
    }

    func request(_ data: Data, reply: @escaping @Sendable (Data) -> Void) {
        guard let server, let connection else { return }
        server.received(data, from: connection, reply: reply)
    }
}

/// 설정 앱 쪽. 에이전트가 다시 뜨면 다시 구독한다.
public final class ControlClient: NSObject, AppControlXPC, @unchecked Sendable {
    private let connection: NSXPCConnection
    private let onState: @Sendable (ControlState) -> Void
    private let closed = OSAllocatedUnfairLock(initialState: false)

    /// [onState] 와 [onInterrupted] 는 XPC 의 스레드에서 불린다. [onInterrupted] 는 에이전트가 끝났을 때다.
    public init(connection: NSXPCConnection, requirement: String?,
                onInterrupted: @escaping @Sendable () -> Void = {}, onState: @escaping @Sendable (ControlState) -> Void) {
        self.connection = connection
        self.onState = onState
        super.init()
        if let requirement { connection.setCodeSigningRequirement(requirement) }
        connection.exportedInterface = NSXPCInterface(with: AppControlXPC.self)
        connection.exportedObject = self
        connection.remoteObjectInterface = NSXPCInterface(with: AgentControlXPC.self)
        connection.interruptionHandler = { [weak self] in
            onInterrupted()
            Task { await self?.resubscribe() }
        }
        connection.resume()
    }

    /// launchd 가 에이전트를 다시 띄우면 다음 메시지에서 다시 이어진다. 구독될 때까지 되풀이한다.
    private func resubscribe() async {
        var delay = Duration.milliseconds(500)
        while !closed.withLock({ $0 }) {
            try? await Task.sleep(for: delay)
            if await send(.subscribe) == .ok { return }
            delay = min(delay * 2, .seconds(5))
        }
    }

    public func send(_ request: ControlRequest) async -> ControlReply {
        guard let data = try? JSONEncoder().encode(request) else { return .failed("요청을 만들지 못했어요") }
        return await withCheckedContinuation { continuation in
            let proxy = connection.remoteObjectProxyWithErrorHandler { _ in
                continuation.resume(returning: .failed("백그라운드 프로그램에 연결하지 못했어요"))
            } as? AgentControlXPC
            guard let proxy else {
                continuation.resume(returning: .failed("백그라운드 프로그램에 연결하지 못했어요"))
                return
            }
            proxy.request(data) { reply in
                continuation.resume(returning: (try? JSONDecoder().decode(ControlReply.self, from: reply)) ?? .failed("알 수 없는 답이에요"))
            }
        }
    }

    public func stateChanged(_ data: Data) {
        guard let state = try? JSONDecoder().decode(ControlState.self, from: data) else { return }
        onState(state)
    }

    public func close() {
        closed.withLock { $0 = true }
        connection.invalidate()
    }
}
