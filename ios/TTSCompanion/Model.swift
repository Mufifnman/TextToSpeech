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
    var createdDate: Date { Date(timeIntervalSince1970: createdAt / 1000) }
}

struct ItemList: Codable { let items: [Item] }

/// 12-hour time with AM/PM, never 24-hour (project rule).
func clockText(_ date: Date) -> String {
    let f = DateFormatter()
    f.locale = Locale(identifier: "en_US_POSIX")
    f.dateFormat = "h:mm a"
    return f.string(from: date)
}
