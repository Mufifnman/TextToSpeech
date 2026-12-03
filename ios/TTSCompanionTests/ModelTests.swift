import XCTest
@testable import TTSCompanion

final class ModelTests: XCTestCase {
    func testDecodesRelayItems() throws {
        let json = #"{"items":[{"id":"a","text":"Ship it?","source":"claude-code","window":null,"expectsReply":true,"createdAt":1764720000000,"status":"open","replies":[]}]}"#
        let list = try JSONDecoder().decode(ItemList.self, from: Data(json.utf8))
        XCTAssertEqual(list.items.first?.source, "claude-code")
        XCTAssertTrue(list.items[0].expectsReply)
    }
    func testClockIsTwelveHourWithAmPm() {
        let d = Date(timeIntervalSince1970: 0)
        var cal = Calendar(identifier: .gregorian); cal.timeZone = TimeZone.current
        let text = clockText(d)
        XCTAssertTrue(text.hasSuffix("AM") || text.hasSuffix("PM"), text)
    }

    func testAddressParsingTrimsSplitsAndAddsScheme() {
        let urls = RelayAddress.parse(" 192.168.2.80:47900 ,\nhttp://spring:47900;  \t192.168.1.225:47900\n")
        XCTAssertEqual(urls.map(\.absoluteString), ["http://192.168.2.80:47900", "http://spring:47900", "http://192.168.1.225:47900"])
        XCTAssertTrue(RelayAddress.parse("  \n ").isEmpty)
    }
    func testLocalNetworkHostDetection() {
        XCTAssertTrue(RelayAddress.isLocalNetworkHost("192.168.1.5"))
        XCTAssertTrue(RelayAddress.isLocalNetworkHost("spring"))
        XCTAssertTrue(RelayAddress.isLocalNetworkHost("mac.local"))
        XCTAssertFalse(RelayAddress.isLocalNetworkHost("example.com"))
        XCTAssertFalse(RelayAddress.isLocalNetworkHost("100.101.160.33"))
    }
    func testFailureMessagesNameEachAddress() {
        let url = URL(string: "http://192.168.2.80:47900")!
        XCTAssertTrue(AddressFailure.describe(URLError(.timedOut), url: url).line.hasPrefix("http://192.168.2.80:47900: timed out"))
        XCTAssertTrue(AddressFailure.describe(URLError(.cannotConnectToHost), url: url).reason.contains("refused"))
        XCTAssertTrue(AddressFailure.describe(URLError(.notConnectedToInternet), url: url).reason.contains("Local Network"))
        XCTAssertTrue(AddressFailure.describe(nil, status: 401, url: url).reason.contains("bad token"))
    }

    func testRowBuildsUrlWithDefaultAndCustomPort() {
        XCTAssertEqual(RelayRow(scheme: "http", host: " 192.168.2.80 ", port: "").url?.absoluteString, "http://192.168.2.80:47900")
        XCTAssertEqual(RelayRow(scheme: "https", host: "spring.local", port: "8443").url?.absoluteString, "https://spring.local:8443")
        XCTAssertNil(RelayRow(scheme: "http", host: "", port: "").url)
        XCTAssertNil(RelayRow(scheme: "ftp", host: "x", port: "1").url)
    }
    func testPortValidation() {
        XCTAssertEqual(RelayRow(host: "h", port: "").portValue, 47900)
        XCTAssertEqual(RelayRow(host: "h", port: "1").portValue, 1)
        XCTAssertEqual(RelayRow(host: "h", port: "65535").portValue, 65535)
        for bad in ["0", "65536", "abc", "-5", "47900x", "1.5"] { XCTAssertNil(RelayRow(host: "h", port: bad).portValue, bad) }
        XCTAssertNil(RelayRow(host: "h", port: "99999").url)
    }
    func testMigrationOfOldTextList() {
        let rows = RelayRow.migrate(fromText: "192.168.2.80:47900, http://spring:47900\nhttps://relay.example.com;mac.local")
        XCTAssertEqual(rows.map(\.host), ["192.168.2.80", "spring", "relay.example.com", "mac.local"])
        XCTAssertEqual(rows.map(\.scheme), ["http", "http", "https", "http"])
        XCTAssertEqual(rows.map(\.port), ["47900", "47900", "443", "80"])
        XCTAssertTrue(RelayRow.migrate(fromText: "  ").isEmpty)
    }
    func testRowsRoundTripThroughJson() {
        let rows = [RelayRow(scheme: "http", host: "a", port: "1"), RelayRow(scheme: "https", host: "b", port: "")]
        XCTAssertEqual(RelayRow.decode(RelayRow.encode(rows)), rows)
        XCTAssertNil(RelayRow.decode(""))
    }

