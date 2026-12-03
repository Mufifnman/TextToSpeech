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
}
