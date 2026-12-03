import Foundation
import SwiftUI

@MainActor
final class AppModel: ObservableObject {
    @AppStorage("relayURLs") var relayURLsText = ""      // legacy free-text list; migrated into relayRowsJSON on first launch
    @AppStorage("relayRowsJSON") var relayRowsJSON = ""  // JSON array of RelayRow
    @AppStorage("relayToken") var token = ""
    @Published var items: [Item] = []
    @Published var error: String?
    private var poller: Task<Void, Never>?

    /// The editable address rows. Reads the saved JSON; if there is none yet, migrates the legacy text list.
    var rows: [RelayRow] {
        get {
            if let saved = RelayRow.decode(relayRowsJSON) { return saved }
            return RelayRow.migrate(fromText: relayURLsText)
        }
        set { relayRowsJSON = RelayRow.encode(newValue) }
    }

    var client: RelayClient? {
        let urls = rows.compactMap(\.url)
        return urls.isEmpty || token.isEmpty ? nil : RelayClient(urls: urls, token: token)
    }

    func startPolling() {
        poller?.cancel()
        poller = Task { [weak self] in
            while !Task.isCancelled {
                await self?.refresh()
                try? await Task.sleep(nanoseconds: 3_000_000_000)
            }
        }
    }
    func refresh() async {
        guard let c = client else { error = "Set the relay address and token in Settings."; return }
        do { items = try await c.items(); error = nil } catch {
            let detail = (error as? RelayFailure)?.summary ?? error.localizedDescription
            self.error = "Relay unreachable. Retrying.\n" + detail
        }
    }
    func reply(_ item: Item, text: String) async { try? await client?.reply(item.id, text: text); await refresh() }
    func done(_ item: Item) async { try? await client?.done(item.id); await refresh() }
    func dismiss(_ item: Item) async { try? await client?.dismiss(item.id); await refresh() }
}
