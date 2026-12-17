import SwiftUI

/// Requesting a service: when, where and what's wrong. A fixed-price service needs a time;
/// for a quote-based one the time is the customer's preferred visit, and can be left open.
struct BookingFormView: View {
    let service: ServiceInfo
    let providerName: String
    let districts: [String]

    @State private var model: BookingFormModel
    @AppStorage("lastAddressLine") private var savedAddress = ""
    @AppStorage("lastDistrict") private var savedDistrict = ""
    @Environment(\.dismiss) private var dismiss
    @FocusState private var focusedField: Field?

    private enum Field { case address, problem }

    init(service: ServiceInfo, providerName: String, districts: [String]) {
        self.service = service
        self.providerName = providerName
        self.districts = districts.isEmpty ? PhnomPenh.districts : districts
        _model = State(initialValue: BookingFormModel(service: service))
    }

    var body: some View {
        Group {
            if let created = model.created {
                BookingSentView(created: created, service: service, providerName: providerName) { dismiss() }
            } else {
                form
            }
        }
        .background(Palette.page)
        .navigationTitle(model.created == nil ? (isQuote ? String(localized: "Request a visit") : String(localized: "Book")) : "")
        .sensoryFeedback(.success, trigger: model.created != nil)
        .navigationBarTitleDisplayMode(.inline)
    }

    private var isQuote: Bool { service.bookingType == .quoteBased }

    private var form: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                summary
                whenSection
                whereSection
                problemSection

