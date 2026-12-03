import SwiftUI

@main
struct TTSCompanionApp: App {
    @StateObject private var model = AppModel()

    init() {
        if ProcessInfo.processInfo.arguments.contains("-DumpVoices") { print("VOICE-DIAGNOSTICS-BEGIN\n" + VoiceDiagnostics.report() + "\nVOICE-DIAGNOSTICS-END") }
    }
    var body: some Scene {
        WindowGroup { ContentView().environmentObject(model).onAppear { model.startPolling() } }
    }
}
