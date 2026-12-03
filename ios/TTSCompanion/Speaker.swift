import AVFoundation

/// A plain description of an installed voice, so the choosing logic can be tested without real voices.
struct VoiceInfo: Equatable {
    let id: String
    let name: String
    let language: String      // BCP 47, e.g. en-US
    let quality: Int          // 1 default, 2 enhanced, 3 premium
    let isNovelty: Bool

    var qualityLabel: String { ["", "Default", "Enhanced", "Premium"][min(max(quality, 1), 3)] }
    var label: String { "\(name) (\(qualityLabel), \(language))" }
}

/// Picks and lists voices. Premium beats enhanced beats default; novelty voices are never chosen automatically.
enum VoiceCatalog {
    static func installed() -> [VoiceInfo] {
        AVSpeechSynthesisVoice.speechVoices().map { v in
            let q: Int
            switch v.quality {
            case .premium: q = 3
            case .enhanced: q = 2
            default: q = 1
            }
            return VoiceInfo(id: v.identifier, name: v.name, language: v.language, quality: q, isNovelty: v.voiceTraits.contains(.isNoveltyVoice))
        }
    }

    /// "en" for "en-US" or "en_GB".
    static func languageCode(_ tag: String) -> String {
        String(tag.split(whereSeparator: { $0 == "-" || $0 == "_" }).first ?? "").lowercased()
    }

    /// Names that sound best when no Enhanced or Premium voice is installed, in order.
    static let preferredNames = ["Samantha", "Nicky"]

    /// Lower is better. 0..n: the preferred names; n+1: ordinary voices; n+2: robotic voices
    /// (old Mac speech voices and the "eloquence" set) that we only use when nothing else exists.
    static func tier(_ v: VoiceInfo) -> Int {
        if let i = preferredNames.firstIndex(of: v.name) { return i }
        let id = v.id.lowercased()
        if id.contains("eloquence") || id.hasPrefix("com.apple.speech.synthesis.voice.") { return preferredNames.count + 1 }
        return preferredNames.count
    }

    static func sorted(_ voices: [VoiceInfo]) -> [VoiceInfo] {
        voices.sorted { a, b in
            if a.quality != b.quality { return a.quality > b.quality }
            if tier(a) != tier(b) { return tier(a) < tier(b) }
            return a.name.localizedCaseInsensitiveCompare(b.name) == .orderedAscending
        }
    }

    /// Installed voices for one language (default English), best first.
    static func voices(_ all: [VoiceInfo], language: String = "en") -> [VoiceInfo] {
        sorted(all.filter { languageCode($0.language) == language })
    }

    /// Best automatic choice: same language as the device when voices exist for it, else English;
    /// exact region (en-US vs en-GB) preferred among equal quality; never a novelty voice.
    static func best(_ all: [VoiceInfo], deviceLanguage: String) -> VoiceInfo? {
        let code = languageCode(deviceLanguage)
        let usable = all.filter { !$0.isNovelty }
        let pool = [code, "en"].map { c in usable.filter { languageCode($0.language) == c } }.first { !$0.isEmpty } ?? usable
        let top = pool.map(\.quality).max() ?? 0
        let best = pool.filter { $0.quality == top }
        let exact = best.filter { $0.language.replacingOccurrences(of: "_", with: "-").lowercased() == deviceLanguage.replacingOccurrences(of: "_", with: "-").lowercased() }
        return sorted(exact.isEmpty ? best : exact).first
    }

    /// The voice to use: the saved one if still installed, otherwise the best automatic one.
    static func resolve(savedId: String, _ all: [VoiceInfo], deviceLanguage: String) -> VoiceInfo? {
        if !savedId.isEmpty, let v = all.first(where: { $0.id == savedId }) { return v }
        return best(all, deviceLanguage: deviceLanguage)
    }
}

/// Saved speech settings (the same keys the Settings screen edits with @AppStorage).
enum SpeechSettings {
    static let voiceKey = "voiceId", rateKey = "speechRate"
    static let rateRange: ClosedRange<Double> = 0.3...0.65
    static var defaultRate: Double { Double(AVSpeechUtteranceDefaultSpeechRate) }

    static func clampedRate(_ r: Double) -> Double { min(max(r, rateRange.lowerBound), rateRange.upperBound) }
    static var savedVoiceId: String { UserDefaults.standard.string(forKey: voiceKey) ?? "" }
    static var savedRate: Double {
        UserDefaults.standard.object(forKey: rateKey) == nil ? defaultRate : clampedRate(UserDefaults.standard.double(forKey: rateKey))
    }
}

/// Read-only report of every voice this device exposes to apps, for checking what a third-party app can really use.
enum VoiceDiagnostics {
    static let probeIdentifiers = [
        "com.apple.ttsbundle.siri_Nicky_en-US_compact", "com.apple.ttsbundle.siri_Aaron_en-US_compact",
        "com.apple.ttsbundle.siri_Gordon_en-AU_compact", "com.apple.ttsbundle.siri_Martha_en-GB_compact",
        "com.apple.voice.premium.en-US.Zoe", "com.apple.voice.premium.en-US.Ava", "com.apple.voice.enhanced.en-US.Zoe",
        "com.apple.voice.enhanced.en-US.Evan", "com.apple.voice.compact.en-US.Samantha",
        "com.apple.aria.premium.en-US.Aria", "com.apple.eloquence.en-US.Rocko",
    ]

