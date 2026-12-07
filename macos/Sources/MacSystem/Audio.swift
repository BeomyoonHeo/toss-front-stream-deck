import AudioToolbox
import CoreAudio
import Foundation

/// 기본 출력 장치의 볼륨·음소거와 기본 입력 장치(마이크)의 음소거
public final class Audio: @unchecked Sendable {
    public struct Levels: Equatable, Sendable {
        /// 0...1. 볼륨을 조절할 수 없는 장치(HDMI 등)면 nil
        public var volume: Double?
        public var muted: Bool
        /// 입력 장치가 없으면 nil
        public var micOn: Bool?
    }

    /// macOS 볼륨 키 한 칸
    public static let step = 1.0 / 16

    // 아래 상태는 queue 에서만 만진다
    private let queue = DispatchQueue(label: "dev.tfdeck.system.audio")
    private var watching: [(AudioObjectID, AudioObjectPropertyAddress)] = []
    private var valueChanged: AudioObjectPropertyListenerBlock?
    /// 음소거를 지원하지 않는 마이크를 끌 때 기억해 둔 입력 볼륨
    private var savedInputVolume: Float32?

    public init() {}

    /// 기본 장치가 바뀌거나 볼륨·음소거가 바뀌면 [changed] 를 부른다.
    public func watch(_ changed: @escaping @Sendable () -> Void) {
        queue.async { [self] in
            let valueChanged: AudioObjectPropertyListenerBlock = { _, _ in changed() }
            let deviceChanged: AudioObjectPropertyListenerBlock = { [weak self] _, _ in
                self?.watchDevices()
                changed()
            }
            self.valueChanged = valueChanged
            for selector in [kAudioHardwarePropertyDefaultOutputDevice, kAudioHardwarePropertyDefaultInputDevice] {
                var address = Self.address(selector, kAudioObjectPropertyScopeGlobal)
                AudioObjectAddPropertyListenerBlock(AudioObjectID(kAudioObjectSystemObject), &address, queue, deviceChanged)
            }
            watchDevices()
        }
    }

    public func read() -> Levels {
        queue.sync {
            let output = Self.defaultDevice(output: true)
            let input = Self.defaultDevice(output: false)
            return Levels(
                volume: output.flatMap { Self.get($0, kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyScopeOutput, Float32(0)) }.map(Double.init),
                muted: output.flatMap { Self.get($0, kAudioDevicePropertyMute, kAudioDevicePropertyScopeOutput, UInt32(0)) } == 1,
                micOn: input.map(Self.micOn)
            )
        }
    }

    public func toggleMute() {
        queue.sync {
            guard let output = Self.defaultDevice(output: true) else { return }
            let muted = Self.get(output, kAudioDevicePropertyMute, kAudioDevicePropertyScopeOutput, UInt32(0)) == 1
            _ = Self.set(output, kAudioDevicePropertyMute, kAudioDevicePropertyScopeOutput, UInt32(muted ? 0 : 1))
        }
    }

    /// 한 칸 올리거나 내린다. 볼륨 키처럼 소리를 바꾸면 음소거가 풀린다.
    public func step(up: Bool) {
        queue.sync {
            guard let output = Self.defaultDevice(output: true),
                  let now = Self.get(output, kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyScopeOutput, Float32(0))
            else { return }
            let steps = (Double(now) / Self.step).rounded() + (up ? 1 : -1)
            let next = Float32(min(1, max(0, steps * Self.step)))
            _ = Self.set(output, kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyScopeOutput, next)
            _ = Self.set(output, kAudioDevicePropertyMute, kAudioDevicePropertyScopeOutput, UInt32(0))
        }
    }

    /// 소리 크기를 [level](0...1)로 맞춘다. 볼륨 키처럼 소리를 바꾸면 음소거가 풀린다.
    public func set(volume level: Double) {
        queue.sync {
            guard let output = Self.defaultDevice(output: true) else { return }
            _ = Self.set(output, kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyScopeOutput, Float32(min(1, max(0, level))))
            _ = Self.set(output, kAudioDevicePropertyMute, kAudioDevicePropertyScopeOutput, UInt32(0))
        }
    }