    func testHostInputSplitter() {
        typealias H = RelayRow.HostInput
        XCTAssertEqual(RelayRow.splitHostInput("192.168.2.80"), H(scheme: nil, host: "192.168.2.80", port: nil))
        XCTAssertEqual(RelayRow.splitHostInput("spring.local:47900"), H(scheme: nil, host: "spring.local", port: "47900"))
        XCTAssertEqual(RelayRow.splitHostInput(" http://192.168.1.225:8080 "), H(scheme: "http", host: "192.168.1.225", port: "8080"))
        XCTAssertEqual(RelayRow.splitHostInput("HTTPS://relay"), H(scheme: "https", host: "relay", port: nil))
        XCTAssertEqual(RelayRow.splitHostInput("http://spring:47900/"), H(scheme: "http", host: "spring", port: "47900"))
        XCTAssertEqual(RelayRow.splitHostInput("https://host.example/path?x=1#y"), H(scheme: "https", host: "host.example", port: nil))
        XCTAssertEqual(RelayRow.splitHostInput("host:abc"), H(scheme: nil, host: "host", port: "abc"))
        XCTAssertEqual(RelayRow.splitHostInput("host:"), H(scheme: nil, host: "host", port: ""))
        XCTAssertEqual(RelayRow.splitHostInput("ftp://host:9"), H(scheme: nil, host: "host", port: "9"))
        // an invalid port is kept as text so the row shows its validation error
        XCTAssertNil(RelayRow(host: "host", port: "abc").url)
        XCTAssertNil(RelayRow(host: "host", port: "70000").url)
    }

    func testSecretViewWrapsAndAcceptsPasteInBothStates() {
        let long = String(repeating: "abcdef0123456789", count: 8)   // 128 chars: wraps at this width
        for secure in [true, false] {
            let v = SecretTextUIView()
            v.frame = CGRect(x: 0, y: 0, width: 220, height: 100)
            v.apply(text: "", secure: secure)
            XCTAssertEqual(v.isSecureTextEntry, secure)
            XCTAssertEqual(v.autocorrectionType, .no)
            XCTAssertEqual(v.autocapitalizationType, .none)
            v.insertText(long)                                     // same path as typing/pasting
            XCTAssertEqual(v.text, long)
            let oneLine = (v.font ?? .preferredFont(forTextStyle: .body)).lineHeight
            XCTAssertGreaterThan(v.sizeThatFits(CGSize(width: 220, height: CGFloat.greatestFiniteMagnitude)).height, oneLine * 3, "wraps (secure: \(secure))")
            XCTAssertLessThanOrEqual(v.fittingHeight(width: 220), oneLine * 4 + 16 + 0.5)
            XCTAssertGreaterThanOrEqual(v.fittingHeight(width: 220), oneLine * 2 + 16 - 0.5)
        }
    }
    func testSecretViewKeepsTextWhenMaskingToggles() {
        let v = SecretTextUIView()
        v.frame = CGRect(x: 0, y: 0, width: 220, height: 100)
        v.apply(text: "secret-token-123", secure: true)
        v.apply(text: "secret-token-123", secure: false)
        XCTAssertEqual(v.text, "secret-token-123")
        XCTAssertFalse(v.isSecureTextEntry)
        v.apply(text: "secret-token-123", secure: true)
        XCTAssertEqual(v.text, "secret-token-123")
        XCTAssertTrue(v.isSecureTextEntry)
        let short = SecretTextUIView(); short.frame = v.frame; short.apply(text: "x", secure: true)
        XCTAssertGreaterThanOrEqual(short.fittingHeight(width: 220), (short.font ?? .preferredFont(forTextStyle: .body)).lineHeight * 2)
    }

    func testTailscaleAddressesAreRecognisedAndNotCalledBlocked() {
        XCTAssertTrue(RelayAddress.isTailscaleHost("100.122.141.60"))
        XCTAssertTrue(RelayAddress.isTailscaleHost("100.64.0.1"))
        XCTAssertTrue(RelayAddress.isTailscaleHost("100.127.255.254"))
        XCTAssertFalse(RelayAddress.isTailscaleHost("100.63.0.1"))
        XCTAssertFalse(RelayAddress.isTailscaleHost("100.128.0.1"))
        XCTAssertFalse(RelayAddress.isTailscaleHost("192.168.1.5"))
        let url = URL(string: "http://100.122.141.60:47900")!
        let noNet = AddressFailure.describe(URLError(.notConnectedToInternet), url: url).reason
        XCTAssertTrue(noNet.contains("Tailscale"))
        XCTAssertFalse(noNet.contains("Local Network"))
        XCTAssertTrue(AddressFailure.describe(URLError(.timedOut), url: url).reason.contains("Tailscale"))
    }
}
