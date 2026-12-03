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

    /// True for Tailscale (CGNAT) addresses, 100.64.0.0/10. These travel over the VPN, not the local network.
    static func isTailscaleHost(_ host: String) -> Bool {
        let p = host.split(separator: ".").compactMap { Int($0) }
        return p.count == 4 && p[0] == 100 && (64...127).contains(p[1])
    }

    /// True for LAN-style hosts (private IPv4, .local, single-label names), where iOS needs the Local Network permission.
    static func isLocalNetworkHost(_ host: String) -> Bool {
        if host.hasSuffix(".local") || !host.contains(".") { return true }
        let p = host.split(separator: ".").compactMap { Int($0) }
        guard p.count == 4 else { return false }
        return p[0] == 10 || (p[0] == 172 && (16...31).contains(p[1])) || (p[0] == 192 && p[1] == 168) || (p[0] == 169 && p[1] == 254)
    }
}

/// One relay address, as edited in Settings: scheme + host + port. Rows are tried top to bottom.
struct RelayRow: Codable, Identifiable, Equatable {
    static let defaultPort = 47900
    static let schemes = ["http", "https"]

    var id = UUID()
    var scheme = "http"
    var host = ""
    var port = ""            // empty means the default port

    /// nil when the port text is not a valid number; the default port when empty.
    var portValue: Int? {
        let t = port.trimmingCharacters(in: .whitespaces)
        if t.isEmpty { return Self.defaultPort }
        guard t.allSatisfy(\.isNumber), let n = Int(t), (1...65535).contains(n) else { return nil }
        return n
    }
    var portIsValid: Bool { portValue != nil }

    var cleanHost: String { host.trimmingCharacters(in: .whitespacesAndNewlines) }

    /// The full URL, or nil while the row is incomplete or invalid.
    var url: URL? {
        guard !cleanHost.isEmpty, Self.schemes.contains(scheme), let port = portValue else { return nil }
        var c = URLComponents()
        c.scheme = scheme; c.host = cleanHost; c.port = port
        guard let u = c.url, u.host != nil else { return nil }
        return u
    }

    /// What was typed or pasted into the host field, split into parts.
    struct HostInput: Equatable {
        var scheme: String?   // only http or https; nil when none was given
        var host: String
        var port: String?     // raw text, so an invalid port still shows its validation error
    }

    /// Splits `host`, `host:port`, `http://host:port`, `https://host/path` and the like.
    /// Plain hostnames, .local names and IPv4 are handled; anything else is left as the host.
    static func splitHostInput(_ text: String) -> HostInput {
        var rest = text.trimmingCharacters(in: .whitespacesAndNewlines)
        var scheme: String?
        if let r = rest.range(of: "://") {
            let s = rest[..<r.lowerBound].lowercased()
            if schemes.contains(s) { scheme = s }
            rest = String(rest[r.upperBound...])
        }
        if let cut = rest.firstIndex(where: { "/?#".contains($0) }) { rest = String(rest[..<cut]) }
        if let at = rest.lastIndex(of: "@") { rest = String(rest[rest.index(after: at)...]) }   // drop user:pass@
        if !rest.hasPrefix("["), rest.filter({ $0 == ":" }).count == 1, let colon = rest.firstIndex(of: ":") {
            let host = String(rest[..<colon])
            let port = String(rest[rest.index(after: colon)...])
            return HostInput(scheme: scheme, host: host, port: port)
        }
        return HostInput(scheme: scheme, host: rest, port: nil)
    }

    /// Turns an old free-text address list (commas, lines, with or without scheme) into rows.
    /// An address with no port keeps its old meaning: port 80 for http, 443 for https.
    static func migrate(fromText text: String) -> [RelayRow] {
        RelayAddress.parse(text).compactMap { u in
            guard let host = u.host, let scheme = u.scheme?.lowercased(), schemes.contains(scheme) else { return nil }
            let port = u.port ?? (scheme == "https" ? 443 : 80)
            return RelayRow(scheme: scheme, host: host, port: String(port))
        }
    }

    static func encode(_ rows: [RelayRow]) -> String {
        (try? JSONEncoder().encode(rows)).flatMap { String(data: $0, encoding: .utf8) } ?? ""
    }
    static func decode(_ json: String) -> [RelayRow]? {
        guard !json.isEmpty, let d = json.data(using: .utf8) else { return nil }
        return try? JSONDecoder().decode([RelayRow].self, from: d)
    }
}

/// One address's outcome, in plain words.
struct AddressFailure {
    let address: String
    let reason: String
    var line: String { "\(address): \(reason)" }

