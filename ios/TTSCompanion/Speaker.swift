import AVFoundation

/// Reads an item aloud with the system voice. Phase 1 uses AVSpeechSynthesizer; neural voices come later.
final class Speaker: NSObject, ObservableObject, AVSpeechSynthesizerDelegate {
    private let synth = AVSpeechSynthesizer()
    @Published var speakingId: String?
    private var onFinish: (() -> Void)?

    override init() { super.init(); synth.delegate = self }

    func speak(_ text: String, id: String, onFinish: (() -> Void)? = nil) {
        stop()
        try? AVAudioSession.sharedInstance().setCategory(.playback, mode: .spokenAudio, options: [.duckOthers])
        try? AVAudioSession.sharedInstance().setActive(true)
        speakingId = id; self.onFinish = onFinish
        synth.speak(AVSpeechUtterance(string: text))
    }
    func stop() { synth.stopSpeaking(at: .immediate); speakingId = nil }

    func speechSynthesizer(_ s: AVSpeechSynthesizer, didFinish u: AVSpeechUtterance) {
        speakingId = nil; onFinish?(); onFinish = nil
    }
}
