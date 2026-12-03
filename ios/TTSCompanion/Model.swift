import Foundation

struct Reply: Codable, Equatable { let id: String; let text: String; let taken: Bool }

struct Item: Codable, Identifiable, Equatable {
    let id: String
    let text: String
    let source: String
    let window: String?
    let expectsReply: Bool
    let createdAt: Double
    let status: String
    let replies: [Reply]
    let handledAt: Double?        // set once the item was read to the end, answered or dismissed (anywhere)
    var createdDate: Date { Date(timeIntervalSince1970: createdAt / 1000) }
    var handledDate: Date? { handledAt.map { Date(timeIntervalSince1970: $0 / 1000) } }
    var isRead: Bool { status != "open" }
}

/// How long the relay (and so the phone) keeps handled items before deleting them.
enum RetentionOption: Int, CaseIterable, Identifiable {
    case hour = 1, sixHours = 6, day = 24, threeDays = 72, week = 168
    var id: Int { rawValue }
    var label: String {
        switch self {
        case .hour: return "1 hour"
        case .sixHours: return "6 hours"
        case .day: return "1 day"
        case .threeDays: return "3 days"
        case .week: return "7 days"
        }
    }
    static let `default` = RetentionOption.day
    /// The closest option for any hours value the relay reports.
    static func nearest(_ hours: Double) -> RetentionOption {
        allCases.min { abs(Double($0.rawValue) - hours) < abs(Double($1.rawValue) - hours) } ?? .default
    }
}

/// Splitting and searching the inbox. Pure functions so they can be tested.
enum InboxFilter {
    /// Unread first-come order (oldest first, as the relay sends them); read items newest-handled first.
    static func unread(_ items: [Item]) -> [Item] { items.filter { !$0.isRead } }
    static func read(_ items: [Item]) -> [Item] {
        items.filter(\.isRead).sorted { ($0.handledAt ?? $0.createdAt) > ($1.handledAt ?? $1.createdAt) }
    }

    /// Case-insensitive match on text, source, window and the shown times (for example "3:05 PM" or "Dec 3").
    static func matches(_ item: Item, query: String) -> Bool {
        let q = query.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if q.isEmpty { return true }
        var haystack = [item.text, item.source, item.window ?? "", timeText(item.createdDate)]
        if let h = item.handledDate { haystack.append(timeText(h)) }
        return haystack.contains { $0.lowercased().contains(q) }
    }
    static func search(_ items: [Item], query: String) -> [Item] { items.filter { matches($0, query: query) } }
}

/// 12-hour time for lists: "3:05 PM" today, "Dec 2, 3:05 PM" on other days. Never 24-hour.
func timeText(_ date: Date, now: Date = Date()) -> String {
    let cal = Calendar.current
    let f = DateFormatter()
    f.locale = Locale(identifier: "en_US_POSIX")
    f.dateFormat = cal.isDate(date, inSameDayAs: now) ? "h:mm a" : "MMM d, h:mm a"
    return f.string(from: date)
}

struct ItemList: Codable { let items: [Item] }

/// 12-hour time with AM/PM, never 24-hour (project rule).
func clockText(_ date: Date) -> String {
    let f = DateFormatter()
    f.locale = Locale(identifier: "en_US_POSIX")
    f.dateFormat = "h:mm a"
    return f.string(from: date)
}
