import CryptoKit
import Deck
import Foundation

/// 규격의 JSON 과 메시지 사이를 바꾼다. 필드 이름은 snake_case 다.
enum Codec {
    static func encode(_ message: Outgoing) -> Data {
        // 객체 하나를 만들고 끝나는 짧은 일이라 [String: Any] 로 충분하다
        let object: [String: Any] = switch message {
        case .hello(let hostId, let hostName, let nonce):
            ["type": "hello", "protocol": protocolVersion, "host_id": hostId, "host_name": hostName, "nonce": nonce.base64EncodedString()]
        case .auth(let mac):
            ["type": "auth", "mac": mac.base64EncodedString()]
        case .pairBegin(let commitment):
            ["type": "pair_begin", "commitment": commitment.base64EncodedString()]
        case .pairReveal(let publicKey, let nonce):
            ["type": "pair_reveal", "public_key": publicKey.base64EncodedString(), "nonce": nonce.base64EncodedString()]
        case .pairConfirm:
            ["type": "pair_confirm"]
        case .layout(let layout, let hash):
            layoutObject(layout).merging(["type": "layout", "hash": hash]) { $1 }
        case .asset(let hash, let data):
            ["type": "asset", "hash": hash, "data": data.base64EncodedString()]
        case .update(let update):
            fields(update.set)
                .merging(Dictionary(uniqueKeysWithValues: update.reset.map { ($0.rawValue, NSNull()) })) { $1 }
                .merging(["type": "update", "id": update.id]) { $1 }
        case .media(let info):
            ["type": "media", "session": info.map(mediaObject) ?? NSNull()]
        case .stats(let items):
            ["type": "stats", "items": items.map(statObject)]
        case .chunk(let hash, let offset, let data):
            ["type": "chunk", "hash": hash, "offset": offset, "data": data.base64EncodedString()]
        case .editResult(let accepted, let reason):
            ["type": "edit_result", "accepted": accepted].merging(reason.map { ["reason": $0] } ?? [:]) { $1 }
        case .mirror(let message):
            mirrorObject(message)
        case .power(let screenOn):
            ["type": "power", "screen_on": screenOn]
        case .appUpdate(let app):
            ["type": "app_update", "version": app.version, "hash": app.hash, "size": app.size]
        case .ping:
            ["type": "ping"]
        case .error(let code, let message):
            ["type": "error", "code": code, "message": message]
        }
        // 같은 내용이면 같은 바이트가 나오게 한다. layout 해시가 이것에 기댄다.
        return try! JSONSerialization.data(withJSONObject: object, options: [.sortedKeys, .withoutEscapingSlashes])
    }

