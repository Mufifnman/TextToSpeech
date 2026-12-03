import SwiftUI
import UIKit

struct ContentView: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var speaker = Speaker()
    @StateObject private var dictation = Dictation()
    @State private var replying: Item?
    @State private var showSettings = ProcessInfo.processInfo.arguments.contains("-ShowSettings")  // lets tests and screenshots open Settings directly
    @State private var showRead = false
    @State private var query = ""

    private var searching: Bool { !query.trimmingCharacters(in: .whitespaces).isEmpty }
    private var unread: [Item] { InboxFilter.search(InboxFilter.unread(model.items), query: query) }
    private var read: [Item] { InboxFilter.search(InboxFilter.read(model.items), query: query) }

    var body: some View {
        NavigationStack {
            List {
                if let e = model.error { Text(e).foregroundStyle(.secondary) }
                if !searching {
                    Picker("Show", selection: $showRead) {
                        Text("Unread (\(InboxFilter.unread(model.items).count))").tag(false)
                        Text("Read (\(InboxFilter.read(model.items).count))").tag(true)
                    }.pickerStyle(.segmented).listRowSeparator(.hidden)
                }
                if searching {
                    // A search looks through unread and read together.
                    Section("Unread (\(unread.count))") { ForEach(unread) { row($0) } }
                    Section("Read (\(read.count))") { ForEach(read) { row($0) } }
                } else if showRead {
                    ForEach(read) { row($0) }
                } else {
                    ForEach(unread) { row($0) }
                }
            }
            .overlay { emptyNote }
            .navigationTitle("Inbox")
            .searchable(text: $query, prompt: "Search text, sender, time")
            .refreshable { await model.refresh() }
            .toolbar { Button("Settings") { showSettings = true } }
            .sheet(item: $replying) { item in ReplySheet(item: item, dictation: dictation) { text in
                Task { await model.reply(item, text: text) }; replying = nil } }
            .sheet(isPresented: $showSettings) { SettingsView() }
        }
    }

    @ViewBuilder private var emptyNote: some View {
        if model.error == nil {
            if searching && unread.isEmpty && read.isEmpty { Text("No matches").foregroundStyle(.secondary) }
            else if !searching && !showRead && unread.isEmpty { Text("Nothing waiting").foregroundStyle(.secondary) }
            else if !searching && showRead && read.isEmpty { Text("Nothing read yet").foregroundStyle(.secondary) }
        }
    }

    @ViewBuilder private func row(_ item: Item) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Text(item.source).font(.caption.bold()); if let w = item.window { Text(w).font(.caption) }
                Spacer()
                Text(item.isRead ? "Handled \(timeText(item.handledDate ?? item.createdDate))" : timeText(item.createdDate))
                    .font(.caption).foregroundStyle(.secondary)
            }
            Text(item.text).lineLimit(6).foregroundStyle(item.isRead ? .secondary : .primary)
            HStack {
                Button(speaker.speakingId == item.id ? "Stop" : (item.isRead ? "Replay" : "Read")) {
                    speaker.speakingId == item.id ? speaker.stop()
                        : speaker.speak(item.text, id: item.id) { if !item.isRead && !item.expectsReply { Task { await model.done(item) } } }
                }
                if item.expectsReply && !item.isRead {
                    Button { replying = item } label: { Label("Needs reply", systemImage: "arrowshape.turn.up.left.fill") }
                        .buttonStyle(.borderedProminent)
                } else {
                    Button { replying = item } label: { Label("Reply", systemImage: "arrowshape.turn.up.left") }
                }
                Spacer()
                if !item.isRead { Button("Dismiss", role: .destructive) { Task { await model.dismiss(item) } } }
            }.buttonStyle(.bordered)
        }.padding(.vertical, 4)
    }
}

struct ReplySheet: View {
    let item: Item
    @ObservedObject var dictation: Dictation
    let send: (String) -> Void
    @State private var text = ""
    @State private var denied = false
    var body: some View {
        VStack(spacing: 16) {
            if item.expectsReply { Text("The sender asked for a reply.").font(.caption.bold()).foregroundStyle(.tint) }
            Text(item.text).lineLimit(4).font(.callout)
            TextEditor(text: $text).frame(minHeight: 100).border(.quaternary)
            Button(dictation.listening ? "Stop listening" : "Hold to talk: tap to start") {
                if dictation.listening { dictation.stop() } else {
                    dictation.requestAccess { ok in denied = !ok; if ok { try? dictation.start() } }
                }
            }.buttonStyle(.borderedProminent)
            if denied { Text("Microphone or speech access is off in iOS Settings.").font(.caption) }
            Button("Send reply") { send(text) }.disabled(text.trimmingCharacters(in: .whitespaces).isEmpty)
        }.padding().onChange(of: dictation.transcript) { _, t in if !t.isEmpty { text = t } }
    }
}

struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(SpeechSettings.voiceKey) private var voiceId = ""
    @AppStorage(SpeechSettings.rateKey) private var speechRate = SpeechSettings.defaultRate
    @StateObject private var preview = Speaker()
    @Environment(\.scenePhase) private var scenePhase
    @State private var installed = VoiceCatalog.installed()
    private var voices: [VoiceInfo] { VoiceCatalog.voices(installed) }
    private var hasBetterVoice: Bool { installed.contains { $0.quality >= 2 && !$0.isNovelty } }
    @AppStorage(VoiceSettingsLinks.defaultKey) private var voiceLinkIndex = 0
    @State private var linkResult: [Int: String] = [:]

    /// Tries the personal-build links in order (the chosen one first); a link that opens counts as success.
    /// Falls back to the app's own Settings page, the only public link.
    private func openVoiceDownloads() {
        let all = VoiceSettingsLinks.candidates
        let order = VoiceSettingsLinks.tryOrder(chosen: voiceLinkIndex).filter { $0 < all.count }
        func attempt(_ n: Int) {
            guard n < order.count else {
                if let url = URL(string: UIApplication.openSettingsURLString) { UIApplication.shared.open(url) }
                return
            }
            UIApplication.shared.open(all[order[n]]) { ok in if !ok { attempt(n + 1) } }
        }
        attempt(0)
    }
    private var retention: Binding<RetentionOption> {
        Binding(get: { RetentionOption(rawValue: model.retentionHours) ?? .default },
                set: { o in Task { await model.setRetention(o) } })
    }
    private var autoVoice: VoiceInfo? { VoiceCatalog.best(installed, deviceLanguage: Locale.preferredLanguages.first ?? "en-US") }

    private var rowsBinding: Binding<[RelayRow]> {
        Binding(get: { model.rows }, set: { model.rows = $0 })
    }
    private func delete(_ id: UUID) { model.rows = model.rows.filter { $0.id != id } }

    var body: some View {
        Form {
            Section {
                ForEach(rowsBinding) { $row in
                    RelayRowView(row: $row) { delete(row.id) }
                }
                .onMove { rowsBinding.wrappedValue.move(fromOffsets: $0, toOffset: $1) }
                .onDelete { rowsBinding.wrappedValue.remove(atOffsets: $0) }
                Button { rowsBinding.wrappedValue.append(RelayRow()) } label: { Label("Add address", systemImage: "plus.circle") }
            } header: {
                HStack { Text("Relay addresses (top to bottom, first reachable wins)"); Spacer(); EditButton().font(.caption) }
            }
            Section("Voice") {
                Picker("Voice", selection: $voiceId) {
                    Text("Automatic (\(autoVoice?.name ?? "system default"))").tag("")
                    ForEach(voices, id: \.id) { Text($0.label).tag($0.id) }
                }
                VStack(alignment: .leading) {
                    Text("Speed")
                    Slider(value: $speechRate, in: SpeechSettings.rateRange)
                }
                Button(preview.speakingId == "preview" ? "Stop" : "Preview voice") {
                    if preview.speakingId == "preview" { preview.stop() } else {
                        preview.speak("Hello. This is how your notifications will sound.", id: "preview")
                    }
                }
                if !hasBetterVoice {
                    Button("Download better voices") { openVoiceDownloads() }
                }
                Text("Settings > Accessibility > Spoken Content > Voices > English > download a Premium voice")
                    .font(.caption).foregroundStyle(.secondary)
                if !hasBetterVoice {
                    Text("The button opens this app's page in iOS Settings (iOS does not let apps open Spoken Content directly). Go back one level, then follow the path above. When you return here the list and Automatic update by themselves.")
                        .font(.caption2).foregroundStyle(.secondary)
                }
            }
            Section {
                Picker("Delete read messages after", selection: retention) {
                    ForEach(RetentionOption.allCases) { Text($0.label).tag($0) }
                }
                Text("Read messages stay in the Read list this long, then are deleted from this phone and from the relay. Unread messages are never deleted.")
                    .font(.caption).foregroundStyle(.secondary)
            } header: { Text("Retention") }
            Section("Voice diagnostics") {
                DisclosureGroup("Test links to Spoken Content > Voices") {
                    Text("Tap each link. Tell us which one lands on Spoken Content > Voices, then pick it below as the one the Download button uses first.")
                        .font(.caption).foregroundStyle(.secondary)
                    ForEach(Array(VoiceSettingsLinks.PERSONAL_BUILD_ONLY_candidates.enumerated()), id: \.offset) { i, link in
                        VStack(alignment: .leading, spacing: 2) {
                            Button("Try link \(i + 1)") {
                                if let u = URL(string: link) { UIApplication.shared.open(u) { ok in linkResult[i] = ok ? "opened (still check where it landed)" : "iOS refused to open it" } }
                            }
                            Text(link).font(.system(size: 10, design: .monospaced)).foregroundStyle(.secondary).textSelection(.enabled)
                            if let r = linkResult[i] { Text(r).font(.caption2).foregroundStyle(.secondary) }
                        }
                    }
                    Picker("Download button uses link", selection: $voiceLinkIndex) {
                        ForEach(VoiceSettingsLinks.PERSONAL_BUILD_ONLY_candidates.indices, id: \.self) { Text("Link \($0 + 1)").tag($0) }
                    }
                }
                DisclosureGroup("Voices this phone exposes to apps") {
                    Text(VoiceDiagnostics.report()).font(.system(size: 9, design: .monospaced)).textSelection(.enabled)
                }
            }
            Section("Token") { RevealableSecretField("Token", text: $model.token) }
            if let e = model.error { Section("Last connection result") { Text(e).font(.caption).textSelection(.enabled) } }
            Section("About") { Text("Version \(Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?") (build \(Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "?"))").font(.caption).foregroundStyle(.secondary) }
        }
        .task { await model.syncRetention() }
        .onChange(of: scenePhase) { _, phase in if phase == .active { installed = VoiceCatalog.installed() } }
    }
}

