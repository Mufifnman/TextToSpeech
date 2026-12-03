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

    func testTailscaleRowBuildsAndErrorsCarryRawCodes() {
        let row = RelayRow(scheme: "http", host: "100.122.141.60", port: "47900")
        XCTAssertEqual(row.url?.absoluteString, "http://100.122.141.60:47900")   // no pre-flight rejection of 100.x
        let url = row.url!
        let ats = AddressFailure.describe(URLError(.appTransportSecurityRequiresSecureConnection), url: url).reason
        XCTAssertTrue(ats.contains("NSURLErrorDomain -1022"), ats)
        XCTAssertTrue(AddressFailure.describe(URLError(.notConnectedToInternet), url: url).reason.contains("NSURLErrorDomain -1009"))
        XCTAssertTrue(AddressFailure.describe(URLError(.timedOut), url: url).reason.contains("NSURLErrorDomain -1001"))
        XCTAssertTrue(AddressFailure.describe(URLError(.secureConnectionFailed), url: url).reason.contains("-1200"))
        XCTAssertFalse(AddressFailure.describe(nil, status: 401, url: url).reason.contains("NSURLErrorDomain"))
    }
    /// The test host is the app, so this uses the app's real App Transport Security settings.
    func testAppAllowsPlainHttpToNonLocalHosts() async throws {
        var r = URLRequest(url: URL(string: "http://neverssl.com/")!, timeoutInterval: 15)
        r.httpMethod = "GET"
        do {
            _ = try await URLSession.shared.data(for: r)
        } catch let e as URLError {
            if e.code == .notConnectedToInternet || e.code == .timedOut || e.code == .cannotFindHost { throw XCTSkip("no internet here: \(e.code.rawValue)") }
            XCTAssertNotEqual(e.code, .appTransportSecurityRequiresSecureConnection, "ATS blocked plain http even with NSAllowsArbitraryLoads")
        }
    }
}