    /// "(NSURLErrorDomain -1022)" style tag so the real error is never hidden behind friendly wording.
    static func rawTag(_ error: Error?) -> String {
        guard let e = error as NSError? else { return "" }
        var tag = "\(e.domain) \(e.code)"
        if let u = e.userInfo[NSUnderlyingErrorKey] as? NSError { tag += ", underlying \(u.domain) \(u.code)" }
        return " (\(tag))"
    }

    static func describe(_ error: Error?, status: Int? = nil, url: URL) -> AddressFailure {
        let f = describeFriendly(error, status: status, url: url)
        return AddressFailure(address: f.address, reason: f.reason + rawTag(error))
    }

    private static func describeFriendly(_ error: Error?, status: Int? = nil, url: URL) -> AddressFailure {
        let address = url.host.map { h in url.port.map { "\(url.scheme ?? "http")://\(h):\($0)" } ?? "\(url.scheme ?? "http")://\(h)" } ?? url.absoluteString
        if let status {
            switch status {
            case 401, 403: return AddressFailure(address: address, reason: "bad token (the relay rejected it)")
            case 404: return AddressFailure(address: address, reason: "reachable, but not a relay (HTTP 404)")
            default: return AddressFailure(address: address, reason: "relay answered HTTP \(status)")
            }
        }
        let local = RelayAddress.isLocalNetworkHost(url.host ?? "")
        let tailscale = RelayAddress.isTailscaleHost(url.host ?? "")
        guard let e = error as? URLError else { return AddressFailure(address: address, reason: error?.localizedDescription ?? "failed") }
        switch e.code {
        case .timedOut:
            if tailscale { return AddressFailure(address: address, reason: "timed out (is Tailscale connected on this phone, and is the relay machine online?)") }
            return AddressFailure(address: address, reason: local ? "timed out (wrong address, other network, or firewall)" : "timed out")
        case .cannotConnectToHost:
            return AddressFailure(address: address, reason: "refused (nothing listening on that port, or the relay is off)")
        case .cannotFindHost, .dnsLookupFailed:
            return AddressFailure(address: address, reason: "name not found (use an IP address or a .local name)")
        case .appTransportSecurityRequiresSecureConnection:
            return AddressFailure(address: address, reason: "blocked by App Transport Security (this build should allow plain http; reinstall the latest build)")
        case .notConnectedToInternet:
            if tailscale { return AddressFailure(address: address, reason: "no network path (is Tailscale connected on this phone?)") }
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

    private func request(_ base: URL, _ path: String, query: [URLQueryItem] = [], method: String = "GET", body: [String: Any]? = nil) -> URLRequest {
        var target = base.appendingPathComponent(path)
        if !query.isEmpty, var c = URLComponents(url: target, resolvingAgainstBaseURL: false) { c.queryItems = query; target = c.url ?? target }
        var r = URLRequest(url: target, timeoutInterval: 8)
        r.httpMethod = method
        r.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        if let body { r.setValue("application/json", forHTTPHeaderField: "Content-Type"); r.httpBody = try? JSONSerialization.data(withJSONObject: body) }
        return r
    }

    private func send(_ path: String, query: [URLQueryItem] = [], method: String = "GET", body: [String: Any]? = nil) async throws -> Data {
        var failures: [AddressFailure] = []
        for base in urls {
            do {
                let (data, resp) = try await session.data(for: request(base, path, query: query, method: method, body: body))
                if let h = resp as? HTTPURLResponse, h.statusCode >= 400 {
                    failures.append(.describe(nil, status: h.statusCode, url: base)); continue
                }
                return data
            } catch { failures.append(.describe(error, url: base)) }
        }
        throw RelayFailure(failures: failures)
    }

    /// Unread and read items together (`all=1`); the app splits them by status.
    func items() async throws -> [Item] {
        try JSONDecoder().decode(ItemList.self, from: try await send("v1/items", query: [URLQueryItem(name: "all", value: "1")])).items
    }
    /// The relay's current retention in hours (a replicated setting).
    func retentionHours() async throws -> Double? {
        struct Settings: Decodable { let retentionHours: Double? }
        return try JSONDecoder().decode(Settings.self, from: try await send("v1/settings")).retentionHours
    }
    func setRetention(hours: Int) async throws { _ = try await send("v1/settings", method: "PUT", body: ["retentionHours": hours]) }
    func reply(_ id: String, text: String) async throws { _ = try await send("v1/items/\(id)/reply", method: "POST", body: ["text": text, "by": "iphone"]) }
    func done(_ id: String) async throws { _ = try await send("v1/items/\(id)/done", method: "POST", body: ["by": "iphone"]) }
    func dismiss(_ id: String) async throws { _ = try await send("v1/items/\(id)/dismiss", method: "POST", body: ["by": "iphone"]) }
}