    /// 덱의 메시지를 읽는다. 모르는 type 이면 nil 이다.
    static func decode(_ data: Data) throws -> Incoming? {
        guard let o = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
            throw SessionError.badMessage("JSON 객체가 아니다")
        }
        switch try o.string("type") {
        case "hello":
            let version = try o.int("protocol")
            // 앞자리가 다른 덱은 바꾸지 않기로 한 필드만 읽는다. 화면과 테마는 쓰지 않으므로 비워 둔다.
            let other = version != protocolVersion
            let themes: [Theme] = other ? [] : try o.array("themes").map { t in
                guard let t = t as? [String: Any] else { throw SessionError.badMessage("themes 의 항목이 객체가 아니다") }
                return Theme(id: try t.string("id"), name: try t.string("name"))
            }
            return .hello(DeviceHello(
                protocolVersion: version,
                deviceId: try o.string("device_id"),
                nonce: try o.bytes("nonce"),
                screen: other ? Screen(widthPx: 0, heightPx: 0, density: 0) : try screen(o.object("screen")),
                themes: themes,
                pairedHostId: o["paired_host_id"] as? String,
                layoutHash: o["layout_hash"] as? String,
                appVersion: o["app_version"] as? String
            ))
        case "auth":
            return .auth(mac: try o.bytes("mac"))
        case "pair_public":
            return .pairPublic(publicKey: try o.bytes("public_key"))
        case "pair_result":
            return .pairResult(accepted: try o.bool("accepted"))
        case "need_assets":
            let hashes = try o.array("hashes")
            guard let strings = hashes as? [String] else { throw SessionError.badMessage("hashes 는 문자열 목록이다") }
            return .needAssets(strings)
        case "need_chunk":
            return .needChunk(hash: try o.string("hash"), offset: try o.int("offset"))
        case "press":
            return .press(id: try o.string("id"))
        case "editing":
            return .editing(active: try o.bool("active"))
        case "edit":
            let pages = try o.array("pages").map { page in
                guard let page = page as? [String: Any] else { throw SessionError.badMessage("pages 의 항목이 객체가 아니다") }
                return try page.array("keys").map { key in
                    guard let k = key as? [String: Any] else { throw SessionError.badMessage("keys 의 항목이 객체가 아니다") }
                    return Placement(id: try k.string("id"), x: try k.int("x"), y: try k.int("y"), w: try k.int("w"), h: try k.int("h"))
                }
            }
            return .edit(base: try o.string("base"), pages: pages)
        case "rotate":
            let rotation = try o.int("rotation")
            guard [0, 90, 180, 270].contains(rotation) else { throw SessionError.badMessage("rotation 은 0, 90, 180, 270 중 하나다") }
            return .rotate(rotation: rotation)
        case "volume":
            return .volume(level: min(1, max(0, try o.double("level"))))
        case "mirror_sources":
            return .mirror(.sources)
        case "mirror_start":
            return .mirror(.start(stream: try o.int("stream"), source: try o.string("source"), maxPx: try o.int("max_px")))
        case "mirror_ack":
            return .mirror(.ack(stream: try o.int("stream"), seq: try o.int("seq")))
        case "mirror_stop":
            return .mirror(.stop(stream: try o.int("stream")))
        case "app_update_status":
            // 모르는 state 는 무시한다
            switch try o.string("state") {
            case "installing": return .appUpdate(.installing)
            case "failed": return .appUpdate(.failed(o["message"] as? String ?? ""))
            default: return nil
            }
        case "pong":
            return .pong
        case "error":
            return .error(code: try o.string("code"), message: o["message"] as? String ?? "")
        default:
            return nil
        }
    }

    private static func screen(_ s: [String: Any]) throws -> Screen {
        Screen(widthPx: try s.int("width_px"), heightPx: try s.int("height_px"), density: try s.double("density"))
    }

    /// layout 의 해시. 같은 layout 이면 같은 값이라 덱이 이미 가진 layout 을 다시 보내지 않는다.
    static func hash(_ layout: Layout) -> String {
        let body = encode(.layout(layout, hash: ""))
        return SHA256.hash(data: body).prefix(8).map { String(format: "%02x", $0) }.joined()
    }

    private static func layoutObject(_ layout: Layout) -> [String: Any] {
        var o: [String: Any] = [
            "rotation": layout.rotation,
            "columns": layout.columns,
            "rows": layout.rows,
            "pages": layout.pages.map { keys in
                ["keys": keys.map { key in
                    var k = fields(key.appearance).merging(["id": key.id, "x": key.x, "y": key.y, "w": key.w, "h": key.h]) { $1 }
                    if key.media { k["kind"] = "media" }
                    if let buttons = key.buttons, buttons != .large { k["buttons"] = buttons.rawValue }
                    if key.system { k["kind"] = "system" }
                    if key.volume { k["kind"] = "volume" }
                    return k
                }]
            },
        ]
        if let theme = layout.theme { o["theme"] = theme }
        if let idle = layout.idle {
            let file: Any = idle.file.map { ["hash": $0.hash, "kind": $0.kind.rawValue, "size": $0.size] } ?? NSNull()
            o["idle"] = ["after_s": idle.afterS, "file": file]
        }
        return o
    }

    /// 들어 있는 모양 값만
    private static func fields(_ a: Appearance) -> [String: Any] {
        var o: [String: Any] = [:]
        if let v = a.icon { o["icon"] = v }
        if let v = a.tint { o["tint"] = v }
        if let v = a.label { o["label"] = v }
        if let v = a.value { o["value"] = v }
        if let v = a.on { o["on"] = v }
        if let v = a.level { o["level"] = v }
        return o
    }

    private static func mirrorObject(_ message: MirrorMessage) -> [String: Any] {
        switch message {
        case .sources(let allowed, let sources):
            return ["type": "mirror_sources", "allowed": allowed, "sources": sources.map { s in
                var o: [String: Any] = ["id": s.id, "kind": s.kind.rawValue, "name": s.name, "width": s.width, "height": s.height]
                if let v = s.app { o["app"] = v }
                if let v = s.icon { o["icon"] = v }
                if let v = s.thumb { o["thumb"] = v.base64EncodedString() }
                return o
            }]
        case .playing(let stream, let width, let height):
            return ["type": "mirror_state", "stream": stream, "state": "playing", "width": width, "height": height]
        case .denied(let stream):
            return ["type": "mirror_state", "stream": stream, "state": "denied"]
        case .ended(let stream):
            return ["type": "mirror_state", "stream": stream, "state": "ended"]
        case .frame(let stream, let seq, let key, let data):
            return ["type": "mirror_frame", "stream": stream, "seq": seq, "key": key, "data": data.base64EncodedString()]
        }
    }

    private static func mediaObject(_ m: MediaInfo) -> [String: Any] {
        var o: [String: Any] = ["playing": m.playing]
        if let v = m.app { o["app"] = v }
        if let v = m.title { o["title"] = v }
        if let v = m.artist { o["artist"] = v }
        if let v = m.art { o["art"] = v }
        if let v = m.positionMs { o["position_ms"] = v }
        if let v = m.durationMs { o["duration_ms"] = v }
        return o
    }

    private static func statObject(_ s: Stat) -> [String: Any] {
        var o: [String: Any] = ["id": s.id, "label": s.label, "value": s.value]
        if let v = s.level { o["level"] = v }
        return o
    }
}

private extension Dictionary where Key == String, Value == Any {
    func need<T>(_ name: String, as type: T.Type) throws -> T {
        guard let v = self[name] as? T else { throw SessionError.badMessage("\(name) 가 없거나 형식이 다르다") }
        return v
    }

    func string(_ name: String) throws -> String { try need(name, as: String.self) }
    func object(_ name: String) throws -> [String: Any] { try need(name, as: [String: Any].self) }
    func array(_ name: String) throws -> [Any] { try need(name, as: [Any].self) }
    func double(_ name: String) throws -> Double { try need(name, as: NSNumber.self).doubleValue }

    func int(_ name: String) throws -> Int {
        let n = try need(name, as: NSNumber.self)
        guard CFGetTypeID(n) != CFBooleanGetTypeID(), n.doubleValue == n.doubleValue.rounded() else {
            throw SessionError.badMessage("\(name) 는 정수다")
        }
        return n.intValue
    }

    func bool(_ name: String) throws -> Bool {
        let n = try need(name, as: NSNumber.self)
        guard CFGetTypeID(n) == CFBooleanGetTypeID() else { throw SessionError.badMessage("\(name) 는 참거짓이다") }
        return n.boolValue
    }

    func bytes(_ name: String) throws -> Data {
        guard let d = Data(base64Encoded: try string(name)) else { throw SessionError.badMessage("\(name) 가 base64 가 아니다") }
        return d
    }
}
