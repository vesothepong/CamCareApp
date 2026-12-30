import Foundation
import UIKit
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

struct BookingTests {
    @Test func bookingDecodesWithLabelsAndStatus() throws {
        let json = """
        {"id":"0193b7a2-0000-7000-8000-000000000010","code":"CC-1003","status":"payment_pending","bookingType":"quote_based",
        "serviceId":"0193b7a2-0000-7000-8000-000000000011","customerId":"0193b7a2-0000-7000-8000-000000000012",
        "providerId":"0193b7a2-0000-7000-8000-000000000013","addressLine":"St 51","addressDistrict":"Daun Penh",
        "problemDescription":null,"scheduledStart":"2026-12-18T09:00:00+07:00","scheduledEnd":"2026-12-18T11:00:00+07:00",
        "total":75.00,"currency":"USD","commissionAmount":null,"providerEarnings":null,"cancelReason":null,
        "createdAt":"2026-12-16T01:00:00.1234567+00:00","statusChangedAt":"2026-12-16T01:05:00+00:00",
        "serviceTitle":"AC repair","otherPartyName":"Sokha Cool Air"}
        """
        let booking = try JSONCoding.decoder.decode(Booking.self, from: Data(json.utf8))
        #expect(booking.status == .paymentPending && booking.status.customerCanCancel && !booking.status.isPast)
        #expect(booking.serviceTitle == "AC repair" && booking.total == 75)
    }

    @Test @MainActor func aTimeAlreadyAskedForCannotBePickedAgain() throws {
        func service(_ type: BookingType) -> ServiceInfo {
            ServiceInfo(id: UUID(), providerId: UUID(), categoryId: UUID(), title: "AC cleaning", description: nil,
                        bookingType: type, basePrice: 15, currency: "USD", durationMinutes: 120)
        }
        let nine = try #require(CambodiaTime.calendar.date(bySettingHour: 9, minute: 0, second: 0, of: .now))
        func slot(_ hours: Double) -> Slot { Slot(start: nine + hours * 3600, end: nine + (hours + 2) * 3600) }
        func booking(_ s: ServiceInfo, _ status: BookingStatus, _ time: Slot?, provider: UUID? = nil) -> Booking {
            Booking(id: UUID(), code: "CC-1001", status: status, bookingType: s.bookingType, serviceId: s.id, providerId: provider ?? s.providerId,
                    addressLine: nil, addressDistrict: "Daun Penh", problemDescription: nil, scheduledStart: time?.start, scheduledEnd: time?.end,
                    total: nil, currency: "USD", cancelReason: nil, createdAt: .now, statusChangedAt: .now)
        }

        let fixed = service(.fixedPrice)
        let model = BookingFormModel(service: fixed)
        model.selectedSlot = slot(1)
        model.keepMine([booking(fixed, .requested, slot(0))])
        #expect(model.selectedSlot == nil && model.myBooking(at: slot(1)) != nil) // 10:00 runs into 9:00–11:00
        #expect(model.myBooking(at: slot(2)) == nil && model.sameRequest == nil && model.mineOnDay.count == 1)
        model.keepMine([booking(fixed, .cancelled, slot(0)), booking(fixed, .requested, slot(0), provider: UUID())])
        #expect(model.mine.isEmpty)

        let quote = service(.quoteBased)
        let visit = BookingFormModel(service: quote)
        visit.keepMine([booking(quote, .quoted, nil)])
        #expect(visit.sameRequest != nil)
        visit.keepMine([booking(quote, .paid, nil)])
        #expect(visit.sameRequest == nil)
        visit.problem = "  "
        #expect(!visit.hasProblem)
        visit.problem = "The AC drips"
        #expect(visit.hasProblem)
    }

