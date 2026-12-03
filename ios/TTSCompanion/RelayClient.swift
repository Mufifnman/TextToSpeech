import Foundation

/// Parses the relay address list: separated by commas, semicolons, spaces or newlines;
/// trims whitespace and adds http:// when a scheme is missing.
enum RelayAddress {
    static func parse(_ text: String) -> [URL] {
        let separators = CharacterSet(charactersIn: ",;").union(.whitespacesAndNewlines)
        return text.components(separatedBy: separators)
            .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
            .compactMap { raw in
                let withScheme = raw.contains("://") ? raw : "http://" + raw
                guard let url = URL(string: withScheme), url.host != nil else { return nil }
                return url
            }
    }

    /// True for LAN-style hosts (private IPv4, .local, single-label names), where iOS needs the Local Network permission.
    static func isLocalNetworkHost(_ host: String) -> Bool {
        if host.hasSuffix(".local") || !host.contains(".") { return true }
        let p = host.split(separator: ".").compactMap { Int($0) }
        guard p.count == 4 else { return false }
        return p[0] == 10 || (p[0] == 172 && (16...31).contains(p[1])) || (p[0] == 192 && p[1] == 168) || (p[0] == 169 && p[1] == 254)
    }
}

/// One address's outcome, in plain words.
struct AddressFailure {
    let address: String
    let reason: String
    var line: String { "\(address): \(reason)" }

    static func describe(_ error: Error?, status: Int? = nil, url: URL) -> AddressFailure {
        let address = url.host.map { h in url.port.map { "\(url.scheme ?? "http")://\(h):\($0)" } ?? "\(url.scheme ?? "http")://\(h)" } ?? url.absoluteString
        if let status {
            switch status {
            case 401, 403: return AddressFailure(address: address, reason: "bad token (the relay rejected it)")
            case 404: return AddressFailure(address: address, reason: "reachable, but not a relay (HTTP 404)")
            default: return AddressFailure(address: address, reason: "relay answered HTTP \(status)")
            }
        }
        let local = RelayAddress.isLocalNetworkHost(url.host ?? "")
        guard let e = error as? URLError else { return AddressFailure(address: address, reason: error?.localizedDescription ?? "failed") }
        switch e.code {
        case .timedOut:
            return AddressFailure(address: address, reason: local ? "timed out (wrong address, other network, or firewall)" : "timed out")
        case .cannotConnectToHost:
            return AddressFailure(address: address, reason: "refused (nothing listening on that port, or the relay is off)")
        case .cannotFindHost, .dnsLookupFailed:
            return AddressFailure(address: address, reason: "name not found (use an IP address or a .local name)")
        case .appTransportSecurityRequiresSecureConnection:
            return AddressFailure(address: address, reason: "blocked by App Transport Security (plain http only works for IP, .local or one-word names)")
        case .notConnectedToInternet:
            return AddressFailure(address: address, reason: local ? "blocked: Local Network permission is off for this app, or no network (iOS Settings > TTS Companion > Local Network)" : "no network connection")
        case .networkConnectionLost:
            return AddressFailure(address: address, reason: "connection dropped")
        default:
            return AddressFailure(address: address, reason: e.localizedDescription)
        }
    }
}

/// Thrown when no relay address answered; carries one line per address.
struct RelayFailure: LocalizedError {
    let failures: [AddressFailure]
    var summary: String { failures.map(\.line).joined(separator: "\n") }
    var errorDescription: String? { summary }
}

/// Talks to the relay (Tailscale/LAN). Tries each configured relay URL in order, so either machine alone is enough.
final class RelayClient {
    let urls: [URL]
    let token: String
    private let session: URLSession

    init(urls: [URL], token: String, session: URLSession = .shared) {
        self.urls = urls; self.token = token; self.session = session
    }

    private func request(_ base: URL, _ path: String, method: String = "GET", body: [String: Any]? = nil) -> URLRequest {
        var r = URLRequest(url: base.appendingPathComponent(path), timeoutInterval: 8)
        r.httpMethod = method
        r.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        if let body { r.setValue("application/json", forHTTPHeaderField: "Content-Type"); r.httpBody = try? JSONSerialization.data(withJSONObject: body) }
        return r
    }

    private func send(_ path: String, method: String = "GET", body: [String: Any]? = nil) async throws -> Data {
        var failures: [AddressFailure] = []
        for base in urls {
            do {
                let (data, resp) = try await session.data(for: request(base, path, method: method, body: body))
                if let h = resp as? HTTPURLResponse, h.statusCode >= 400 {
                    failures.append(.describe(nil, status: h.statusCode, url: base)); continue
                }
                return data
            } catch { failures.append(.describe(error, url: base)) }
        }
        throw RelayFailure(failures: failures)
    }

    func items() async throws -> [Item] {
        try JSONDecoder().decode(ItemList.self, from: try await send("v1/items")).items
    }
    func reply(_ id: String, text: String) async throws { _ = try await send("v1/items/\(id)/reply", method: "POST", body: ["text": text, "by": "iphone"]) }
    func done(_ id: String) async throws { _ = try await send("v1/items/\(id)/done", method: "POST", body: ["by": "iphone"]) }
    func dismiss(_ id: String) async throws { _ = try await send("v1/items/\(id)/dismiss", method: "POST", body: ["by": "iphone"]) }
}