    static func traits(_ v: AVSpeechSynthesisVoice) -> String {
        var t: [String] = []
        if v.voiceTraits.contains(.isNoveltyVoice) { t.append("novelty") }
        if v.voiceTraits.contains(.isPersonalVoice) { t.append("personal") }
        return t.isEmpty ? "-" : t.joined(separator: "+")
    }

    static func report() -> String {
        let voices = AVSpeechSynthesisVoice.speechVoices()
        var lines = ["iOS \(ProcessInfo.processInfo.operatingSystemVersionString), \(voices.count) voices from speechVoices()"]
        let q = { (v: AVSpeechSynthesisVoice) -> String in
            switch v.quality { case .premium: return "premium"; case .enhanced: return "enhanced"; default: return "default" }
        }
        var counts: [String: Int] = [:]
        for v in voices { counts[q(v), default: 0] += 1 }
        lines.append("by quality: " + counts.sorted { $0.key < $1.key }.map { "\($0.key)=\($0.value)" }.joined(separator: ", "))
        let flagged = voices.filter { let i = $0.identifier.lowercased(); return i.contains("siri") || i.contains("premium") || i.contains("enhanced") }
        lines.append("identifiers containing siri/premium/enhanced: \(flagged.count)")
        lines.append("personal voice authorization: \(AVSpeechSynthesizer.personalVoiceAuthorizationStatus.rawValue) (0 notDetermined, 1 denied, 2 unsupported, 3 authorized)")
        lines.append("--- all voices (name | identifier | quality | language | traits)")
        for v in voices.sorted(by: { ($0.language, $0.name) < ($1.language, $1.name) }) {
            lines.append("\(v.name) | \(v.identifier) | \(q(v)) | \(v.language) | \(traits(v))")
        }
        lines.append("--- AVSpeechSynthesisVoice(identifier:) probes (non-nil = usable)")
        for id in probeIdentifiers { lines.append("\(AVSpeechSynthesisVoice(identifier: id) != nil ? "USABLE " : "nil    ") \(id)") }
        return lines.joined(separator: "\n")
    }
}

/// Reads an item aloud with the best installed system voice (or the one chosen in Settings).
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
        let u = AVSpeechUtterance(string: text)
        let device = Locale.preferredLanguages.first ?? "en-US"
        if let v = VoiceCatalog.resolve(savedId: SpeechSettings.savedVoiceId, VoiceCatalog.installed(), deviceLanguage: device),
           let voice = AVSpeechSynthesisVoice(identifier: v.id) { u.voice = voice }
        u.rate = Float(SpeechSettings.savedRate)
        synth.speak(u)
    }
    func stop() { synth.stopSpeaking(at: .immediate); speakingId = nil }

    func speechSynthesizer(_ s: AVSpeechSynthesizer, didFinish u: AVSpeechUtterance) {
        speakingId = nil; onFinish?(); onFinish = nil
    }
}

/// Links that try to open iOS Settings at Spoken Content > Voices.
/// PERSONAL_BUILD_ONLY: these are undocumented "App-Prefs:" / "prefs:" links. They change between iOS versions and
/// App Store review can reject apps that use them. They are fine for a personal sideloaded build, and the public
/// `openSettingsURLString` (the app's own Settings page) is always the fallback.
enum VoiceSettingsLinks {
    static let PERSONAL_BUILD_ONLY_candidates: [String] = [
        "App-Prefs:ACCESSIBILITY&path=SPEECH_TITLE/VOICES",
        "App-Prefs:ACCESSIBILITY&path=SPOKEN_CONTENT_TITLE/VOICES",
        "App-Prefs:root=ACCESSIBILITY&path=SPEECH_TITLE/VOICES",
        "App-Prefs:root=ACCESSIBILITY&path=SPEECH_TITLE",
        "App-Prefs:ACCESSIBILITY&path=SPEECH_TITLE",
        "App-Prefs:root=General&path=ACCESSIBILITY/SPEECH_TITLE",
        "prefs:root=ACCESSIBILITY&path=SPEECH_TITLE/VOICES",
        "App-Prefs:ACCESSIBILITY",
    ]
    static let defaultKey = "voiceLinkIndex"

    static var candidates: [URL] { PERSONAL_BUILD_ONLY_candidates.compactMap(URL.init(string:)) }

    /// The candidate the main button uses first (chosen in Settings > Voice diagnostics), clamped to the list.
    static func chosenIndex(_ saved: Int) -> Int { min(max(saved, 0), PERSONAL_BUILD_ONLY_candidates.count - 1) }

    /// Order to try: the chosen link first, then the rest in list order. The caller falls back to the app's own page.
    static func tryOrder(chosen: Int) -> [Int] {
        let c = chosenIndex(chosen)
        return [c] + PERSONAL_BUILD_ONLY_candidates.indices.filter { $0 != c }
    }
}