    @Test func unknownStatusesDoNotBreakTheApp() throws {
        let status = try JSONDecoder().decode(BookingStatus.self, from: Data(#""something_new""#.utf8))
        #expect(status == .unknown)
    }

    @Test @MainActor func aRequestThatEndedCanBeSentAgainWithoutWritingItAgain() async throws {
        func booking(_ status: String, _ reason: String) throws -> Booking {
            let json = """
            {"id":"0193b7a2-0000-7000-8000-000000000010","code":"CC-1064","status":"\(status)","bookingType":"quote_based",
            "serviceId":"0193b7a2-0000-7000-8000-000000000011","providerId":"0193b7a2-0000-7000-8000-000000000013","problemDescription":"The AC drips",
            "addressDistrict":"Toul Kork","currency":"USD","cancelReason":"\(reason)","createdAt":"2026-12-16T01:00:00Z","statusChangedAt":"2026-12-16T01:05:00Z"}
            """
            return try JSONCoding.decoder.decode(Booking.self, from: Data(json.utf8))
        }
        let taken = try booking("declined", "The provider took another booking for this time.")
        #expect(taken.timeWasTaken && taken.endedByProvider)
        let unpaid = try booking("expired", "The payment was not completed in time.")
        #expect(unpaid.wasNotPaid && !unpaid.endedByProvider)
        #expect(try !booking("declined", "No tools").timeWasTaken)

        func service(_ category: UUID) -> ServiceInfo {
            ServiceInfo(id: UUID(), providerId: UUID(), categoryId: category, title: "AC repair", description: nil,
                        bookingType: .quoteBased, basePrice: nil, currency: "USD", durationMinutes: 120)
        }
        let category = UUID()
        let store = RequestDraftStore()
        await store.keep(taken, categoryId: category)
        let sameWork = service(category)
        let draft = try #require(store.draft(for: sameWork))
        #expect(store.draft(for: service(UUID())) == nil)
        let model = BookingFormModel(service: sameWork)
        model.fill(from: draft)
        #expect(model.problem == "The AC drips" && model.usedDraft)
        model.problem = "Something else"
        model.fill(from: draft)
        #expect(model.problem == "Something else")
    }

    @Test func aPriceComesBeforeThePaymentAndTheJob() throws {
        func journey(_ type: String, _ status: String) throws -> BookingJourney? {
            let json = """
            {"id":"0193b7a2-0000-7000-8000-000000000010","code":"CC-1064","status":"\(status)","bookingType":"\(type)",
            "serviceId":"0193b7a2-0000-7000-8000-000000000011","providerId":"0193b7a2-0000-7000-8000-000000000013",
            "addressDistrict":"Toul Kork","currency":"USD","createdAt":"2026-12-16T01:00:00Z","statusChangedAt":"2026-12-16T01:05:00Z"}
            """
            return BookingJourney(try JSONCoding.decoder.decode(Booking.self, from: Data(json.utf8)))
        }
        #expect(try journey("quote_based", "requested")?.current == 1)
        #expect(try journey("quote_based", "requested")?.steps[1] == "Price")
        #expect(try journey("quote_based", "quoted")?.current == 1)
        #expect(try journey("quote_based", "payment_pending")?.current == 2)
        #expect(try journey("quote_based", "paid")?.current == 3)
        #expect(try journey("quote_based", "completed")?.isFinished == true)
        #expect(try journey("fixed_price", "requested")?.current == 1)
        #expect(try journey("fixed_price", "payment_pending")?.current == 2)
        #expect(try journey("fixed_price", "completed")?.isFinished == true)
        #expect(try journey("fixed_price", "paid")?.steps.count == 5)
    }

    @Test func otherProvidersAreOfferedOnlyWhenTheProviderEndedIt() throws {
        func ended(_ status: String, byProvider: Bool?) throws -> Booking {
            let json = """
            {"id":"0193b7a2-0000-7000-8000-000000000010","code":"CC-1059","status":"\(status)","bookingType":"fixed_price",
            "serviceId":"0193b7a2-0000-7000-8000-000000000011","providerId":"0193b7a2-0000-7000-8000-000000000013",
            "addressDistrict":"Toul Kork","currency":"USD","createdAt":"2026-12-16T01:00:00Z","statusChangedAt":"2026-12-16T01:05:00Z",
            "cancelledByProvider":\(byProvider.map { String($0) } ?? "null")}
            """
            return try JSONCoding.decoder.decode(Booking.self, from: Data(json.utf8))
        }
        #expect(try ended("cancelled", byProvider: true).endedByProvider)
        #expect(try ended("declined", byProvider: nil).endedByProvider)
        #expect(try !ended("cancelled", byProvider: false).endedByProvider)
        #expect(try !ended("cancelled", byProvider: nil).endedByProvider)
    }

    @Test func labelsSurviveAnActionAnswer() throws {
        let json = """
        {"id":"0193b7a2-0000-7000-8000-000000000010","code":"CC-1003","status":"cancelled","bookingType":"fixed_price",
        "serviceId":"0193b7a2-0000-7000-8000-000000000011","providerId":"0193b7a2-0000-7000-8000-000000000013",
        "addressDistrict":"Daun Penh","currency":"USD","createdAt":"2026-12-16T01:00:00Z","statusChangedAt":"2026-12-16T01:05:00Z"}
        """
        var old = try JSONCoding.decoder.decode(Booking.self, from: Data(json.utf8))
        old.serviceTitle = "Standard clean"
        var fresh = old
        fresh.serviceTitle = nil
        #expect(fresh.keepingLabels(of: old).serviceTitle == "Standard clean")
    }
}

@MainActor
struct PaymentTests {
    private let json = """
    {"id":"0193b7a2-0000-7000-8000-000000000020","bookingId":"0193b7a2-0000-7000-8000-000000000010","bookingCode":"CC-1002",
    "status":"pending","amount":75.00,"currency":"USD","qr":"00020101021229180014camcare@bkrt520459995303840540575.005802KH6304ABCD",
    "md5":"0f343b0931126a20f133d67c2b018a3b","expiresAt":"2026-12-16T01:10:00.1234567+00:00","paidAt":null,"bookingStatus":"payment_pending"}
    """

    @Test func decodesTheBackendAnswer() throws {
        let payment = try JSONCoding.decoder.decode(KhqrPayment.self, from: Data(json.utf8))
        #expect(payment.status == .pending && payment.amount == 75 && payment.bookingStatus == .paymentPending)
        #expect(payment.qr != nil && payment.paidAt == nil)
    }

    @Test func countsDownAndExpires() throws {
        let payment = try JSONCoding.decoder.decode(KhqrPayment.self, from: Data(json.utf8))
        let expires = try #require(payment.expiresAt)
        #expect(payment.secondsLeft(at: expires.addingTimeInterval(-90)) == 90)
        #expect(!payment.isExpired(at: expires.addingTimeInterval(-1)))
        #expect(payment.isExpired(at: expires.addingTimeInterval(5)) && payment.secondsLeft(at: expires.addingTimeInterval(5)) == 0)
    }

    @Test func unknownPaymentStatusesDoNotBreakTheApp() throws {
        #expect(try JSONDecoder().decode(PaymentStatus.self, from: Data(#""on_hold""#.utf8)) == .unknown)
        #expect(try JSONDecoder().decode(PaymentStatus.self, from: Data(#""partially_refunded""#.utf8)) == .partiallyRefunded)
    }

    @Test func drawsASquareQRCode() throws {
        let image = try #require(QRCode.image(for: "00020101021229180014camcare@bkrt5303840540575.005802KH6304ABCD"))
        #expect(image.size.width == image.size.height && image.size.width >= 280)
    }
}

@MainActor
struct ChatTests {
    @Test func messageDecodesTheBackendAnswer() throws {
        let json = """
        {"id":"0193b7a2-0000-7000-8000-000000000030","conversationId":"0193b7a2-0000-7000-8000-000000000031",
        "senderId":"0193b7a2-0000-7000-8000-000000000012","kind":"photo","body":null,
        "photoUrl":"https://example.r2.cloudflarestorage.com/chat/a.jpg?X-Amz-Signature=abc","quotation":null,
        "sentAt":"2026-12-16T05:00:00.1234567+00:00","readAt":null}
        """
        let message = try JSONCoding.decoder.decode(ChatMessage.self, from: Data(json.utf8))
        #expect(message.kind == .photo && message.photoUrl?.host() == "example.r2.cloudflarestorage.com")
        #expect(ChatCenter.preview(of: message) == "Photo")
    }

    @Test func aPriceCardSaysWhatTheCustomerCanDo() throws {
        func card(_ status: String, _ booking: String) throws -> QuotationCardInfo {
            let json = """
            {"id":"0193b7a2-0000-7000-8000-000000000032","conversationId":"0193b7a2-0000-7000-8000-000000000031",
            "senderId":"0193b7a2-0000-7000-8000-000000000013","kind":"quotation","body":"Price: $15.00",
            "photoUrl":null,"quotation":{"versionId":"0193b7a2-0000-7000-8000-000000000033","bookingId":"0193b7a2-0000-7000-8000-000000000010",
            "versionNo":2,"total":15,"currency":"USD","status":"\(status)","validUntil":"2030-01-15T02:00:00Z","jobStart":"2030-01-15T02:00:00Z",
            "jobEnd":"2030-01-15T04:00:00Z","note":null,"bookingStatus":"\(booking)",
            "lines":[{"kind":"labor","description":"Fix the leak","quantity":1,"unitPrice":15,"amount":15}]},"sentAt":"2026-12-16T05:00:00Z","readAt":null}
            """
            return try #require(try JSONCoding.decoder.decode(ChatMessage.self, from: Data(json.utf8)).quotation)
        }
        #expect(try card("pending", "quoted").step() == .answer)
        #expect(try card("accepted", "payment_pending").step() == .pay)
        #expect(try card("accepted", "paid").step() == .paid)
        #expect(try card("accepted", "expired").step() == .tooLate)
        #expect(try card("superseded", "quoted").step() == .replaced)
        #expect(try card("rejected", "rejected").step() == .declined)
        #expect(try card("pending", "cancelled").step() == .ended)
        let later = try #require(JSONCoding.parseDate("2030-01-15T02:00:01Z"))
        #expect(try card("pending", "quoted").step(at: later) == .tooLate)
        #expect(try card("pending", "quoted").lines?.first?.description == "Fix the leak")
    }

    @Test func anotherTimeThanExpectedIsNamed() throws {
        let eight = try #require(JSONCoding.parseDate("2030-01-15T01:00:00Z")) // 8:00 AM in Phnom Penh
        let half = try #require(JSONCoding.parseDate("2030-01-15T01:30:00Z"))
        let nextDay = try #require(JSONCoding.parseDate("2030-01-16T01:30:00Z"))
        let same = try #require(NewTime(old: eight, new: half, samePrice: true))
        #expect(same.samePrice && same.short == CambodiaTime.time(half))
        #expect(NewTime(old: eight, new: nextDay, samePrice: false)?.short == CambodiaTime.when(nextDay))
        #expect(NewTime(old: nil, new: half, samePrice: nil) == nil)
        #expect(NewTime(old: half, new: half, samePrice: true) == nil)
    }

    @Test func aRequestsPhotosGoOnItsCard() throws {
        func message(_ id: Int, _ rest: String) throws -> ChatMessage {
            let json = """
            {"id":"0193b7a2-0000-7000-8000-0000000000\(id)","conversationId":"0193b7a2-0000-7000-8000-000000000031",
            "senderId":"0193b7a2-0000-7000-8000-000000000012","quotation":null,"sentAt":"2026-12-16T05:00:\(id)Z","readAt":null,\(rest)}
            """
            return try JSONCoding.decoder.decode(ChatMessage.self, from: Data(json.utf8))
        }
        let booking = "0193b7a2-0000-7000-8000-000000000010"
        let photo = try message(41, "\"kind\":\"photo\",\"body\":null,\"photoUrl\":\"https://files.test/a.jpg\",\"bookingId\":\"\(booking)\"")
        let card = try message(40, """
        "kind":"system","body":"Asked for a price: Leak","photoUrl":null,"bookingId":"\(booking)","request":{"bookingId":"\(booking)","bookingCode":"CC-1070",
        "status":"requested","serviceTitle":"AC repair","serviceTitleKm":null,"problem":"Leak","district":"Sen Sok","distanceKm":4,"start":null,"end":null,"respondBy":null}
        """)
        let lines = ChatLines([card, photo])
        #expect(lines.shown.map(\.id) == [card.id] && lines.photos.values.first?.count == 1)
        #expect(ChatLines([photo]).shown.count == 1) // its card is on an earlier page
    }

    /// A price request to several providers is one row, until one is paid: then that booking is the row.
    @Test func aRequestToSeveralProvidersIsOneRow() {
        let group = UUID()
        func booking(_ status: BookingStatus, in group: UUID?) -> Booking {
            var made = Booking(id: UUID(), code: "CC-1080", status: status, bookingType: .quoteBased, serviceId: UUID(), providerId: UUID(),
                               addressLine: nil, addressDistrict: "Sen Sok", problemDescription: "Leak", scheduledStart: nil, scheduledEnd: nil,
                               total: nil, currency: "USD", cancelReason: nil, createdAt: .now, statusChangedAt: .now)
            made.requestGroupId = group
            return made
        }
        let alone = booking(.requested, in: nil)
        let rows = BookingRow.rows(from: [booking(.quoted, in: group), alone, booking(.requested, in: group), booking(.declined, in: group)])
        #expect(rows.count == 2 && rows[0].id == group && !rows[0].isPast && rows[1] == .one(alone))

        let paid = booking(.paid, in: group)
        #expect(BookingRow.rows(from: [booking(.cancelled, in: group), paid, booking(.cancelled, in: group)]) == [.one(paid)])
        #expect(BookingRow.rows(from: [booking(.expired, in: group), booking(.declined, in: group)]).allSatisfy(\.isPast))
    }

    @Test @MainActor func atMostThreeProvidersAreAsked() {
        func provider() -> ProviderToAsk {
            ProviderToAsk(serviceId: UUID(), providerId: UUID(), businessName: "Fix Air", photoUrl: nil, ratingAvg: 0, ratingCount: 0, distanceKm: 3)
        }
        let model = BookingFormModel(service: ServiceInfo(id: UUID(), providerId: UUID(), categoryId: UUID(), title: "AC repair", description: nil,
                                                          bookingType: .quoteBased, basePrice: nil, currency: "USD", durationMinutes: 120))
        let (a, b, c) = (provider(), provider(), provider())
        for provider in [a, b, c] { model.toggle(provider) }
        #expect(model.alsoAsk == [a.id, b.id]) // with the one the customer opened, that is three
        model.toggle(a)
        #expect(model.alsoAsk == [b.id])
        model.keepAskable(ProvidersToAsk(chosen: provider(), others: [a, c]))
        #expect(model.alsoAsk.isEmpty) // no longer free, so no longer asked
    }

    @Test func aPaidJobAsksIfTheProviderIsComingAndIfTheyCame() {
        let start = Date.now
        var job = Booking(id: UUID(), code: "CC-1090", status: .paid, bookingType: .fixedPrice, serviceId: UUID(), providerId: UUID(),
                          addressLine: nil, addressDistrict: "Sen Sok", problemDescription: nil, scheduledStart: start, scheduledEnd: start.addingTimeInterval(3600),
                          total: 15, currency: "USD", cancelReason: nil, createdAt: .now, statusChangedAt: .now)
        job.unconfirmedFrom = start.addingTimeInterval(-3600)
        job.askCameFrom = start.addingTimeInterval(1800)
        #expect(job.arrival(at: start.addingTimeInterval(-3700)) == nil)
        #expect(job.arrival(at: start.addingTimeInterval(-3500)) == .unconfirmed)
        #expect(job.arrival(at: start.addingTimeInterval(1900)) == .didTheyCome)
        job.unconfirmedFrom = nil
        job.providerConfirmedAt = start.addingTimeInterval(-7200)
        #expect(job.arrival(at: start) == .confirmed)
        job.askDone = true
        #expect(job.arrival(at: start.addingTimeInterval(90_000)) == nil)
    }

    @Test func extraWorkArrivesOnItsCardAndOnTheBooking() throws {
        let extra = """
        {"id":"0193b7a2-0000-7000-8000-000000000051","bookingId":"0193b7a2-0000-7000-8000-000000000010","description":"The fan motor is broken too",
        "labor":3,"parts":5,"amount":8,"currency":"USD","status":"asked","alreadyPaid":15,"createdAt":"2026-12-26T05:00:00Z"}
        """
        let list = try JSONCoding.decoder.decode(ExtraWorkList.self, from: Data("{\"items\":[\(extra)],\"commissionRate\":null}".utf8))
        #expect(list.waiting?.amount == 8 && list.waiting?.alreadyPaid == 15)
        let message = try JSONCoding.decoder.decode(ChatMessage.self, from: Data("""
        {"id":"0193b7a2-0000-7000-8000-000000000052","conversationId":"0193b7a2-0000-7000-8000-000000000031","senderId":"0193b7a2-0000-7000-8000-000000000013",
        "kind":"system","body":"Extra work: The fan motor is broken too, $8.00","photoUrl":null,"quotation":null,"extra":\(extra),"sentAt":"2026-12-26T05:00:00Z","readAt":null}
        """.utf8))
        #expect(message.extra?.status == .asked)
        #expect(ChatNote.text("Paid $8.00 for the extra work. The provider can start it.") == "Paid $8.00 for the extra work. The provider can start it.")
    }

    @Test func chatListShowsCardsAndKeepsPeoplesWords() {
        #expect(ChatNote.preview("New price: $10.00") == "New price: $10.00")
        #expect(ChatNote.preview("Price: 40000 KHR") == "Price: 40000 KHR")
        #expect(ChatNote.preview("Price: 10 or 12?") == "Price: 10 or 12?")
        #expect(ChatNote.preview("The customer chose another provider.") == "You chose another provider.")
    }

    @Test func aBusyOrUnreachableServerSaysNothingAboutTheSignIn() {
        #expect(APIError.offline.isTemporary)
        #expect(APIError(status: 429, code: "http.429", message: "").isTemporary)
        #expect(APIError(status: 503, code: "storage.unavailable", message: "").isTemporary)
        #expect(!APIError(status: 401, code: "session.invalid", message: "").isTemporary)
    }

    @Test func notesReadInTheAppsLanguageAndPeoplesWordsStay() {
        #expect(ChatNote.text("The customer chose another provider.") == "You chose another provider.")
        #expect(ChatNote.text("Accepted the price: $15.00.") == "Accepted the price: $15.00.")
        #expect(ChatNote.text("Can't do this job: No tools") == "Can't do this job: No tools")
        #expect(ChatNote.text("Paid me in cash") == "Paid me in cash")
        #expect(ChatNote.text("Can't do this job. The customer gets the full $15.00 back.") == "The provider can't do this job. You get the full $15.00 back.")
        #expect(ChatNote.text("Agreed. Refund: $12.00.") == "You agreed. Refund: $12.00.")
    }

    @Test func aWaitingRefundKnowsWhetherItHasAnAccount() throws {
        func money(_ account: String, state: String) throws -> BookingMoney {
            try JSONCoding.decoder.decode(BookingMoney.self, from: Data("""
            {"paidAmount":40,"currency":"USD","heldByCamCare":false,"cancellation":null,"canReport":false,"dispute":null,"refundAccount":\(account),
            "refunds":[{"id":"0193b7a2-0000-7000-8000-000000000041","amount":40,"currency":"USD","state":"\(state)","createdAt":"2026-12-23T05:00:00Z","sentAt":null,"sentTo":null}]}
            """.utf8))
        }
        let waiting = try money("null", state: "pending")
        #expect(waiting.hasRefundToSend && waiting.refundAccount == nil)
        let ready = try money(#"{"bankName":"ABA","accountName":"SOK DARA","accountNumberMasked":"•••• 3456","updatedAt":"2026-12-23T05:00:00Z"}"#, state: "pending")
        #expect(ready.refundAccount?.accountNumberMasked == "•••• 3456")
        #expect(try !money("null", state: "sent").hasRefundToSend)
    }

    @Test func theProvidersReportIsAQuestionAndTheCustomersOwnIsNot() throws {
        func money(_ dispute: String) throws -> BookingMoney {
            try JSONCoding.decoder.decode(BookingMoney.self, from: Data("""
            {"paidAmount":15,"currency":"USD","heldByCamCare":false,"cancellation":null,"canReport":false,"refunds":[],"refundAccount":null,"dispute":\(dispute)}
            """.utf8))
        }
        let base = #""id":"0193b7a2-0000-7000-8000-000000000051","isOpen":true,"decision":null,"refundAmount":null,"providerResponse":null,"adminNote":null,"createdAt":"2026-12-26T07:00:00Z","decidedAt":null"#
        let mine = try money("{\(base),\"reason\":\"Nobody came to my house\"}")
        #expect(mine.ownReport != nil && mine.dispute?.kind == nil && mine.hasNews && mine.askOutsidePayment == nil)
        let theirs = try money("""
        {\(base),"reason":"Nobody opens the door","kind":"customer_absent","answerBy":"2026-12-27T07:00:00Z","customerAgreed":null,"customerResponse":null,
        "fault":null,"providerPhotoUrl":"https://files.test/p.jpg","customerPhotoUrl":null,"refundIfAgreed":12,"providerKeepsIfAgreed":3}
        """)
        #expect(theirs.dispute?.kind == .customerAbsent && theirs.ownReport == nil && !theirs.hasNews)
        #expect(theirs.dispute?.refundIfAgreed == 12 && theirs.dispute?.providerKeepsIfAgreed == 3 && theirs.dispute?.providerPhotoUrl != nil)
    }

    @Test func theReceiptPhotosAreReadAndOlderServersStillWork() throws {
        func money(_ extra: String) throws -> BookingMoney {
            try JSONCoding.decoder.decode(BookingMoney.self, from: Data("""
            {"paidAmount":48,"currency":"USD","heldByCamCare":true,"cancellation":null,"canReport":false,"refunds":[],"refundAccount":null,"dispute":null\(extra)}
            """.utf8))
        }
        let shown = try money(#","partsTotal":25,"receiptNeeded":false,"receiptUrls":["https://files.test/r1.jpg","https://files.test/r2.jpg"]"#)
        #expect(shown.partsTotal == 25 && shown.receiptUrls?.count == 2)
        #expect(try money("").receiptUrls == nil)
    }

    @Test func anAmountIsReadTheWayPeopleTypeIt() {
        #expect(TypedAmount.read("5") == 5)
        #expect(TypedAmount.read(" 5.50 ") == Decimal(string: "5.5"))
        #expect(TypedAmount.read("5,5") == Decimal(string: "5.5"))
        #expect(TypedAmount.read("៥") == 5)
        for wrong in ["", "0", "0.00", "5.555", "-5", "5$", ".5", "5.", "1.2.3", "five"] {
            #expect(TypedAmount.read(wrong) == nil, "\(wrong)")
        }
    }

    @Test func aLowRatingNeedsAReasonAndAGoodOneDoesNot() {
        #expect(!RatingDraft().canPost)
        #expect(RatingDraft(rating: 4).canPost && RatingDraft(rating: 5).canPost)
        for stars in 1...3 {
            #expect(!RatingDraft(rating: stars, comment: "It was bad").canPost)
            #expect(RatingDraft(rating: stars, reasons: [.late]).canPost)
        }
        #expect(!RatingDraft(rating: 2, reasons: [.late, .other]).canPost)
        #expect(RatingDraft(rating: 2, reasons: [.other], comment: "Wrong part").canPost)
        #expect(RatingDraft(rating: 1, reasons: [.price, .late]).sentReasons == ["late", "price"])
        // The customer tapped a reason, then gave more stars after all.
        #expect(RatingDraft(rating: 5, reasons: [.late]).sentReasons.isEmpty)
        #expect(ReviewReason.shown(["poor_work", "other", "new_one"]) == [.poorWork] && ReviewReason.shown(nil).isEmpty)
    }

    @Test func aKhqrIsReadBackFromItsPicture() throws {
        let khqr = "00020101021129450013srey_pov@aclb01095556667770211ACLEDA Bank53038405802KH5908SREY POV6010Phnom Penh6304ABCD"
        let picture = try #require(QRCode.image(for: khqr)?.pngData())
        #expect(KhqrPhoto.text(in: picture) == khqr)
        let owner = try #require(KhqrOwner(khqr: khqr))
        #expect(owner.name == "SREY POV" && owner.bank == "ACLEDA Bank")
        #expect(KhqrOwner(khqr: "https://example.com") == nil && KhqrOwner(khqr: "000201") == nil)
    }

    @Test func unknownMessageKindsDoNotBreakTheApp() throws {
        #expect(try JSONDecoder().decode(MessageKind.self, from: Data(#""voice""#.utf8)) == .unknown)
    }

    @Test func openersUseTheRightRoute() throws {
        let booking = try #require(UUID(uuidString: "0193b7a2-0000-7000-8000-000000000010"))
        let provider = try #require(UUID(uuidString: "0193b7a2-0000-7000-8000-000000000013"))
        #expect(ChatOpener.booking(booking, title: "A").openPath == "api/v1/bookings/\(booking.uuidString)/conversation")
        #expect(ChatOpener.provider(provider, title: "A").openPath == "api/v1/providers/\(provider.uuidString)/conversation")
        let enquiry = ConversationSummary(id: UUID(), bookingId: nil, bookingCode: nil, customerId: UUID(), providerId: provider,
                                          otherPartyName: "Sokha", lastMessage: nil, lastMessageAt: nil, unread: 0, createdAt: .now)
        #expect(ChatOpener.summary(enquiry).openPath.hasPrefix("api/v1/providers/"))
    }

    @Test func photosAreShrunkToJPEG() throws {
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        let big = UIGraphicsImageRenderer(size: CGSize(width: 4000, height: 3000), format: format).image { context in
            UIColor.systemTeal.setFill()
            context.fill(CGRect(x: 0, y: 0, width: 4000, height: 3000))
        }
        let data = try #require(PhotoPrep.jpeg(from: big))
        let image = try #require(UIImage(data: data))
        #expect(max(image.size.width, image.size.height) <= 1600 && data.count <= PhotoPrep.maxBytes)
    }
}

@MainActor
struct LocationTests {
    @Test(arguments: [("Khan Tuol Kouk", "Toul Kork"), ("Sangkat Boeung Keng Kang Ti Muoy", "Boeng Keng Kang"), ("Doun Penh", "Daun Penh"), ("Khan 7 Makara", "Prampir Makara")])
    func districtsAreFoundInMapNames(name: String, district: String) {
        #expect(PhnomPenh.district(in: [nil, name]) == district)
    }

    @Test func anUnknownNameGivesNoDistrict() {
        #expect(PhnomPenh.district(in: ["Phnom Penh", nil]) == nil)
    }

    @Test @MainActor func theDistrictFollowsThePin() {
        let service = ServiceInfo(id: UUID(), providerId: UUID(), categoryId: UUID(), title: "AC cleaning", description: nil,
                                  bookingType: .fixedPrice, basePrice: 15, currency: "USD", durationMinutes: 60)
        let model = BookingFormModel(service: service)
        let home = MapPoint(latitude: 11.578, longitude: 104.9)
        model.fill(from: JobPlace(address: "House 13", district: "Sen Sok", pin: home)) // chosen by hand, but the pin is in Toul Kork
        model.mapSays(district: "Toul Kork", at: home)
        #expect(model.district == "Toul Kork" && model.mapDistrict == "Toul Kork")
        model.mapSays(district: "Sen Sok", at: MapPoint(latitude: 11.585, longitude: 104.87)) // a late answer for another pin
        #expect(model.district == "Toul Kork")
        model.mapSays(district: nil, at: home) // the map doesn't know: the customer can choose
        #expect(model.mapDistrict == nil && model.district == "Toul Kork")
    }

    @Test func jobAddressIsKeptAndAShortMoveKeepsWhatWasWritten() throws {
        let defaults = try #require(UserDefaults(suiteName: "job-place-tests"))
        defaults.removePersistentDomain(forName: "job-place-tests")
        let store = JobPlaceStore(defaults: defaults)
        #expect(store.place == nil)
        store.save(JobPlace(address: "House 13", district: "Toul Kork", pin: MapPoint(latitude: 11.578, longitude: 104.9)))
        store.move(to: MapPoint(latitude: 11.5782, longitude: 104.9), described: PlaceDescription(street: "Street 289", district: "Toul Kork"))
        #expect(store.place?.address == "House 13")
        #expect(JobPlaceStore(defaults: defaults).place == store.place)
        store.move(to: MapPoint(latitude: 11.55, longitude: 104.92), described: PlaceDescription(street: "Street 63", district: nil))
        #expect(store.place?.address == "Street 63" && store.place?.district == "")
        store.clear()
        #expect(store.place == nil && JobPlaceStore(defaults: defaults).place == nil)
    }
}
