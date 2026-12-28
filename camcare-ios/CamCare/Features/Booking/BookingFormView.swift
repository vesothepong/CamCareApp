import PhotosUI
import SwiftUI

/// Requesting a service. A fixed-price one needs a day, a time and a place. For the others the customer asks for a price:
/// first what is wrong, with photos, then where and, if they want, when.
struct BookingFormView: View {
    let service: ServiceInfo
    let providerName: String
    let districts: [String]

    @State private var model: BookingFormModel
    @State private var editingAddress = false
    @State private var places = JobPlaceStore.shared
    @State private var reach: ProviderReach?
    /// The provider works by district, so only those can be chosen.
    private let byDistrict: Bool
    @State private var choosingPlace = false
    @State private var choosingProviders = false
    @State private var pickedPhotos: [PhotosPickerItem] = []
    @Environment(\.dismiss) private var dismiss
    @FocusState private var focusedField: Field?

    private enum Field { case address, problem }

    private struct ReachQuestion: Equatable {
        let pin: MapPoint?
        let district: String
    }

    init(service: ServiceInfo, providerName: String, districts: [String]) {
        self.service = service
        self.providerName = providerName
        byDistrict = !districts.isEmpty
        self.districts = districts.isEmpty ? PhnomPenh.districts : districts
        _model = State(initialValue: BookingFormModel(service: service))
    }

    var body: some View {
        Group {
            if let created = model.created, created.status == "payment_pending" {
                InstantPayView(created: created, service: service, providerName: providerName, start: model.selectedSlot?.start) { dismiss() }
            } else if let created = model.created {
                BookingSentView(created: created, service: service, providerName: providerName, asked: model.alsoAsk.count + 1, photosMissing: model.photosMissing) { dismiss() }
            } else {
                form
            }
        }
        .background(Palette.page)
        .toolbar(.hidden, for: .navigationBar)
        .sensoryFeedback(.success, trigger: model.created != nil)
        .navigationDestination(isPresented: $choosingProviders) {
            ChooseProvidersView(model: model, providerName: providerName) { await send() }
        }
    }

    private var isQuote: Bool { service.bookingType == .quoteBased }
    private var isInstant: Bool { service.instantBooking == true }

    private var form: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                ScreenHeader(
                    title: isQuote ? String(localized: "Ask for a price") : String(localized: "Book \(service.title)"),
                    subtitle: isQuote ? String(localized: "\(providerName), \(service.title)") : String(localized: "\(providerName), fixed price"))
                if model.usedDraft {
                    Label("We kept what you wrote last time. Change anything you like.", systemImage: "checkmark.circle")
                        .font(Fonts.caption).foregroundStyle(Palette.muted)
                }
                if isQuote {
                    photoSection
                    noteSection
                }
                daySection
                timeSection
                addressSection
                if let reason = reach?.reason {
                    Label(reason, systemImage: "car.fill")
                        .font(Fonts.caption)
                        .foregroundStyle(Palette.muted)
                }
                if let reach, !reach.serves {
                    OutsideAreaCard(providerName: providerName, categoryId: service.categoryId)
                }
                if !isQuote { noteSection }

