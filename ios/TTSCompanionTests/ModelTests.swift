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
}
