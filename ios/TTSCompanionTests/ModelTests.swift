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

    private func v(_ id: String, _ name: String, _ lang: String, _ q: Int, novelty: Bool = false) -> VoiceInfo {
        VoiceInfo(id: id, name: name, language: lang, quality: q, isNovelty: novelty)
    }
    func testBestVoicePrefersPremiumThenEnhancedThenDefault() {
        let all = [v("a", "Alex", "en-US", 1), v("b", "Ava", "en-US", 3), v("c", "Evan", "en-US", 2), v("d", "Daniel", "en-GB", 3)]
        XCTAssertEqual(VoiceCatalog.best(all, deviceLanguage: "en-US")?.id, "b")           // premium, exact region wins over en-GB premium
        XCTAssertEqual(VoiceCatalog.best(Array(all.filter { $0.id != "b" && $0.id != "d" }), deviceLanguage: "en-US")?.id, "c")
        XCTAssertEqual(VoiceCatalog.best([all[0]], deviceLanguage: "en-US")?.id, "a")
        XCTAssertNil(VoiceCatalog.best([], deviceLanguage: "en-US"))
    }
    func testBestVoiceSkipsNoveltyAndFallsBackToEnglish() {
        let all = [v("n", "Bad News", "en-US", 3, novelty: true), v("e", "Samantha", "en-US", 1), v("f", "Thomas", "fr-FR", 3)]
        XCTAssertEqual(VoiceCatalog.best(all, deviceLanguage: "en-US")?.id, "e")
        XCTAssertEqual(VoiceCatalog.best(all, deviceLanguage: "fr-FR")?.id, "f")            // device language wins when voices exist
        XCTAssertEqual(VoiceCatalog.best(all, deviceLanguage: "de-DE")?.id, "e")            // no German: English fallback
    }
    func testVoiceListIsEnglishOnlyBestFirstWithLabels() {
        let all = [v("a", "Zoe", "en-US", 1), v("b", "Ava", "en-AU", 3), v("c", "Eddy", "fr-FR", 3), v("d", "Aaron", "en-US", 1)]
        let list = VoiceCatalog.voices(all)
        XCTAssertEqual(list.map(\.id), ["b", "d", "a"])
        XCTAssertEqual(list[0].label, "Ava (Premium, en-AU)")
        XCTAssertEqual(list[1].qualityLabel, "Default")
    }
    func testSavedVoiceIsUsedOnlyWhileInstalled() {
        let all = [v("a", "Alex", "en-US", 1), v("b", "Ava", "en-US", 3)]
        XCTAssertEqual(VoiceCatalog.resolve(savedId: "a", all, deviceLanguage: "en-US")?.id, "a")
        XCTAssertEqual(VoiceCatalog.resolve(savedId: "gone", all, deviceLanguage: "en-US")?.id, "b")
        XCTAssertEqual(VoiceCatalog.resolve(savedId: "", all, deviceLanguage: "en-US")?.id, "b")
    }
    func testSpeechRateIsClamped() {
        XCTAssertEqual(SpeechSettings.clampedRate(0.0), 0.3)
        XCTAssertEqual(SpeechSettings.clampedRate(1.0), 0.65)
        XCTAssertEqual(SpeechSettings.clampedRate(0.5), 0.5)
    }
    func testInstalledVoicesIncludeAtLeastOneEnglishVoiceOnThisDevice() {
        XCTAssertFalse(VoiceCatalog.voices(VoiceCatalog.installed()).isEmpty)
    }

    func testAutomaticPrefersSamanthaOrNickyOverRoboticVoicesWhenNothingBetterIsInstalled() {
        let all = [
            v("com.apple.ttsbundle.siri_Aaron_en-US_compact", "Aaron", "en-US", 1),
            v("com.apple.eloquence.en-US.Eddy", "Eddy", "en-US", 1),
            v("com.apple.speech.synthesis.voice.Fred", "Fred", "en-US", 1),
            v("com.apple.ttsbundle.siri_Nicky_en-US_compact", "Nicky", "en-US", 1),
            v("com.apple.voice.compact.en-US.Samantha", "Samantha", "en-US", 1),
        ]
        XCTAssertEqual(VoiceCatalog.best(all, deviceLanguage: "en-US")?.name, "Samantha")
        XCTAssertEqual(VoiceCatalog.best(all.filter { $0.name != "Samantha" }, deviceLanguage: "en-US")?.name, "Nicky")
        let noPreferred = all.filter { $0.name != "Samantha" && $0.name != "Nicky" }
        XCTAssertEqual(VoiceCatalog.best(noPreferred, deviceLanguage: "en-US")?.name, "Aaron")     // ordinary beats eloquence and Fred
        XCTAssertEqual(VoiceCatalog.best(noPreferred.filter { $0.name != "Aaron" }, deviceLanguage: "en-US")?.name, "Eddy")  // robotic only as last resort
    }
    func testPremiumStillBeatsPreferredNames() {
        let all = [v("com.apple.voice.compact.en-US.Samantha", "Samantha", "en-US", 1), v("com.apple.voice.premium.en-US.Zoe", "Zoe", "en-US", 3)]
        XCTAssertEqual(VoiceCatalog.best(all, deviceLanguage: "en-US")?.name, "Zoe")
    }

    private func item(_ id: String, _ text: String, source: String = "claude-code", status: String = "open", created: Double = 1_764_720_000_000, handled: Double? = nil) -> Item {
        let json = #"{"id":"\#(id)","text":"\#(text)","source":"\#(source)","window":null,"expectsReply":false,"createdAt":\#(created),"status":"\#(status)","replies":[]\#(handled.map { ",\"handledAt\":\($0)" } ?? "")}"#
        return try! JSONDecoder().decode(Item.self, from: Data(json.utf8))
    }
    func testItemsSplitIntoUnreadAndReadByStatusAndReadIsNewestHandledFirst() {
        let all = [item("a", "one"), item("b", "two", status: "done", handled: 1_000), item("c", "three", status: "dismissed", handled: 3_000), item("d", "four", status: "done", handled: 2_000)]
        XCTAssertEqual(InboxFilter.unread(all).map(\.id), ["a"])
        XCTAssertEqual(InboxFilter.read(all).map(\.id), ["c", "d", "b"])
        XCTAssertTrue(all[1].isRead); XCTAssertFalse(all[0].isRead)
        XCTAssertNil(all[0].handledDate)
    }
    func testSearchMatchesTextSourceWindowAndTimeAcrossUnreadAndRead() {
        let a = item("a", "Deploy finished", source: "claude-code")
        let b = item("b", "Tests green", source: "build-bot", status: "done", handled: 1_764_720_000_000)
        let all = [a, b]
        XCTAssertEqual(InboxFilter.search(all, query: "deploy").map(\.id), ["a"])
        XCTAssertEqual(InboxFilter.search(all, query: "BUILD").map(\.id), ["b"])             // source, any case
        XCTAssertEqual(InboxFilter.search(all, query: "  ").count, 2)                          // blank query: everything
        XCTAssertEqual(InboxFilter.search(all, query: "zzz").count, 0)
        let when = timeText(a.createdDate)                                                     // the time as shown
        XCTAssertEqual(InboxFilter.search(all, query: when).count, 2)                          // both share that time
        XCTAssertEqual(InboxFilter.search(all, query: String(when.prefix(4))).isEmpty, false)
    }
    func testTimesAreTwelveHourWithAmPmAndDateOnOtherDays() {
        var c = DateComponents(); c.year = 2026; c.month = 12; c.day = 3; c.hour = 15; c.minute = 5
        let afternoon = Calendar.current.date(from: c)!
        XCTAssertEqual(timeText(afternoon, now: afternoon), "3:05 PM")
        XCTAssertEqual(timeText(afternoon, now: afternoon.addingTimeInterval(3 * 86_400)), "Dec 3, 3:05 PM")
        c.hour = 0; c.minute = 7
        XCTAssertEqual(timeText(Calendar.current.date(from: c)!, now: Calendar.current.date(from: c)!), "12:07 AM")
        for d in [afternoon, afternoon.addingTimeInterval(86_400 * 5)] { XCTAssertTrue(timeText(d).hasSuffix("AM") || timeText(d).hasSuffix("PM")) }
    }
    func testRetentionOptionsAndNearestMatch() {
        XCTAssertEqual(RetentionOption.allCases.map(\.rawValue), [1, 6, 24, 72, 168])
        XCTAssertEqual(RetentionOption.allCases.map(\.label), ["1 hour", "6 hours", "1 day", "3 days", "7 days"])
        XCTAssertEqual(RetentionOption.default, .day)
        XCTAssertEqual(RetentionOption.nearest(24), .day)
        XCTAssertEqual(RetentionOption.nearest(5), .sixHours)
        XCTAssertEqual(RetentionOption.nearest(1000), .week)
    }

    func testVoiceSettingsLinkCandidatesAreValidUniqueAndOrderedChosenFirst() {
        let all = VoiceSettingsLinks.PERSONAL_BUILD_ONLY_candidates
        XCTAssertGreaterThanOrEqual(all.count, 5)
        XCTAssertEqual(Set(all).count, all.count)
        XCTAssertEqual(VoiceSettingsLinks.candidates.count, all.count, "every candidate must parse as a URL")
        XCTAssertTrue(all.allSatisfy { $0.hasPrefix("App-Prefs:") || $0.hasPrefix("prefs:") })
        XCTAssertEqual(VoiceSettingsLinks.tryOrder(chosen: 2).first, 2)
        XCTAssertEqual(VoiceSettingsLinks.tryOrder(chosen: 2).sorted(), Array(all.indices))
        XCTAssertEqual(VoiceSettingsLinks.tryOrder(chosen: 99).first, all.count - 1)   // clamped
        XCTAssertEqual(VoiceSettingsLinks.tryOrder(chosen: -4).first, 0)
    }
}
