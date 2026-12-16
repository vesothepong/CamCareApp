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
