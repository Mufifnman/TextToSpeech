import SwiftUI

struct ContentView: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var speaker = Speaker()
    @StateObject private var dictation = Dictation()
    @State private var replying: Item?
    @State private var showSettings = false

    var body: some View {
        NavigationStack {
            List {
                if let e = model.error { Text(e).foregroundStyle(.secondary) }
                ForEach(model.items) { item in
                    VStack(alignment: .leading, spacing: 6) {
                        HStack { Text(item.source).font(.caption.bold()); if let w = item.window { Text(w).font(.caption) }
                                 Spacer(); Text(clockText(item.createdDate)).font(.caption).foregroundStyle(.secondary) }
                        Text(item.text).lineLimit(6)
                        HStack {
                            Button(speaker.speakingId == item.id ? "Stop" : "Read") {
                                speaker.speakingId == item.id ? speaker.stop()
                                    : speaker.speak(item.text, id: item.id) { if !item.expectsReply { Task { await model.done(item) } } }
                            }
                            if item.expectsReply { Button("Reply") { replying = item } }
                            Spacer()
                            Button("Dismiss", role: .destructive) { Task { await model.dismiss(item) } }
                        }.buttonStyle(.bordered)
                    }.padding(.vertical, 4)
                }
            }
            .overlay { if model.items.isEmpty && model.error == nil { Text("Nothing waiting").foregroundStyle(.secondary) } }
            .navigationTitle("Inbox")
            .refreshable { await model.refresh() }
            .toolbar { Button("Settings") { showSettings = true } }
            .sheet(item: $replying) { item in ReplySheet(item: item, dictation: dictation) { text in
                Task { await model.reply(item, text: text) }; replying = nil } }
            .sheet(isPresented: $showSettings) { SettingsView() }
        }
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

    var body: some View {
        Form {
            Section("Relay addresses (one per line, first reachable wins)") {
                TextField("One address per line, e.g.\n192.168.2.80:47900\nhttp://spring:47900", text: $model.relayURLsText, axis: .vertical)
                    .lineLimit(3...6)
                    .textInputAutocapitalization(.never).autocorrectionDisabled()
                    .keyboardType(.URL)
            }
            Section("Token") { RevealableSecretField("Token", text: $model.token) }
            if let e = model.error { Section("Last connection result") { Text(e).font(.caption).textSelection(.enabled) } }
        }
    }
}

/// A secret field that is hidden by default, with an eye button to show or hide it.
/// Revealed, it wraps over 2-4 lines so the whole value is visible; hidden, it is a secure field
/// (iOS secure fields are single-line) with a character count underneath.
/// Use this for every password/token/secret field.
struct RevealableSecretField: View {
    let title: String
    @Binding var text: String
    @State private var revealed = false

    init(_ title: String, text: Binding<String>) {
        self.title = title
        self._text = text
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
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
            if !revealed && !text.isEmpty {
                Text("\(text.count) characters (tap the eye to see them all)").font(.caption2).foregroundStyle(.secondary)
            }
        }
    }
}