                if let error = model.error {
                    Text(error)
                        .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                        .foregroundStyle(Palette.danger)
                        .padding(12)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Palette.dangerTint, in: .rect(cornerRadius: Metrics.fieldRadius))
                }

                Text(isQuote
                     ? String(localized: "The provider answers within 2 hours and may visit to inspect first. You only pay after you accept their quotation.")
                     : String(localized: "The provider answers within 2 hours. You pay with KHQR after they accept."))
                    .font(Fonts.caption)
                    .foregroundStyle(Palette.muted)
            }
            .padding(Metrics.screenPadding)
        }
        .scrollDismissesKeyboard(.interactively)
        .bottomActionBar(isPresented: true) {
            Button {
                Task { await send() }
            } label: {
                if model.sending {
                    ProgressView().tint(Palette.onPrimary)
                } else {
                    Text(isQuote ? String(localized: "Send request") : String(localized: "Request booking"))
                }
            }
            .buttonStyle(.primary)
            .disabled(!canSend || model.sending)
        }
        .task {
            if model.address.isEmpty { model.address = savedAddress }
            if model.district.isEmpty { model.district = districts.contains(savedDistrict) ? savedDistrict : (districts.first ?? "") }
            await model.loadSlots()
        }
    }

    private var canSend: Bool {
        !model.address.trimmingCharacters(in: .whitespaces).isEmpty
            && !model.district.isEmpty
            && (isQuote || model.selectedSlot != nil)
    }

    // MARK: Sections

    private var summary: some View {
        HStack(spacing: 14) {
            Avatar(name: providerName, size: 48)
            VStack(alignment: .leading, spacing: 4) {
                Text(service.title).font(Fonts.headline).foregroundStyle(Palette.ink)
                Text(providerName).font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            Spacer()
            Text(service.basePrice.map { Format.money($0, service.currency) } ?? String(localized: "Quote"))
                .font(Fonts.app(15, .semibold, relativeTo: .headline))
                .foregroundStyle(Palette.primaryDark)
        }
        .padding(16)
        .card()
    }

    private var whenSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            SectionTitle(isQuote ? "Preferred visit time" : "Date and time", note: isQuote ? "Optional" : nil)

            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(model.days, id: \.self) { day in
                        DayButton(day: day, selected: CambodiaTime.calendar.isDate(day, inSameDayAs: model.day)) {
                            model.day = day
                            Task { await model.loadSlots() }
                        }
                    }
                }
            }

            switch model.slots {
            case .loading:
                ProgressView().frame(maxWidth: .infinity, minHeight: 60)
            case .failed(let message):
                Text(message).font(Fonts.body).foregroundStyle(Palette.danger)
            case .loaded(let slots) where slots.isEmpty:
                Text("No free times on this day. Try another day.")
                    .font(Fonts.body).foregroundStyle(Palette.muted)
                    .frame(maxWidth: .infinity, minHeight: 60)
            case .loaded(let slots):
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 88), spacing: 8)], spacing: 8) {
                    ForEach(slots, id: \.self) { slot in
                        let selected = model.selectedSlot == slot
                        Button {
                            model.selectedSlot = selected && isQuote ? nil : slot
                        } label: {
                            Text(CambodiaTime.time(slot.start))
                                .font(Fonts.label)
                                .frame(maxWidth: .infinity, minHeight: 44)
                                .foregroundStyle(selected ? Color.white : Palette.ink)
                                .background(selected ? Palette.primary : Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                                .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(selected ? Palette.primary : Palette.border, lineWidth: 1.5))
                        }
                        .buttonStyle(.plain)
                        .accessibilityAddTraits(selected ? .isSelected : [])
                    }
                }
            }
        }
    }

    private var whereSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            SectionTitle("Address")
            AppTextField(label: "House, street and area", text: $model.address, prompt: "House 12, Street 51")
                .textContentType(.fullStreetAddress)
                .focused($focusedField, equals: .address)
            VStack(alignment: .leading, spacing: 6) {
                Text("District").font(Fonts.label).foregroundStyle(Palette.ink)
                Menu {
                    Picker("District", selection: $model.district) {
                        ForEach(districts, id: \.self) { Text($0).tag($0) }
                    }
                } label: {
                    HStack {
                        Text(model.district.isEmpty ? String(localized: "Choose a district") : model.district)
                            .font(Fonts.body)
                            .foregroundStyle(model.district.isEmpty ? Palette.muted : Palette.ink)
                        Spacer()
                        Image(systemName: "chevron.up.chevron.down").foregroundStyle(Palette.muted)
                    }
                    .padding(.horizontal, 14)
                    .frame(minHeight: Metrics.controlHeight)
                    .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                    .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(Palette.border, lineWidth: 1.5))
                }
                Text("\(providerName) works in these districts.").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
    }

    private var problemSection: some View {
        VStack(alignment: .leading, spacing: 12) {
            SectionTitle(isQuote ? "What's the problem?" : "Anything the provider should know?", note: "Optional")
            TextField(isQuote ? "For example: the AC is leaking water and makes a noise." : "For example: please bring a ladder.",
                      text: $model.problem, axis: .vertical)
                .lineLimit(4...8)
                .font(Fonts.body)
                .padding(14)
                .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(Palette.border, lineWidth: 1.5))
                .focused($focusedField, equals: .problem)
            Text(verbatim: "\(model.problem.count)/2000").font(Fonts.caption).foregroundStyle(model.problem.count > 2000 ? Palette.danger : Palette.muted)
                .frame(maxWidth: .infinity, alignment: .trailing)
        }
    }

    private func send() async {
        focusedField = nil
        if await model.send() {
            savedAddress = model.address.trimmingCharacters(in: .whitespaces)
            savedDistrict = model.district
        }
    }
}

// MARK: - Pieces

private struct SectionTitle: View {
    let title: LocalizedStringKey
    let note: LocalizedStringKey?

    init(_ title: LocalizedStringKey, note: LocalizedStringKey? = nil) {
        self.title = title
        self.note = note
    }

    var body: some View {
        HStack(alignment: .firstTextBaseline) {
            Text(title).font(Fonts.headline).foregroundStyle(Palette.ink)
            if let note { Text(note).font(Fonts.caption).foregroundStyle(Palette.muted) }
        }
    }
}