    /// 마이크를 끄고 켠다. 음소거를 지원하지 않는 장치는 입력 볼륨을 0으로 내렸다가 되돌린다.
    public func toggleMic() {
        queue.sync {
            guard let input = Self.defaultDevice(output: false) else { return }
            let on = Self.micOn(input)
            if Self.set(input, kAudioDevicePropertyMute, kAudioDevicePropertyScopeInput, UInt32(on ? 1 : 0)) {
                // 볼륨으로 껐던 것이면 볼륨도 되돌린다
                if !on, let saved = savedInputVolume {
                    _ = Self.set(input, kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyScopeInput, saved)
                    savedInputVolume = nil
                }
                return
            }
            if on {
                savedInputVolume = Self.get(input, kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyScopeInput, Float32(0))
                _ = Self.set(input, kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyScopeInput, Float32(0))
            } else {
                _ = Self.set(input, kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyScopeInput, savedInputVolume ?? 0.75)
                savedInputVolume = nil
            }
        }
    }

    // MARK: queue 에서만 부른다

    private func watchDevices() {
        guard let valueChanged else { return }
        for (device, address) in watching {
            var address = address
            AudioObjectRemovePropertyListenerBlock(device, &address, queue, valueChanged)
        }
        watching = []
        let devices = [
            (Self.defaultDevice(output: true), kAudioDevicePropertyScopeOutput),
            (Self.defaultDevice(output: false), kAudioDevicePropertyScopeInput),
        ]
        for case (let device?, let scope) in devices {
            for selector in [kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyMute] {
                var address = Self.address(selector, scope)
                guard AudioObjectHasProperty(device, &address),
                      AudioObjectAddPropertyListenerBlock(device, &address, queue, valueChanged) == noErr
                else { continue }
                watching.append((device, address))
            }
        }
    }

    private static func micOn(_ input: AudioObjectID) -> Bool {
        let muted = get(input, kAudioDevicePropertyMute, kAudioDevicePropertyScopeInput, UInt32(0)) == 1
        let volume = get(input, kAudioHardwareServiceDeviceProperty_VirtualMainVolume, kAudioDevicePropertyScopeInput, Float32(0))
        return !muted && volume != 0
    }

    private static func address(_ selector: AudioObjectPropertySelector, _ scope: AudioObjectPropertyScope) -> AudioObjectPropertyAddress {
        AudioObjectPropertyAddress(mSelector: selector, mScope: scope, mElement: kAudioObjectPropertyElementMain)
    }

    private static func defaultDevice(output: Bool) -> AudioObjectID? {
        let selector = output ? kAudioHardwarePropertyDefaultOutputDevice : kAudioHardwarePropertyDefaultInputDevice
        let device = get(AudioObjectID(kAudioObjectSystemObject), selector, kAudioObjectPropertyScopeGlobal, AudioObjectID(kAudioObjectUnknown))
        return device == kAudioObjectUnknown ? nil : device
    }

    private static func get<T: BitwiseCopyable>(_ object: AudioObjectID, _ selector: AudioObjectPropertySelector, _ scope: AudioObjectPropertyScope, _ initial: T) -> T? {
        var address = address(selector, scope)
        guard AudioObjectHasProperty(object, &address) else { return nil }
        var value = initial
        var size = UInt32(MemoryLayout<T>.size)
        guard AudioObjectGetPropertyData(object, &address, 0, nil, &size, &value) == noErr else { return nil }
        return value
    }

    private static func set<T: BitwiseCopyable>(_ object: AudioObjectID, _ selector: AudioObjectPropertySelector, _ scope: AudioObjectPropertyScope, _ value: T) -> Bool {
        var address = address(selector, scope)
        var settable: DarwinBoolean = false
        guard AudioObjectHasProperty(object, &address),
              AudioObjectIsPropertySettable(object, &address, &settable) == noErr, settable.boolValue
        else { return false }
        var value = value
        return AudioObjectSetPropertyData(object, &address, 0, nil, UInt32(MemoryLayout<T>.size), &value) == noErr
    }
}
