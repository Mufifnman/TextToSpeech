import SwiftUI
import UIKit

struct ContentView: View {
    @EnvironmentObject var model: AppModel
    @StateObject private var speaker = Speaker()
    @StateObject private var dictation = Dictation()
    @State private var replying: Item?
    @State private var showSettings = ProcessInfo.processInfo.arguments.contains("-ShowSettings")  // lets tests and screenshots open Settings directly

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
            Section("Token") { RevealableSecretField("Token", text: $model.token) }
            if let e = model.error { Section("Last connection result") { Text(e).font(.caption).textSelection(.enabled) } }
        }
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

/// Dots for a hidden secret: one per character, so the length is visible and no character of the secret is.
enum SecretMask {
    static func dots(for secret: String) -> String { String(repeating: "\u{2022}", count: secret.count) }
}

/// A secret field that is hidden by default, with an eye button to show or hide it.
/// Hidden: a real SecureField (iOS masks it) with a wrapped line of dots under it showing the length.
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
                Text(SecretMask.dots(for: text))
                    .font(.footnote).foregroundStyle(.secondary)
                    .lineLimit(4).accessibilityHidden(true)
            }
        }
    }
}
