import Foundation

/// How money, ratings and times read across the app.
enum Format {
    static func money(_ amount: Decimal, _ currency: String) -> String {
        currency == "KHR"
            ? amount.formatted(.number.precision(.fractionLength(0))) + " ៛"
            : amount.formatted(.currency(code: currency).locale(Locale(identifier: "en_US")))
    }

    static func rating(_ average: Decimal, count: Int) -> String {
        count == 0 ? String(localized: "New") : "\(average.formatted(.number.precision(.fractionLength(1)))) (\(count))"
    }

    static func response(_ minutes: Int?) -> String? {
        guard let minutes else { return nil }
        if minutes < 60 { return String(localized: "Replies in about \(max(minutes, 1)) min") }
        return String(localized: "Replies in about \(minutes / 60) h")
    }

    static func duration(_ minutes: Int?) -> String? {
        guard let minutes else { return nil }
        if minutes < 60 { return String(localized: "\(minutes) min") }
        return minutes % 60 == 0 ? String(localized: "\(minutes / 60) h") : String(localized: "\(minutes / 60) h \(minutes % 60) min")
    }

    /// The language the backend should answer in ("km" or "en").
    static var apiLanguage: String { AppLanguage.current.code }
}

/// Bookings happen in Phnom Penh, so times are always shown in Cambodia time, whatever the phone's time zone.
enum CambodiaTime {
    static let zone = TimeZone(identifier: "Asia/Phnom_Penh")!

    static var calendar: Calendar {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = zone
        return calendar
    }

    static func time(_ date: Date) -> String {
        date.formatted(Date.FormatStyle(locale: AppLanguage.current.locale, timeZone: zone).hour().minute())
    }

    static func day(_ date: Date) -> String {
        date.formatted(Date.FormatStyle(locale: AppLanguage.current.locale, timeZone: zone).weekday(.wide).day().month(.wide))
    }

    /// "Wed 30 Dec, 8:30 AM": the weekday helps when somebody has to say yes to another time.
    static func dayAndTime(_ date: Date) -> String {
        let day = date.formatted(Date.FormatStyle(locale: AppLanguage.current.locale, timeZone: zone).weekday(.abbreviated).day().month(.abbreviated))
        return "\(day), \(time(date))"
    }

    /// "Today, 10:30", "Yesterday, 18:05" or "21 Dec, 10:30": when an alert came, in a tight row.
    static func when(_ date: Date, now: Date = .now) -> String {
        let cal = calendar
        if cal.isDate(date, inSameDayAs: now) { return String(localized: "Today, \(time(date))") }
        if let yesterday = cal.date(byAdding: .day, value: -1, to: now), cal.isDate(date, inSameDayAs: yesterday) {
            return String(localized: "Yesterday, \(time(date))")
        }
        let day = date.formatted(Date.FormatStyle(locale: AppLanguage.current.locale, timeZone: zone).day().month(.abbreviated))
        return "\(day), \(time(date))"
    }

    /// "2026-12-18", the form the availability route takes.
    static func apiDate(_ date: Date) -> String {
        let c = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", c.year!, c.month!, c.day!)
    }
}

/// Phnom Penh's districts (khans), spelled as providers enter them, for the search filter.
extension Format {
    /// "About 2 km away"
    static func distance(_ km: Int?) -> String? {
        km.map { String(localized: "About \($0) km away") }
    }
}

enum PhnomPenh {
    static let districts = [
        "Boeng Keng Kang", "Chamkar Mon", "Chbar Ampov", "Chroy Changvar", "Dangkao", "Daun Penh",
        "Kambol", "Mean Chey", "Pou Senchey", "Prampir Makara", "Prek Pnov", "Russey Keo", "Sen Sok", "Toul Kork",
    ]
}
