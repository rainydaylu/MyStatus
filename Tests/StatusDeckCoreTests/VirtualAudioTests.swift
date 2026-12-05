import CPrivateAPI
import Foundation
import Testing
@testable import StatusDeckCore

@Suite struct VirtualAudioBridgeTests {
    @Test func stereoAndGainRampStayAlignedAndUnderrunIsSilent() throws {
        let bridge = try #require(sd_audio_make_local())
        defer { sd_audio_close(bridge) }
        let input: [Float] = [1,-0.5,1,-0.5,1,-0.5,1,-0.5]
        input.withUnsafeBufferPointer { sd_audio_write(bridge, $0.baseAddress, 4) }
        var output = [Float](repeating: 9, count: 8)
        let count = output.withUnsafeMutableBufferPointer { sd_audio_read(bridge, $0.baseAddress, 4, 1) }
        #expect(count == 4)
        #expect(output == [0.25,-0.125,0.5,-0.25,0.75,-0.375,1,-0.5])
        #expect(sd_audio_written(bridge) == 4)
        #expect(sd_audio_read_count(bridge) == 4)
        #expect(sd_audio_peak(bridge) == 1)
        #expect(sd_audio_peak(bridge) == 0)
        output.withUnsafeMutableBufferPointer { _ = sd_audio_read(bridge, $0.baseAddress, 4, 1) }
        #expect(output == [Float](repeating: 0, count: 8))
    }

    @Test func badSamplesAndUntrustedGainCannotReachSpeakers() throws {
        let bridge = try #require(sd_audio_make_local())
        defer { sd_audio_close(bridge) }
        let input: [Float] = [.nan,.infinity,1,-1]
        input.withUnsafeBufferPointer { sd_audio_write(bridge,$0.baseAddress,2) }
        var output = [Float](repeating: 0,count: 4)
        output.withUnsafeMutableBufferPointer { _ = sd_audio_read(bridge,$0.baseAddress,2,.nan) }
        #expect(output == [0,0,0,0])
    }

    @Test func boundedQueueDropsInsteadOfOverwritingUnconsumedAudio() throws {
        let bridge = try #require(sd_audio_make_local())
        defer { sd_audio_close(bridge) }
        let full = [Float](repeating: 0.1,count: 32768*2)
        full.withUnsafeBufferPointer { sd_audio_write(bridge,$0.baseAddress,32768) }
        [Float](repeating: 1,count: 20).withUnsafeBufferPointer { sd_audio_write(bridge,$0.baseAddress,10) }
        #expect(sd_audio_written(bridge) == 32768)
        #expect(sd_audio_dropped(bridge) == 10)
        sd_audio_reset(bridge)
        #expect(sd_audio_written(bridge) == sd_audio_read_count(bridge))
    }
}