/// One address row: scheme picker, host, port, delete.
struct RelayRowView: View {
    @Binding var row: RelayRow
    let onDelete: () -> Void
    @FocusState private var hostFocused: Bool

    /// Splits pasted `host:port` or full URLs into the scheme, host and port fields.
    private func splitHost() {
        let parts = RelayRow.splitHostInput(row.host)
        if let s = parts.scheme { row.scheme = s }
        if row.host != parts.host { row.host = parts.host }
        if let p = parts.port { row.port = p }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack {
                Picker("Scheme", selection: $row.scheme) {
                    ForEach(RelayRow.schemes, id: \.self) { Text($0).tag($0) }
                }.labelsHidden().pickerStyle(.menu).fixedSize()
                TextField("192.168.2.80 or spring.local", text: $row.host)
                    .textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.URL)
                    .focused($hostFocused)
                    .onSubmit(splitHost)
                    .onChange(of: hostFocused) { _, focused in if !focused { splitHost() } }
                Text(":").foregroundStyle(.secondary)
                TextField("\(RelayRow.defaultPort)", text: $row.port)
                    .keyboardType(.numberPad).frame(width: 56).multilineTextAlignment(.trailing)
                Button(role: .destructive, action: onDelete) { Image(systemName: "trash") }.buttonStyle(.borderless)
            }
            if !row.portIsValid { Text("Port must be a number from 1 to 65535").font(.caption2).foregroundStyle(.red) }
            else if !row.cleanHost.isEmpty && row.url == nil { Text("Not a valid host").font(.caption2).foregroundStyle(.red) }
        }
    }
}

/// A secret field that is hidden by default, with an eye button to show or hide it.
/// Hidden: a real SecureField (iOS masks it).
/// Shown: a text field wrapping over 2-4 lines so the whole value is visible.
/// Never shows the secret while hidden. Use this for every password/token/secret field.
struct RevealableSecretField: View {
    let title: String
    @Binding var text: String
    @State private var revealed = false

    init(_ title: String, text: Binding<String>) {
        self.title = title
        self._text = text
    }

    var body: some View {
        HStack(alignment: .top) {
            Group {
                if revealed {
                    TextField(title, text: $text, axis: .vertical).lineLimit(2...4)
                } else {
                    SecureField(title, text: $text)
                }
            }
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            Button { revealed.toggle() } label: {
                Image(systemName: revealed ? "eye.slash" : "eye")
            }
            .buttonStyle(.borderless)
            .accessibilityLabel(revealed ? "Hide \(title)" : "Show \(title)")
        }
    }
}
