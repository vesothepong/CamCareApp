import Foundation
import Testing
@testable import CamCare

/// Run with ⌘U in Xcode.
struct PhoneInputTests {
    @Test(arguments: [
        ("012 345 678", "+85512345678"),
        ("+855 12 345 678", "+85512345678"),
        ("855 97 123 4567", "+855971234567"),
        ("097-123-4567", "+855971234567"),
    ])
    func acceptsCambodianMobileNumbers(typed: String, expected: String) {
        #expect(PhoneInput.normalized(typed) == expected)
    }

    @Test(arguments: ["", "123", "012 34", "012 345 678 901"])
    func refusesNumbersThatCannotBeCambodianMobiles(typed: String) {
        #expect(PhoneInput.normalized(typed) == nil)
    }
}

struct DateParsingTests {
    @Test func readsDotNetDatesWithSevenDecimals() throws {
        let date = try #require(JSONCoding.parseDate("2026-12-16T01:23:45.1234567+00:00"))
        #expect(date.timeIntervalSince1970.truncatingRemainder(dividingBy: 60) > 45.12)
    }

    @Test func readsDatesWithoutDecimalsAndWithOffsets() {
        #expect(JSONCoding.parseDate("2026-12-16T01:23:45Z") != nil)
        #expect(JSONCoding.parseDate("2026-12-16T08:23:45+07:00") == JSONCoding.parseDate("2026-12-16T01:23:45Z"))
    }

    @Test func refusesText() {
        #expect(JSONCoding.parseDate("tomorrow") == nil)
    }
}

struct FormatTests {
    @Test func money() {
        #expect(Format.money(25, "USD") == "$25.00")
        #expect(Format.money(100000, "KHR").hasSuffix("៛"))
    }

    @Test func ratingShowsNewWithoutReviews() {
        #expect(Format.rating(0, count: 0) == "New")
        #expect(Format.rating(4.75, count: 12) == "4.8 (12)")
    }

    @Test func responseAndDuration() {
        #expect(Format.response(nil) == nil)
        #expect(Format.response(25) == "Replies in about 25 min")
        #expect(Format.duration(90) == "1 h 30 min")
    }

    @Test func providerListDecodesTheBackendAnswer() throws {
        let json = """
        {"items":[{"providerId":"0193b7a2-0000-7000-8000-000000000001","businessName":"Sokha Clean","ratingAvg":4.5,"ratingCount":3,
        "fromPrice":25.00,"currency":"USD","serviceCount":2,"avgResponseMinutes":null}],"total":1,"page":1,"pageSize":20}
        """
        let page = try JSONCoding.decoder.decode(ProviderPage.self, from: Data(json.utf8))
        #expect(page.items.first?.businessName == "Sokha Clean" && page.items.first?.fromPrice == 25)
    }
}

struct CambodiaTimeTests {
    @Test func datesAndTimesAreInPhnomPenhTime() throws {
        // 18:30 UTC is already the next day in Phnom Penh (UTC+7).
        let date = try #require(JSONCoding.parseDate("2026-12-17T18:30:00Z"))
        #expect(CambodiaTime.apiDate(date) == "2026-12-18")
        #expect(CambodiaTime.time(date).contains("1:30"))
    }

    @Test func slotsDecode() throws {
        let json = #"[{"start":"2026-12-18T09:00:00+07:00","end":"2026-12-18T10:00:00+07:00"}]"#
        let slots = try JSONCoding.decoder.decode([Slot].self, from: Data(json.utf8))
        #expect(slots.first.map { $0.end.timeIntervalSince($0.start) } == 3600)
    }
}
