import Foundation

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
        var last: Error = URLError(.cannotConnectToHost)
        for base in urls {
            do {
                let (data, resp) = try await session.data(for: request(base, path, method: method, body: body))
                if let h = resp as? HTTPURLResponse, h.statusCode >= 400 { last = URLError(.badServerResponse); continue }
                return data
            } catch { last = error }
        }
        throw last
    }

    func items() async throws -> [Item] {
        try JSONDecoder().decode(ItemList.self, from: try await send("v1/items")).items
    }
    func reply(_ id: String, text: String) async throws { _ = try await send("v1/items/\(id)/reply", method: "POST", body: ["text": text, "by": "iphone"]) }
    func done(_ id: String) async throws { _ = try await send("v1/items/\(id)/done", method: "POST", body: ["by": "iphone"]) }
    func dismiss(_ id: String) async throws { _ = try await send("v1/items/\(id)/dismiss", method: "POST", body: ["by": "iphone"]) }
}
