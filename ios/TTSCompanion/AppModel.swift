import Foundation
import SwiftUI

@MainActor
final class AppModel: ObservableObject {
    @AppStorage("relayURLs") var relayURLsText = ""      // comma separated, e.g. http://spring:47900,http://laptop:47900
    @AppStorage("relayToken") var token = ""
    @Published var items: [Item] = []
    @Published var error: String?
    private var poller: Task<Void, Never>?

    var client: RelayClient? {
        let urls = RelayAddress.parse(relayURLsText)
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
