import SwiftUI
import UIKit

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

/// UIKit text view used for secrets: wraps over several lines in both states, masks with dots when `secure`,
/// accepts typing and paste, and never autocorrects or capitalizes.
final class SecretTextUIView: UITextView {
    static let minLines = 2, maxLines = 4

    init() {
        super.init(frame: .zero, textContainer: nil)
        font = .preferredFont(forTextStyle: .body)
        adjustsFontForContentSizeCategory = true
        backgroundColor = .clear
        textContainerInset = UIEdgeInsets(top: 8, left: 0, bottom: 8, right: 0)
        textContainer.lineFragmentPadding = 0
        autocapitalizationType = .none
        autocorrectionType = .no
        spellCheckingType = .no
        smartQuotesType = .no
        smartDashesType = .no
        smartInsertDeleteType = .no
        keyboardType = .asciiCapable
        isScrollEnabled = true
    }
    required init?(coder: NSCoder) { fatalError("not used") }

    /// Keeps the real text; only the masking changes. Preserves the caret across the switch.
    func apply(text newText: String, secure: Bool) {
        if text != newText { text = newText }
        if isSecureTextEntry != secure {
            let range = selectedRange
            isSecureTextEntry = secure
            // UIKit does not redraw an existing text view when masking flips; reassign the text.
            let current = text ?? ""
            text = ""
            text = current
            selectedRange = range
        }
    }

    /// Height for the width, clamped to 2...4 lines.
    func fittingHeight(width: CGFloat) -> CGFloat {
        let lineHeight = (font ?? .preferredFont(forTextStyle: .body)).lineHeight
        let inset = textContainerInset.top + textContainerInset.bottom
        let low = lineHeight * CGFloat(Self.minLines) + inset
        let high = lineHeight * CGFloat(Self.maxLines) + inset
        let content = sizeThatFits(CGSize(width: width, height: .greatestFiniteMagnitude)).height
        return min(max(content, low), high)
    }
}

struct SecretTextView: UIViewRepresentable {
    @Binding var text: String
    let secure: Bool

    func makeCoordinator() -> Coordinator { Coordinator(self) }
    func makeUIView(context: Context) -> SecretTextUIView {
        let v = SecretTextUIView()
        v.delegate = context.coordinator
        v.apply(text: text, secure: secure)
        return v
    }
    func updateUIView(_ v: SecretTextUIView, context: Context) {
        context.coordinator.parent = self
        v.apply(text: text, secure: secure)
    }
    func sizeThatFits(_ proposal: ProposedViewSize, uiView: SecretTextUIView, context: Context) -> CGSize? {
        let width = proposal.width ?? 280
        return CGSize(width: width, height: uiView.fittingHeight(width: width))
    }

    final class Coordinator: NSObject, UITextViewDelegate {
        var parent: SecretTextView
        init(_ parent: SecretTextView) { self.parent = parent }
        func textViewDidChange(_ textView: UITextView) {
            if parent.text != textView.text { parent.text = textView.text }
        }
    }
}

/// A secret field that is hidden by default, with an eye button to show or hide it.
/// Both states wrap over 2-4 lines (dots when hidden, plain text when shown), so the whole length is visible.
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
        HStack(alignment: .top) {
            ZStack(alignment: .topLeading) {
                SecretTextView(text: $text, secure: !revealed)
                if text.isEmpty {
                    Text(title).foregroundStyle(.tertiary).padding(.top, 8).allowsHitTesting(false)
                }
            }
            Button { revealed.toggle() } label: {
                Image(systemName: revealed ? "eye.slash" : "eye")
            }
            .buttonStyle(.borderless)
            .padding(.top, 8)
            .accessibilityLabel(revealed ? "Hide \(title)" : "Show \(title)")
        }
    }
}