private struct DayButton: View {
    let day: Date
    let selected: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            VStack(spacing: 4) {
                Text(day.formatted(Date.FormatStyle(timeZone: CambodiaTime.zone).weekday(.abbreviated)))
                    .font(Fonts.caption)
                Text(day.formatted(Date.FormatStyle(timeZone: CambodiaTime.zone).day()))
                    .font(Fonts.app(18, .semibold, relativeTo: .headline))
            }
            .frame(width: 56, height: 64)
            .foregroundStyle(selected ? Color.white : Palette.ink)
            .background(selected ? Palette.primary : Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
            .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(selected ? Palette.primary : Palette.border, lineWidth: 1.5))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(CambodiaTime.day(day))
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

/// Shown after the request was sent.
private struct BookingSentView: View {
    let created: BookingCreated
    let service: ServiceInfo
    let providerName: String
    let done: () -> Void

    var body: some View {
        VStack(spacing: 20) {
            Spacer()
            Image(systemName: "checkmark")
                .font(.system(size: 34, weight: .bold))
                .foregroundStyle(.white)
                .frame(width: 80, height: 80)
                .background(Palette.success, in: .circle)
                .accessibilityHidden(true)
            Text("Request sent").font(Fonts.title).foregroundStyle(Palette.ink)
            Text("\(providerName) has 2 hours to answer your request for \(service.title). We'll let you know.")
                .font(Fonts.body)
                .foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
            HStack(spacing: 8) {
                Text("Booking").font(Fonts.label).foregroundStyle(Palette.muted)
                Text(created.code).font(Fonts.headline).foregroundStyle(Palette.ink)
                StatusPill(text: BookingStatus.requested.label, kind: .waiting)
            }
            .padding(14)
            .card()
            Spacer()
            Text("Follow it in the Bookings tab.").font(Fonts.caption).foregroundStyle(Palette.muted)
            Button("Done", action: done).buttonStyle(.primary)
        }
        .padding(Metrics.screenPadding)
    }
}

// MARK: - Model

@MainActor
@Observable
final class BookingFormModel {
    let service: ServiceInfo
    let days: [Date]
    var day: Date
    var slots: LoadState<[Slot]> = .loading
    var selectedSlot: Slot?
    var address = ""
    var district = ""
    var problem = ""
    private(set) var sending = false
    private(set) var error: String?
    private(set) var created: BookingCreated?
    private let api: APIClient

    init(service: ServiceInfo, api: APIClient? = nil) {
        self.service = service
        // `.shared` is resolved here, not as a default value: default values are not on the main actor.
        self.api = api ?? .shared
        let calendar = CambodiaTime.calendar
        let today = calendar.startOfDay(for: .now)
        days = (0..<14).compactMap { calendar.date(byAdding: .day, value: $0, to: today) }
        day = today
    }

    func loadSlots() async {
        slots = .loading
        let wanted = day
        do throws(APIError) {
            let free: [Slot] = try await api.get(
                "api/v1/services/\(service.id.uuidString)/availability",
                query: [URLQueryItem(name: "date", value: CambodiaTime.apiDate(wanted))])
            guard wanted == day else { return } // the customer picked another day meanwhile
            slots = .loaded(free.sorted { $0.start < $1.start })
            if let chosen = selectedSlot, !free.contains(chosen) { selectedSlot = nil }
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            if wanted == day { slots = .failed(error.message) }
        }
    }

    /// Returns true when the booking was created.
    func send() async -> Bool {
        struct Body: Encodable {
            let serviceId: UUID
            let addressLine: String
            let addressDistrict: String
            let problemDescription: String?
            let preferredStart: Date?
            let preferredEnd: Date?
        }

        let note = problem.trimmingCharacters(in: .whitespacesAndNewlines)
        guard note.count <= 2000 else {
            error = String(localized: "Please shorten the description to 2000 characters.")
            return false
        }

        sending = true
        defer { sending = false }
        do throws(APIError) {
            created = try await api.post("api/v1/bookings", body: Body(
                serviceId: service.id,
                addressLine: address.trimmingCharacters(in: .whitespaces),
                addressDistrict: district,
                problemDescription: note.isEmpty ? nil : note,
                preferredStart: selectedSlot?.start,
                preferredEnd: selectedSlot?.end))
            error = nil
            return true
        } catch where error.code == "booking.slot_unavailable" {
            self.error = error.message
            selectedSlot = nil
            await loadSlots()
            return false
        } catch {
            self.error = error.message
            return false
        }
    }
}