                if let error = model.error {
                    Text(error)
                        .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                        .foregroundStyle(Palette.danger)
                        .padding(12)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Palette.dangerTint, in: .rect(cornerRadius: Metrics.fieldRadius))
                }

                Text(isQuote
                     ? String(localized: "It's free to ask. The provider may ask something in the chat, then sends a price. You pay only if you like it, and they come after you pay.")
                     : isInstant ? String(localized: "You pay with KHQR in the next step, and the job is booked as soon as you pay. Free cancellation until 3 hours before.")
                     : String(localized: "The provider answers within 2 hours. You pay with KHQR after they accept."))
                    .font(Fonts.caption)
                    .foregroundStyle(Palette.muted)
            }
            .padding(.horizontal, Metrics.screenPadding)
            .padding(.top, 8)
            .padding(.bottom, 24)
        }
        .scrollDismissesKeyboard(.interactively)
        .bottomActionBar(isPresented: true) {
            if let missing, !model.sending {
                Label(missing, systemImage: "info.circle")
                    .font(Fonts.caption).foregroundStyle(Palette.warning)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            HStack(spacing: 16) {
                VStack(alignment: .leading, spacing: 0) {
                    Text(whenText).font(Fonts.caption).foregroundStyle(Palette.muted).lineLimit(1)
                    Text(service.basePrice.map { Format.money($0, service.currency) } ?? String(localized: "Free to ask"))
                        .font(Fonts.app(18, .semibold, relativeTo: .headline)).foregroundStyle(Palette.ink).lineLimit(1)
                }
                .fixedSize()
                .accessibilityElement(children: .combine)
                Button {
                    if isQuote {
                        focusedField = nil
                        choosingProviders = true
                    } else {
                        Task { await send() }
                    }
                } label: {
                    if model.sending {
                        ProgressView().tint(Palette.onPrimary)
                    } else {
                        Text(isQuote ? String(localized: "Next") : isInstant ? String(localized: "Book and pay") : String(localized: "Request booking"))
                    }
                }
                .buttonStyle(.primary)
                .disabled(!canSend || model.sending)
            }
        }
        .task {
            if model.pin == nil, let place = places.place { model.fill(from: place) }
            if let draft = RequestDraftStore.shared.draft(for: service) { model.fill(from: draft) }
            if model.address.isEmpty || model.district.isEmpty || model.pin == nil { editingAddress = true }
            await model.loadDays()
            await model.loadSlots()
        }
        // Also runs when the customer comes back from one of their bookings, which they may have cancelled there.
        .task { await model.loadMine() }
        .task(id: model.pin) {
            // The district always comes from the pin, so the two can't name different places.
            guard let pin = model.pin else { return }
            let found = await PlaceDescription.of(pin)
            if !Task.isCancelled { model.mapSays(district: found?.district, at: pin) }
        }
        .task(id: ReachQuestion(pin: model.pin, district: model.district)) {
            reach = nil
            guard let pin = model.pin else { return }
            let answer = await ProviderReach.check(service.providerId, pin: pin, district: model.district)
            if !Task.isCancelled { reach = answer }
        }
        .onChange(of: pickedPhotos) { _, items in
            guard !items.isEmpty else { return }
            pickedPhotos = []
            Task {
                for item in items {
                    let data = try? await item.loadTransferable(type: Data.self)
                    model.addPhoto(data)
                }
            }
        }
        .fullScreenCover(isPresented: $choosingPlace) {
            LocationPickerView(start: model.pin, provider: (service.providerId, providerName)) { point, found in
                // Kept for the whole app, so "See providers who do" searches near this place too.
                places.move(to: point, described: found, written: JobPlaceDraft(address: model.address, district: model.district, pin: model.pin))
                if let place = places.place { model.fill(from: place) }
                editingAddress = true // to add the house number or floor, which a map doesn't know
            }
        }
    }

    private var canSend: Bool { missing == nil }

    /// What is still needed before the request can go, from the top of the page down. It stands next to the grey button.
    private var missing: String? {
        if model.sameRequest != nil { return String(localized: "You already asked for this. See your booking above.") }
        if isQuote, !model.hasProblem { return String(localized: "Describe the problem first.") }
        if !isQuote, model.selectedSlot == nil { return String(localized: "Choose a time first.") }
        if model.pin == nil { return String(localized: "Set the place on the map first.") }
        if model.address.trimmingCharacters(in: .whitespaces).isEmpty || model.district.isEmpty { return String(localized: "Add your address first.") }
        if reach?.serves == false { return String(localized: "This provider doesn't travel to that place. Choose another one.") }
        return nil
    }

    /// "Sat 19 Dec, 09:00" once a time is picked.
    private var whenText: String {
        if let slot = model.selectedSlot {
            let day = slot.start.formatted(Date.FormatStyle(locale: AppLanguage.current.locale, timeZone: CambodiaTime.zone).weekday(.abbreviated).day().month(.abbreviated))
            return "\(day), \(CambodiaTime.time(slot.start))"
        }
        return isQuote ? String(localized: "Any time that suits them") : String(localized: "Pick a time")
    }

    // MARK: Day

    private var daySection: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline) {
                SectionTitle(isQuote ? "Preferred day" : "Pick a day", note: isQuote ? "Optional" : nil)
                Spacer()
                Text(model.day.formatted(Date.FormatStyle(locale: AppLanguage.current.locale, timeZone: CambodiaTime.zone).month(.wide).year()))
                    .font(Fonts.app(13, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted)
            }
            .padding(.top, 6)
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(model.days, id: \.self) { day in
                        DayButton(day: day,
                                  selected: CambodiaTime.calendar.isDate(day, inSameDayAs: model.day),
                                  state: model.dayState(day)) {
                            model.day = day
                            Task { await model.loadSlots() }
                        }
                    }
                }
                .padding(.vertical, 2)
            }
            .contentMargins(.horizontal, Metrics.screenPadding, for: .scrollContent)
            .padding(.horizontal, -Metrics.screenPadding)
            if model.tooLateToday {
                Text("It's too late to book today. A job needs 2 hours' notice and must finish before the provider closes.")
                    .font(Fonts.app(13, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted)
                    .fixedSize(horizontal: false, vertical: true)
            }
        }
    }

    /// Why no time can be picked. When every day is closed or full, "pick another day" would send the customer in circles.
    private func noFreeDayText(_ slots: [SlotState]) -> String {
        if model.nothingOpen {
            return String(localized: "This provider has no free days right now. Send them a message, or choose another provider.")
        }
        return slots.isEmpty ? String(localized: "The provider doesn't work on this day. Pick another day.")
                             : String(localized: "Every time on this day is taken. Pick another day.")
    }

    // MARK: Time

    private var timeSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            SectionTitle(isQuote ? "Preferred time" : "Pick a time", note: isQuote ? "Optional" : nil)
                .padding(.top, 6)
            if let same = model.sameRequest {
                YourBookingCard(booking: same, sameService: true,
                                note: same.scheduledStart == nil ? String(localized: "You can ask again after this one is paid or cancelled.")
                                                                 : String(localized: "To ask about another job, pick a different time."))
            }
            ForEach(model.mineOnDay) { booking in
                YourBookingCard(booking: booking, sameService: false, note: isQuote ? nil : String(localized: "You can still pick a different time below."))
            }
            switch model.slots {
            case .loading:
                SkeletonGroup {
                    LazyVGrid(columns: Self.slotColumns, spacing: 8) {
                        ForEach(0..<8, id: \.self) { _ in SkeletonBlock(height: 44, radius: 12) }
                    }
                }
            case .failed(let message):
                ErrorStateView(message: message) { Task { await model.loadSlots() } }.frame(maxWidth: .infinity)
            case .loaded(let slots) where !slots.contains(where: \.available):
                Text(noFreeDayText(slots))
                    .font(Fonts.body).foregroundStyle(Palette.muted)
                    .frame(maxWidth: .infinity, minHeight: 60, alignment: .leading)
            case .loaded(let slots):
                ForEach(PartOfDay.allCases, id: \.self) { part in
                    let inPart = slots.filter { PartOfDay(of: $0.start) == part }
                    if !inPart.isEmpty {
                        VStack(alignment: .leading, spacing: 8) {
                            HStack(spacing: 6) {
                                Circle().fill(Palette.primary).frame(width: 8, height: 8)
                                Text(part.name).font(Fonts.app(13, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted)
                            }
                            .accessibilityElement(children: .combine)
                            .accessibilityAddTraits(.isHeader)
                            LazyVGrid(columns: Self.slotColumns, spacing: 8) {
                                ForEach(inPart, id: \.self) { slot in
                                    SlotButton(slot: slot, selected: model.selectedSlot == slot.slot, mine: model.myBooking(at: slot.slot)) {
                                        let picked = slot.slot
                                        model.selectedSlot = model.selectedSlot == picked && isQuote ? nil : picked
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private static let slotColumns = Array(repeating: GridItem(.flexible(), spacing: 8), count: 4)

    // MARK: Address

    @ViewBuilder private var addressSection: some View {
        if editingAddress {
            VStack(alignment: .leading, spacing: 12) {
                SectionTitle("Address")
                    .padding(.top, 6)
                if isQuote { addressPrivacy }
                mapSection
                VStack(alignment: .leading, spacing: 6) {
                    AppTextField(label: "House, street and area", text: $model.address, prompt: "House 12, Street 51")
                        .textContentType(.fullStreetAddress)
                        .focused($focusedField, equals: .address)
                    if model.pin != nil {
                        Text("Add the house number, floor or a landmark.").font(Fonts.caption).foregroundStyle(Palette.muted)
                    }
                }
                VStack(alignment: .leading, spacing: 6) {
                    Text("District").font(Fonts.label).foregroundStyle(Palette.ink)
                    if let district = model.mapDistrict {
                        Text(district).font(Fonts.body).foregroundStyle(Palette.ink)
                        Text("From the pin. To change it, move the pin on the map.").font(Fonts.caption).foregroundStyle(Palette.muted)
                    } else {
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
                        if byDistrict {
                            Text("\(providerName) works in these districts.").font(Fonts.caption).foregroundStyle(Palette.muted)
                        }
                    }
                }
            }
        } else {
            VStack(spacing: 10) {
                addressSummary
                if isQuote { addressPrivacy }
                if let pin = model.pin { PinPreview(point: pin, height: 110) } else { mapSection }
            }
            .padding(.top, 4)
        }
    }

    private var addressPrivacy: some View {
        Label("The provider sees only the area now, and the exact address after you pay.", systemImage: "lock")
            .font(Fonts.caption).foregroundStyle(Palette.muted)
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
    }

    /// The pin: a button to set it, then a small map with ways to change or remove it.
    @ViewBuilder private var mapSection: some View {
        if let pin = model.pin {
            VStack(alignment: .leading, spacing: 4) {
                PinPreview(point: pin)
                HStack {
                    Button("Change on the map") { focusedField = nil; choosingPlace = true }
                        .foregroundStyle(Palette.primaryDark)
                    Spacer()
                }
                .font(Fonts.app(14, .medium, relativeTo: .subheadline))
                .buttonStyle(.plain)
                .frame(minHeight: 44)
            }
        } else {
            Button {
                focusedField = nil
                choosingPlace = true
            } label: {
                HStack(spacing: 12) {
                    Image(systemName: "location.fill")
                        .font(.system(size: 18, weight: .semibold))
                        .frame(width: 40, height: 40)
                        .background(Palette.primaryTint, in: .rect(cornerRadius: 12))
                        .accessibilityHidden(true)
                    VStack(alignment: .leading, spacing: 1) {
                        Text("Set the place on the map").font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink)
                        Text("So we know the provider travels there.").font(Fonts.caption).foregroundStyle(Palette.muted)
                    }
                    Spacer(minLength: 8)
                    Image(systemName: "chevron.right").font(.system(size: 13, weight: .semibold)).foregroundStyle(Palette.muted).accessibilityHidden(true)
                }
                .foregroundStyle(Palette.primaryDark)
                .padding(12)
                .background(Palette.surface, in: .rect(cornerRadius: 16))
                .overlay(RoundedRectangle(cornerRadius: 16).stroke(Palette.primaryBorder, lineWidth: 1.5))
            }
            .buttonStyle(.plain)
        }
    }

    private var addressSummary: some View {
        HStack(spacing: 12) {
            Image(systemName: "mappin.and.ellipse")
                .font(.system(size: 18, weight: .semibold))
                .foregroundStyle(Palette.primaryDark)
                .frame(width: 40, height: 40)
                .background(Palette.primaryTint, in: .rect(cornerRadius: 12))
                .accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 1) {
                Text(model.district).font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink)
                Text(model.address).font(Fonts.app(13, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted).lineLimit(2)
            }
            .accessibilityElement(children: .combine)
            .accessibilityLabel(Text("Address: \(model.address), \(model.district)"))
            Spacer(minLength: 8)
            Button("Change") { withAnimation(.snappy) { editingAddress = true } }
                .font(Fonts.app(14, .medium, relativeTo: .subheadline))
                .foregroundStyle(Palette.primaryDark)
                .frame(minWidth: 44, minHeight: 44)
                .accessibilityLabel("Change address")
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 10)
        .background(Palette.surface, in: .rect(cornerRadius: 16))
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(Palette.cardStroke, lineWidth: 1))
        .shadow(color: Palette.cardShadow, radius: 7, y: 4)
    }

    // MARK: Photos

    private var photoSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            SectionTitle("Show the problem", note: "Up to 3 photos")
                .padding(.top, 6)
            HStack(spacing: 8) {
                ForEach(model.photos) { photo in
                    Image(uiImage: photo.preview)
                        .resizable().scaledToFill()
                        .frame(width: 92, height: 92)
                        .clipShape(.rect(cornerRadius: 14))
                        .accessibilityLabel("Photo of the problem")
                        .overlay(alignment: .topTrailing) {
                            Button { model.removePhoto(photo) } label: {
                                Image(systemName: "xmark.circle.fill")
                                    .font(.system(size: 22))
                                    .symbolRenderingMode(.palette)
                                    .foregroundStyle(.white, Color.black.opacity(0.6))
                                    .frame(width: 44, height: 44, alignment: .topTrailing)
                                    .padding(4)
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel("Remove photo")
                        }
                }
                if model.photos.count < BookingFormModel.maxPhotos {
                    let isFirst = model.photos.isEmpty // read here: the picker draws its label outside the main actor
                    PhotosPicker(selection: $pickedPhotos, maxSelectionCount: BookingFormModel.maxPhotos - model.photos.count, matching: .images) {
                        VStack(spacing: 4) {
                            Image(systemName: "camera").font(.system(size: 22, weight: .medium))
                            Text(isFirst ? "Add a photo" : "Add").font(Fonts.app(13, .medium, relativeTo: .subheadline))
                        }
                        .foregroundStyle(Palette.primaryDark)
                        .frame(maxWidth: isFirst ? .infinity : 92, minHeight: 92)
                        .background(Palette.primaryTint, in: .rect(cornerRadius: 14))
                    }
                    .buttonStyle(.plain)
                }
            }
            Text("A clear photo helps the provider give you the right price.").font(Fonts.caption).foregroundStyle(Palette.muted)
            if let photoError = model.photoError { Text(photoError).font(Fonts.caption).foregroundStyle(Palette.danger) }
        }
    }

    // MARK: Note

    private var noteSection: some View {
        VStack(alignment: .leading, spacing: 8) {
            SectionTitle(isQuote ? "What is wrong?" : "Note for the provider", note: isQuote ? nil : "Optional")
                .padding(.top, 4)
            TextField(isQuote ? "For example: water drips from the AC in the bedroom since yesterday. It is on the wall." : "Two split units in the bedrooms. Please bring a ladder.",
                      text: $model.problem, axis: .vertical)
                .lineLimit(3...8)
                .font(Fonts.app(14, .regular, relativeTo: .body))
                .padding(12)
                .background(Palette.surface, in: .rect(cornerRadius: 14))
                .overlay(RoundedRectangle(cornerRadius: 14).stroke(focusedField == .problem ? Palette.primary : Palette.border, lineWidth: focusedField == .problem ? 1.5 : 1))
                .focused($focusedField, equals: .problem)
                .accessibilityLabel(isQuote ? Text("What is wrong?") : Text("Note for the provider"))
            if model.problem.count > 1800 {
                Text(verbatim: "\(model.problem.count)/2000").font(Fonts.caption).foregroundStyle(model.problem.count > 2000 ? Palette.danger : Palette.muted)
                    .frame(maxWidth: .infinity, alignment: .trailing)
            }
        }
    }

    private func send() async {
        focusedField = nil
        let sent = await model.send()
        // Something in the form has to change first (the time, or another booking), and the form says what.
        if sent || model.formNeedsChange { choosingProviders = false }
        if sent {
            RequestDraftStore.shared.clear()
            if let pin = model.pin {
                places.save(JobPlace(address: model.address.trimmingCharacters(in: .whitespaces), district: model.district, pin: pin))
            }
        }
    }
}

// MARK: - Pieces

/// Morning, afternoon or evening, to group the times like people think of them.
private enum PartOfDay: CaseIterable {
    case morning, afternoon, evening

    init(of date: Date) {
        let hour = CambodiaTime.calendar.component(.hour, from: date)
        self = hour < 12 ? .morning : (hour < 17 ? .afternoon : .evening)
    }

    var name: String {
        switch self {
        case .morning: String(localized: "Morning")
        case .afternoon: String(localized: "Afternoon")
        case .evening: String(localized: "Evening")
        }
    }
}

private struct SectionTitle: View {
    let title: LocalizedStringKey
    let note: LocalizedStringKey?

    init(_ title: LocalizedStringKey, note: LocalizedStringKey? = nil) {
        self.title = title
        self.note = note
    }

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 6) {
            Text(title).font(Fonts.headline).foregroundStyle(Palette.ink)
            if let note { Text(note).font(Fonts.app(13, .regular, relativeTo: .subheadline)).foregroundStyle(Palette.muted) }
        }
        .accessibilityAddTraits(.isHeader)
    }
}

private struct DayButton: View {
    let day: Date
    let selected: Bool
    let state: BookingFormModel.DayState
    let action: () -> Void

    private var off: Bool { state != .open }

    var body: some View {
        Button(action: action) {
            VStack(spacing: 0) {
                Text(day.formatted(Date.FormatStyle(locale: AppLanguage.current.locale, timeZone: CambodiaTime.zone).weekday(.abbreviated)))
                    .font(Fonts.caption)
                Text(day.formatted(Date.FormatStyle(timeZone: CambodiaTime.zone).day()))
                    .font(Fonts.app(18, .semibold, relativeTo: .headline))
            }
            .frame(width: 52, height: 64)
            .foregroundStyle(selected ? Palette.onPrimary : (off ? Palette.disabledText : Palette.ink))
            .background(selected ? Palette.primary : (off ? Palette.neutralTint : Palette.surface), in: .rect(cornerRadius: 16))
            .overlay {
                if !selected && !off { RoundedRectangle(cornerRadius: 16).stroke(Palette.border, lineWidth: 1) }
            }
        }
        .buttonStyle(.plain)
        .disabled(off)
        .accessibilityLabel(accessibilityText)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    private var accessibilityText: Text {
        switch state {
        case .open: Text(CambodiaTime.day(day))
        case .full: Text("\(CambodiaTime.day(day)), fully booked")
        case .closed: Text("\(CambodiaTime.day(day)), closed")
        }
    }
}

private struct SlotButton: View {
    let slot: SlotState
    let selected: Bool
    /// The customer's own booking with this provider that covers this time.
    let mine: Booking?
    let action: () -> Void

    var body: some View {
        if let mine {
            yours(mine)
        } else {
            pick
        }
    }

    /// The time the customer already asked for, and the times that would run into it.
    private func yours(_ booking: Booking) -> some View {
        let startsHere = booking.scheduledStart == slot.start
        let word = booking.status == .requested ? String(localized: "Requested") : String(localized: "Booked")
        return VStack(spacing: 0) {
            Text(CambodiaTime.time(slot.start)).font(Fonts.app(startsHere ? 13 : 14, .medium, relativeTo: .subheadline))
            if startsHere { Text(word).font(Fonts.app(11, .medium, relativeTo: .caption)) }
        }
        .lineLimit(1)
        .minimumScaleFactor(0.8)
        .frame(maxWidth: .infinity, minHeight: 44)
        .foregroundStyle(startsHere ? Palette.primaryDark : Palette.disabledText)
        .background(startsHere ? Palette.primaryTint : Palette.neutralTint, in: .rect(cornerRadius: 12))
        .overlay {
            if startsHere { RoundedRectangle(cornerRadius: 12).stroke(Palette.primaryBorder, lineWidth: 1.5) }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(startsHere ? Text(verbatim: "\(CambodiaTime.time(slot.start)), \(word)") : Text("\(CambodiaTime.time(slot.start)), overlaps your booking"))
    }

    private var pick: some View {
        Button(action: action) {
            Text(CambodiaTime.time(slot.start))
                .font(Fonts.app(14, .medium, relativeTo: .subheadline))
                .strikethrough(!slot.available)
                .frame(maxWidth: .infinity, minHeight: 44)
                .foregroundStyle(selected ? Palette.onPrimary : (slot.available ? Palette.ink : Palette.disabledText))
                .background(selected ? Palette.primary : (slot.available ? Palette.surface : Color.clear), in: .rect(cornerRadius: 12))
                .overlay {
                    if !selected {
                        RoundedRectangle(cornerRadius: 12)
                            .stroke(Palette.border, style: StrokeStyle(lineWidth: 1, dash: slot.available ? [] : [4, 3]))
                    }
                }
        }
        .buttonStyle(.plain)
        .disabled(!slot.available)
        .accessibilityLabel(slot.available ? Text(CambodiaTime.time(slot.start)) : Text("\(CambodiaTime.time(slot.start)), taken"))
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

/// The customer already has a booking with this provider: what it is, and a way to open it instead of asking twice.
private struct YourBookingCard: View {
    let booking: Booking
    /// The same job, asked for on any day; otherwise a booking on the day shown.
    let sameService: Bool
    let note: String?

    private var title: String {
        guard !sameService, let start = booking.scheduledStart else { return String(localized: "You already asked for this service") }
        return booking.status == .requested
            ? String(localized: "You already asked for \(CambodiaTime.time(start))")
            : String(localized: "You have a booking at \(CambodiaTime.time(start))")
    }

    private var details: String {
        let when = sameService ? booking.scheduledStart.map { CambodiaTime.when($0) } : nil
        return [booking.code, when, booking.status.label].compactMap { $0 }.joined(separator: ", ")
    }

    var body: some View {
        NavigationLink {
            BookingDetailView(booking: booking) { _ in }
        } label: {
            HStack(spacing: 12) {
                Image(systemName: "clock.badge.checkmark")
                    .font(.system(size: 18, weight: .semibold))
                    .foregroundStyle(Palette.primaryDark)
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 2) {
                    Text(title).font(Fonts.app(14, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.ink)
                    Text(verbatim: details).font(Fonts.caption).foregroundStyle(Palette.muted)
                    if let note { Text(note).font(Fonts.caption).foregroundStyle(Palette.muted) }
                }
                .multilineTextAlignment(.leading)
                Spacer(minLength: 8)
                Text("Open booking").font(Fonts.app(13, .semibold, relativeTo: .subheadline)).foregroundStyle(Palette.primaryDark)
            }
            .padding(12)
            .frame(minHeight: 44)
            .background(Palette.primaryTint, in: .rect(cornerRadius: 14))
        }
        .buttonStyle(.plain)
    }
}

/// Shown after the request was sent.
private struct BookingSentView: View {
    let created: BookingCreated
    let service: ServiceInfo
    let providerName: String
    /// How many providers got the request.
    let asked: Int
    /// Photos that did not reach the server; the request itself did.
    let photosMissing: Bool
    let done: () -> Void
    @State private var chatting = false

    private var isQuote: Bool { service.bookingType == .quoteBased }

    private var next: String {
        if created.requestGroupId != nil {
            return String(localized: "\(asked) providers got your request for \(service.title). They may ask something in the chat, then send a price. We'll let you know.")
        }
        return isQuote ? String(localized: "\(providerName) may ask you something in the chat, then sends a price for \(service.title). We'll let you know.")
                       : String(localized: "\(providerName) has 2 hours to answer your request for \(service.title). We'll let you know.")
    }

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
            Text(next)
                .font(Fonts.body)
                .foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
            if created.requestGroupId == nil {
                HStack(spacing: 8) {
                    Text("Booking").font(Fonts.label).foregroundStyle(Palette.muted)
                    Text(created.code).font(Fonts.headline).foregroundStyle(Palette.ink)
                    StatusPill(text: BookingStatus.requested.label, kind: .waiting)
                }
                .padding(14)
                .card()
            }
            if photosMissing {
                Text("Your request was sent, but a photo didn't go through. Send it in the chat.")
                    .font(Fonts.app(13, .medium, relativeTo: .subheadline))
                    .foregroundStyle(Palette.warning)
                    .multilineTextAlignment(.center)
            }
            Spacer()
            if let groupId = created.requestGroupId {
                NavigationLink("See your prices") {
                    PriceRequestView(groupId: groupId).toolbar(.visible, for: .navigationBar)
                }
                .buttonStyle(.primary)
                Button("Done", action: done).buttonStyle(.secondary)
            } else if isQuote {
                Button("Open the chat") { chatting = true }.buttonStyle(.primary)
                Button("Done", action: done).buttonStyle(.secondary)
            } else {
                Text("Follow it in the Bookings tab.").font(Fonts.caption).foregroundStyle(Palette.muted)
                Button("Done", action: done).buttonStyle(.primary)
            }
        }
        .padding(Metrics.screenPadding)
        .navigationDestination(isPresented: $chatting) {
            ChatView(opener: .booking(created.id, title: providerName))
                .toolbar(.visible, for: .navigationBar)
        }
    }
}

/// After an instant booking: the time is held, and paying makes it theirs. The payment opens by itself.
private struct InstantPayView: View {
    let created: BookingCreated
    let service: ServiceInfo
    let providerName: String
    let start: Date?
    let done: () -> Void
    @State private var paying = false
    @State private var opened = false
    @State private var paid = false

    private var time: String { start.map { CambodiaTime.when($0) } ?? "" }

    var body: some View {
        VStack(spacing: 20) {
            Spacer()
            Image(systemName: paid ? "checkmark" : "clock")
                .font(.system(size: 34, weight: .bold))
                .foregroundStyle(.white)
                .frame(width: 80, height: 80)
                .background(paid ? Palette.success : Palette.primary, in: .circle)
                .accessibilityHidden(true)
            Text(paid ? "Booked" : "Pay to book this time").font(Fonts.title).foregroundStyle(Palette.ink)
            Text(paid ? "\(providerName) comes on \(time). CamCare keeps your money safe until the job is done."
                      : "\(time) is kept for you for 15 minutes. If you don't pay, it's free for others again.")
                .font(Fonts.body)
                .foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
            Spacer()
            if paid {
                Text("Follow it in the Bookings tab.").font(Fonts.caption).foregroundStyle(Palette.muted)
                Button("Done", action: done).buttonStyle(.primary)
            } else {
                Button("Pay \(service.basePrice.map { Format.money($0, service.currency) } ?? "") with KHQR") { paying = true }.buttonStyle(.primary)
                Button("Not now", action: done).buttonStyle(.secondary)
            }
        }
        .padding(Metrics.screenPadding)
        .sheet(isPresented: $paying) {
            NavigationStack {
                KhqrPaymentView(bookingId: created.id, serviceTitle: service.title) { paid = true }
            }
        }
        .task {
            guard !opened else { return }
            opened = true
            paying = true
        }
    }
}

// MARK: - Model

@MainActor
@Observable
final class BookingFormModel {
    enum DayState { case open, full, closed }

    let service: ServiceInfo
    let days: [Date]
    var day: Date
    var slots: LoadState<[SlotState]> = .loading
    var selectedSlot: Slot?
    var address = ""
    var district = ""
    /// The exact place, set on the map. A booking needs it, to know that the provider travels there.
    var pin: MapPoint?
    /// The district the map gives for the pin. Nil when the map doesn't know it: only then the customer chooses one.
    private(set) var mapDistrict: String?
    var problem = ""
    /// Photos of the problem, sent with a price request. The backend takes up to 3 (ChatHandler.MaxRequestPhotos).
    private(set) var photos: [ProblemPhoto] = []
    private(set) var photoError: String?
    private(set) var photosMissing = false
    private(set) var usedDraft = false
    static let maxPhotos = 3
    private(set) var sending = false
    private(set) var error: String?
    private(set) var created: BookingCreated?
    /// Who else can do this job, and which of them (by service) get the same price request.
    private(set) var askable: LoadState<ProvidersToAsk> = .loading
    private(set) var alsoAsk: Set<UUID> = []
    /// The last try failed because of something on the form, not because of who was asked.
    private(set) var formNeedsChange = false
    /// Free and total times per day ("2026-12-19"). Empty if the server could not say: then every day can be picked.
    private(set) var dayInfo: [String: DayAvailability] = [:]
    /// The customer's open bookings with this provider, so the same time is not asked for twice.
    private(set) var mine: [Booking] = []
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

    func fill(from place: JobPlace) {
        if place.pin != pin { mapDistrict = nil }
        address = place.address
        district = place.district
        pin = place.pin
    }

    /// Starts from an earlier request that ended without a job. What is typed already is never replaced.
    func fill(from draft: RequestDraft) {
        guard problem.isEmpty, photos.isEmpty else { return }
        problem = draft.problem
        if service.bookingType == .quoteBased { photos = Array(draft.photos.prefix(Self.maxPhotos)) }
        usedDraft = true
    }

    /// The map's answer for a pin. It replaces a district chosen by hand; an answer for an earlier pin is ignored.
    func mapSays(district found: String?, at point: MapPoint) {
        guard point == pin else { return }
        mapDistrict = found
        if let found { district = found }
    }

    /// A price needs a few words about the problem; the backend has the same rule.
    var hasProblem: Bool { !problem.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }

    func addPhoto(_ data: Data?) {
        guard photos.count < Self.maxPhotos else { return }
        guard let data, let jpeg = PhotoPrep.jpeg(from: data), let preview = UIImage(data: jpeg) else {
            photoError = String(localized: "This photo could not be read. Try another one.")
            return
        }
        photoError = nil
        photos.append(ProblemPhoto(jpeg: jpeg, preview: preview))
    }

    func removePhoto(_ photo: ProblemPhoto) { photos.removeAll { $0.id == photo.id } }

    /// The request exists already, so a photo that fails never undoes it: the customer can send it in the chat.
    private func sendPhotos(to booking: UUID) async {
        for photo in photos {
            let sent: ChatMessage? = try? await api.upload("api/v1/bookings/\(booking.uuidString)/photos", file: photo.jpeg, field: "photo",
                                                           filename: "photo.jpg", mimeType: "image/jpeg")
            if sent == nil { photosMissing = true }
        }
    }

    var isLoadingAskable: Bool {
        if case .loading = askable { return true }
        return false
    }

    func toggle(_ provider: ProviderToAsk) {
        if alsoAsk.contains(provider.id) {
            alsoAsk.remove(provider.id)
        } else if alsoAsk.count + 1 < ProvidersToAsk.most {
            alsoAsk.insert(provider.id)
        }
    }

    /// Asked again each time the screen opens: the place or the time may have changed.
    func loadAskable() async {
        askable = .loading
        error = nil
        await refreshAskable()
    }

    private func refreshAskable() async {
        var query = [URLQueryItem(name: "district", value: district)]
        if let pin {
            query.append(URLQueryItem(name: "lat", value: String(pin.latitude)))
            query.append(URLQueryItem(name: "lng", value: String(pin.longitude)))
        }
        if let slot = selectedSlot {
            query.append(URLQueryItem(name: "start", value: slot.start.ISO8601Format()))
        }
        do throws(APIError) {
            let found: ProvidersToAsk = try await api.get("api/v1/services/\(service.id.uuidString)/providers-to-ask", query: query)
            keepAskable(found)
        } catch {
            if error.isCancelled { return } // the screen closed or refreshed: not a network problem
            alsoAsk = []
            askable = .failed(error.message)
        }
    }

    /// Someone who was chosen but can't take it any more is not asked.
    func keepAskable(_ found: ProvidersToAsk) {
        alsoAsk.formIntersection(found.others.map(\.id))
        askable = .loaded(found)
    }

    /// Keeps the open bookings with this provider out of all the customer's bookings.
    func keepMine(_ bookings: [Booking]) {
        mine = bookings.filter { $0.providerId == service.providerId && $0.status.isOpen }
        if let chosen = selectedSlot, myBooking(at: chosen) != nil { selectedSlot = nil }
    }

    /// The customer's own booking that a time would run into.
    func myBooking(at slot: Slot) -> Booking? { mine.first { $0.overlaps(slot) } }

    var mineOnDay: [Booking] {
        mine.filter { booking in
            guard let start = booking.scheduledStart, booking.id != sameRequest?.id else { return false }
            return CambodiaTime.calendar.isDate(start, inSameDayAs: day)
        }
    }

    /// Asking for the same service without a time again: likely the same job, so one at a time until it is paid.
    /// The backend has the same rule (RequestLimits).
    var sameRequest: Booking? {
        mine.first { $0.serviceId == service.id && !$0.status.isPaidJob && ($0.scheduledStart == nil || (selectedSlot == nil && service.bookingType == .quoteBased)) }
    }

    /// If this fails, the server still refuses a second request for the same time.
    func loadMine() async {
        guard let active = try? await BookingPage.allActive(api: api) else { return }
        keepMine(active)
    }

    func dayState(_ day: Date) -> DayState {
        guard let info = dayInfo[CambodiaTime.apiDate(day)] else { return .open }
        if info.total == 0 { return .closed }
        return info.free == 0 ? .full : .open
    }

    /// Today is grey although the provider works today: the screen says why.
    var tooLateToday: Bool {
        guard let today = days.first else { return false }
        return dayInfo[CambodiaTime.apiDate(today)]?.tooLate == true
    }

    /// True when the provider has no free time on any day shown, for example before they set their working hours.
    var nothingOpen: Bool {
        !dayInfo.isEmpty && days.allSatisfy { dayState($0) != .open }
    }

    /// Which days are full or closed, then moves to the first day that has a free time.
    func loadDays() async {
        guard let first = days.first,
              let list: [DayAvailability] = try? await api.get(
                "api/v1/services/\(service.id.uuidString)/availability/days",
                query: [URLQueryItem(name: "from", value: CambodiaTime.apiDate(first)), URLQueryItem(name: "days", value: String(days.count))])
        else { return }
        dayInfo = Dictionary(list.map { ($0.date, $0) }, uniquingKeysWith: { a, _ in a })
        if dayState(day) != .open, let open = days.first(where: { dayState($0) == .open }) {
            day = open
        }
    }

    func loadSlots() async {
        slots = .loading
        let wanted = day
        do throws(APIError) {
            let all: [SlotState] = try await api.get(
                "api/v1/services/\(service.id.uuidString)/availability",
                query: [URLQueryItem(name: "date", value: CambodiaTime.apiDate(wanted)), URLQueryItem(name: "include", value: "taken")])
            guard wanted == day else { return } // the customer picked another day meanwhile
            let sorted = all.sorted { $0.start < $1.start }
            slots = .loaded(sorted)
            if let chosen = selectedSlot, !sorted.contains(where: { $0.available && $0.slot == chosen }) { selectedSlot = nil }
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
            let latitude: Double?
            let longitude: Double?
            let alsoServiceIds: [UUID]
        }

        let note = problem.trimmingCharacters(in: .whitespacesAndNewlines)
        guard note.count <= 2000 else {
            error = String(localized: "Please shorten the description to 2000 characters.")
            formNeedsChange = true
            return false
        }

        sending = true
        formNeedsChange = false
        defer { sending = false }
        do throws(APIError) {
            let booking: BookingCreated = try await api.post("api/v1/bookings", body: Body(
                serviceId: service.id,
                addressLine: address.trimmingCharacters(in: .whitespaces),
                addressDistrict: district,
                problemDescription: note.isEmpty ? nil : note,
                preferredStart: selectedSlot?.start,
                preferredEnd: selectedSlot?.end,
                latitude: pin?.latitude,
                longitude: pin?.longitude,
                alsoServiceIds: Array(alsoAsk)))
            await sendPhotos(to: booking.id)
            created = booking
            error = nil
            return true
        } catch where error.code == "booking.slot_unavailable" || error.code == "booking.slot_taken" {
            self.error = String(localized: "Someone just took this time. Choose another one.")
            formNeedsChange = true
            selectedSlot = nil
            await loadSlots()
            return false
        } catch where error.code == "booking.provider_busy" {
            await refreshAskable()
            self.error = String(localized: "One of the providers you chose is not free at that time any more. Choose again.")
            return false
        } catch where error.code == "booking.already_requested" {
            self.error = String(localized: "You already asked this provider for this time. Open that booking, or choose another time.")
            formNeedsChange = true
            await loadMine()
            return false
        } catch where error.code == "booking.pay_first" {
            self.error = String(localized: "You have a booking that waits for your payment. Pay it or cancel it first.")
            await loadMine()
            return false
        } catch where error.code == "booking.too_many_waiting" {
            self.error = String(localized: "You have 5 requests waiting for an answer. Wait for one, or cancel one, before you send another.")
            return false
        } catch {
            self.error = error.message
            return false
        }
    }
}
