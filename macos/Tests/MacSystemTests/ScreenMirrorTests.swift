import CoreMedia
import CoreVideo
import Foundation
@testable import MacSystem
import os
import Testing
import VideoToolbox

@Suite("화면 미러링 인코딩")
struct ScreenMirrorEncoding {
    @Test("영상 크기는 원본 비율을 지키고, 긴 변이 한도 이하인 짝수다")
    func videoSize() {
        let retina = ScreenMirror.videoSize(points: CGSize(width: 1512, height: 982), scale: 2, maxPx: 1280)
        #expect(retina.0 == 1280 && retina.1 == 832)
        // 한도보다 작으면 키우지 않는다
        let small = ScreenMirror.videoSize(points: CGSize(width: 401, height: 301), scale: 1, maxPx: 1280)
        #expect(small.0 == 402 && small.1 == 302)
        let tall = ScreenMirror.videoSize(points: CGSize(width: 800, height: 1200), scale: 2, maxPx: 1280)
        #expect(tall.0 == 854 && tall.1 == 1280)
    }

    @Test("키 프레임은 SPS 와 PPS 를 앞에 붙이고, 나머지는 보여 줄 순서대로 나온다")
    func annexB() throws {
        let encoder = try #require(ScreenMirror.makeEncoder(width: 320, height: 240, bitRate: 1_000_000))
        defer { VTCompressionSessionInvalidate(encoder) }
        let samples = OSAllocatedUnfairLock(initialState: [UncheckedBuffer]())
        for index in 0..<6 {
            let options = index == 4 ? [kVTEncodeFrameOptionKey_ForceKeyFrame: kCFBooleanTrue] as CFDictionary : nil
            let status = VTCompressionSessionEncodeFrame(
                encoder, imageBuffer: try picture(320, 240, shade: index), presentationTimeStamp: CMTime(value: Int64(index), timescale: 30),
                duration: .invalid, frameProperties: options, infoFlagsOut: nil
            ) { status, _, sample in
                if status == noErr, let sample { samples.withLock { $0.append(UncheckedBuffer(sample: sample)) } }
            }
            #expect(status == noErr)
        }
        VTCompressionSessionCompleteFrames(encoder, untilPresentationTimeStamp: .invalid)

        let out = samples.withLock { $0 }
        #expect(out.count == 6)
        let times: [Int64] = out.map { CMSampleBufferGetPresentationTimeStamp($0.sample).value }
        #expect(times == [0, 1, 2, 3, 4, 5])
        for (index, buffer) in out.enumerated() {
            let (data, key) = try #require(ScreenMirror.annexB(buffer.sample))
            let types = nalTypes(data)
            #expect(key == (index == 0 || index == 4))
            if key {
                #expect(Array(types.prefix(2)) == [7, 8])
                #expect(types.contains(5))
            } else {
                #expect(!types.contains(7) && !types.contains(8) && !types.contains(5))
                #expect(types.contains(1))
            }
        }
    }

    private func picture(_ width: Int, _ height: Int, shade: Int) throws -> CVPixelBuffer {
        var buffer: CVPixelBuffer?
        CVPixelBufferCreate(nil, width, height, kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange, nil, &buffer)
        let image = try #require(buffer)
        CVPixelBufferLockBaseAddress(image, [])
        defer { CVPixelBufferUnlockBaseAddress(image, []) }
        for plane in 0..<2 {
            let base = CVPixelBufferGetBaseAddressOfPlane(image, plane)!.assumingMemoryBound(to: UInt8.self)
            let rows = CVPixelBufferGetHeightOfPlane(image, plane)
            let stride = CVPixelBufferGetBytesPerRowOfPlane(image, plane)
            for y in 0..<rows {
                for x in 0..<stride { base[y * stride + x] = plane == 0 ? UInt8((x + y + shade * 20) & 0xff) : 128 }
            }
        }
        return image
    }

    /// 시작 코드(00 00 01)로 나눈 NAL 단위의 종류
    private func nalTypes(_ data: Data) -> [Int] {
        let bytes = [UInt8](data)
        var types: [Int] = []
        var i = 0
        while i + 3 < bytes.count {
            if bytes[i] == 0, bytes[i + 1] == 0, bytes[i + 2] == 1 {
                types.append(Int(bytes[i + 3] & 0x1f))
                i += 3
            } else {
                i += 1
            }
        }
        return types
    }
}

private struct UncheckedBuffer: @unchecked Sendable {
    let sample: CMSampleBuffer
}
