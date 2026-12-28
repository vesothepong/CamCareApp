import PhotosUI
import SwiftUI

/// One chat: messages with day headers, photos, request and price cards, and "Seen", plus a composer for text and photos.
struct ChatView: View {
    @State private var model: ChatModel
    @State private var pickedPhoto: PhotosPickerItem?
    @State private var viewing: URL?
    @State private var paying: QuotationCardInfo?
    @State private var payingExtra: ExtraWork?
    @State private var refusing: QuotationCardInfo?
    @State private var listenerId: UUID?
    @FocusState private var composing: Bool
    @Environment(ChatCenter.self) private var center
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    init(opener: ChatOpener) {
        _model = State(initialValue: ChatModel(opener: opener))
    }

    var body: some View {
        Group {
            switch model.load {
            case .loading:
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            case .failed(let message):
                ErrorStateView(message: message) { Task { await model.open() } }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            case .ready:
                messageList
                    .safeAreaInset(edge: .bottom, spacing: 0) { composer }
            }
        }
        .background(Palette.page)
        .navigationTitle(model.opener.title)
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if let subtitle = model.opener.subtitle {
                ToolbarItem(placement: .principal) {
                    VStack(spacing: 0) {
                        Text(model.opener.title).font(Fonts.headline).foregroundStyle(Palette.ink)
                        Text(subtitle).font(Fonts.caption).foregroundStyle(Palette.muted)
                    }
                    .accessibilityElement(children: .combine)
                }
            }
        }
        .task {
            await model.appear()
            guard let id = model.conversation?.id else { return }
            center.openConversationId = id
            center.markedRead(id)
            await model.markRead()
        }
        .onAppear {
            listenerId = center.listen { [model, center] event in
                Task { await model.handle(event, myId: center.myId) }
            }
            if let id = model.conversation?.id { center.openConversationId = id }
        }
        .onDisappear {
            if let listenerId { center.stopListening(listenerId) }
            if center.openConversationId == model.conversation?.id { center.openConversationId = nil }
        }
        .onChange(of: pickedPhoto) { _, item in
            guard let item else { return }
            pickedPhoto = nil
            Task {
                if let data = try? await item.loadTransferable(type: Data.self) {
                    await model.sendPhoto(data)
                }
            }
        }
        .fullScreenCover(item: $viewing) { url in
            PhotoViewer(url: url)
        }
        .sheet(item: $paying, onDismiss: { Task { await model.reloadLatest() } }) { price in
            if let bookingId = price.bookingId {
                NavigationStack {
                    KhqrPaymentView(bookingId: bookingId, serviceTitle: nil) {
                        Task { await model.reloadLatest() }
                    }
                }
            }
        }
        .sheet(item: $payingExtra, onDismiss: { Task { await model.reloadLatest() } }) { extra in
            NavigationStack {
                KhqrPaymentView(extra: extra) { Task { await model.reloadLatest() } }
            }
        }
        .confirmationDialog("Say no to this price? Your request ends.", isPresented: Binding(get: { refusing != nil }, set: { if !$0 { refusing = nil } }),
                            titleVisibility: .visible, presenting: refusing) { price in
            Button("No, thank you", role: .destructive) { Task { _ = await model.answer(price, accept: false) } }
            Button("Keep talking", role: .cancel) {}
        } message: { _ in
            Text("If the price is too high, you can write to the provider first. They can send a new price.")
        }
    }

    private func acceptAndPay(_ price: QuotationCardInfo) async {
        if price.step() == .pay {
            paying = price
        } else if await model.answer(price, accept: true) {
            paying = price
        }
    }

    // MARK: Messages

    private var messageList: some View {
        let lines = ChatLines(model.messages)
        return ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(spacing: 6) {
                    if model.hasOlder {
                        ProgressView()
                            .padding(8)
                            .task { await model.loadOlder() }
                    }
                    if model.messages.isEmpty && model.outgoing.isEmpty {
                        emptyState
                    }
                    ForEach(Array(lines.shown.enumerated()), id: \.element.id) { index, message in
                        let previous = index > 0 ? lines.shown[index - 1] : nil
                        if previous.map({ !CambodiaTime.calendar.isDate($0.sentAt, inSameDayAs: message.sentAt) }) ?? true {
                            DayHeader(date: message.sentAt)
                        }
                        MessageRow(message: message,
                                   isMine: message.senderId == center.myId,
                                   showSeen: message.id == lastSeenMineId,
                                   otherName: model.opener.title,
                                   photos: message.bookingId.flatMap { lines.photos[$0] } ?? [],
                                   answering: model.answering != nil && model.answering == message.quotation?.versionId,
                                   priceError: message.quotation?.step() == .answer ? model.priceError : nil,
                                   decliningExtra: model.decliningExtra != nil && model.decliningExtra == message.extra?.id,
                                   extraError: message.extra?.status == .asked ? model.extraError : nil,
                                   onPayExtra: { payingExtra = $0 },
                                   onDeclineExtra: { extra in Task { await model.declineExtra(extra) } },
                                   onAccept: { price in Task { await acceptAndPay(price) } },
                                   onRefuse: { refusing = $0 },
                                   onOpenPhoto: { viewing = $0 },
                                   onPhotoFailed: { Task { await model.refreshPhotoLinks() } })
                    }
                    ForEach(model.outgoing) { message in
                        OutgoingRow(message: message,
                                    onRetry: { Task { await model.retry(message) } },
                                    onDiscard: { model.discard(message) })
                    }
                    Color.clear.frame(height: 1).id(Self.bottomId)
                }
                .padding(.horizontal, 12)
                .padding(.vertical, 8)
            }
            .defaultScrollAnchor(.bottom)
            .scrollDismissesKeyboard(.interactively)
            .onChange(of: model.newestChange) {
                if reduceMotion {
                    proxy.scrollTo(Self.bottomId, anchor: .bottom)
                } else {
                    withAnimation(.easeOut(duration: 0.25)) { proxy.scrollTo(Self.bottomId, anchor: .bottom) }
                }
            }
        }
    }

    private static let bottomId = "bottom"

    /// "Seen" goes under the person's last message that the other side has read.
    private var lastSeenMineId: UUID? {
        model.messages.last(where: { $0.senderId == center.myId && $0.readAt != nil })?.id
    }

    private var emptyState: some View {
        VStack(spacing: 8) {
            Image(systemName: "bubble.left.and.bubble.right")
                .font(.system(size: 36)).foregroundStyle(Palette.primary)
                .accessibilityHidden(true)
            Text("Say hello").font(Fonts.headline).foregroundStyle(Palette.ink)
            Text("Ask about the job, share a photo of the problem, or agree on a time.")
                .font(Fonts.body).foregroundStyle(Palette.muted).multilineTextAlignment(.center)
        }
        .padding(.vertical, 60)
        .padding(.horizontal, 24)
    }

    // MARK: Composer

    @ViewBuilder private var composer: some View {
        VStack(spacing: 0) {
            Divider()
            if !center.isLive {
                Label("Reconnecting… new messages may arrive late.", systemImage: "wifi.exclamationmark")
                    .font(Fonts.caption).foregroundStyle(Palette.warning)
                    .padding(.top, 6)
            }
            if model.canWrite {
                HStack(alignment: .bottom, spacing: 8) {
                    PhotosPicker(selection: $pickedPhoto, matching: .images) {
                        Image(systemName: "photo")
                            .font(.system(size: 20))
                            .foregroundStyle(Palette.primary)
                            .frame(width: 44, height: 44)
                    }
                    .accessibilityLabel("Send a photo")

                    TextField("Message", text: $model.draft, axis: .vertical)
                        .font(Fonts.body)
                        .lineLimit(1...5)
                        .focused($composing)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 10)
                        .background(Palette.page, in: .rect(cornerRadius: 22))
                        .overlay(RoundedRectangle(cornerRadius: 22).stroke(Palette.border))

                    Button {
                        Task { await model.sendDraft() }
                    } label: {
                        Image(systemName: "arrow.up.circle.fill")
                            .font(.system(size: 32))
                            .foregroundStyle(canSend ? Palette.primary : Palette.disabled)
                            .frame(width: 44, height: 44)
                    }
                    .disabled(!canSend)
                    .accessibilityLabel("Send")
                }
                .padding(.horizontal, 8)
                .padding(.vertical, 6)
            } else {
                Text("This chat is closed. You can still read it.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
                    .multilineTextAlignment(.center)
                    .padding(14)
                    .frame(maxWidth: .infinity)
            }
        }
        .background(Palette.surface)
    }

    private var canSend: Bool {
        !model.draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }
}

// MARK: - Rows

private struct DayHeader: View {
    let date: Date

    var body: some View {
        Text(label)
            .font(Fonts.app(12, .medium, relativeTo: .caption))
            .foregroundStyle(Palette.muted)
            .padding(.horizontal, 10)
            .padding(.vertical, 4)
            .background(Palette.neutralTint, in: .capsule)
            .padding(.vertical, 8)
            .accessibilityAddTraits(.isHeader)
    }

    private var label: String {
        let calendar = CambodiaTime.calendar
        if calendar.isDateInToday(date) { return String(localized: "Today") }
        if calendar.isDateInYesterday(date) { return String(localized: "Yesterday") }
        return CambodiaTime.day(date)
    }
}

private struct MessageRow: View {
    let message: ChatMessage
    let isMine: Bool
    let showSeen: Bool
    let otherName: String
    /// For a request's card: the photos sent with it.
    let photos: [URL]
    let answering: Bool
    let priceError: String?
    let decliningExtra: Bool
    let extraError: String?
    let onPayExtra: (ExtraWork) -> Void
    let onDeclineExtra: (ExtraWork) -> Void
    let onAccept: (QuotationCardInfo) -> Void
    let onRefuse: (QuotationCardInfo) -> Void
    let onOpenPhoto: (URL) -> Void
    let onPhotoFailed: () -> Void

    var body: some View {
        switch message.kind {
        case .system where message.request != nil:
            if let request = message.request {
                RequestBubble(request: request, photos: photos, onOpenPhoto: onOpenPhoto, onPhotoFailed: onPhotoFailed)
                    .frame(maxWidth: .infinity, alignment: isMine ? .trailing : .leading)
            }
        case .system where message.extra != nil:
            if let extra = message.extra {
                ExtraWorkCard(extra: extra, busy: decliningExtra, error: extraError, onPay: { onPayExtra(extra) }, onDecline: { onDeclineExtra(extra) })
                    .frame(maxWidth: 310)
                    .frame(maxWidth: .infinity, alignment: isMine ? .trailing : .leading)
            }
        case .system:
            Text(ChatNote.text(message.body ?? ""))
                .font(Fonts.caption)
                .foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
                .padding(.horizontal, 24)
                .padding(.vertical, 6)
                .frame(maxWidth: .infinity)
        case .quotation:
            if let quote = message.quotation {
                PriceBubble(price: quote, busy: answering, error: priceError, onAccept: { onAccept(quote) }, onRefuse: { onRefuse(quote) })
                    .frame(maxWidth: .infinity, alignment: isMine ? .trailing : .leading)
            }
        default:
            VStack(alignment: isMine ? .trailing : .leading, spacing: 3) {
                bubble
                HStack(spacing: 4) {
                    Text(CambodiaTime.time(message.sentAt))
                    if showSeen { Text("· Seen") }
                }
                .font(Fonts.app(11, .regular, relativeTo: .caption2))
                .foregroundStyle(Palette.muted)
            }
            .frame(maxWidth: .infinity, alignment: isMine ? .trailing : .leading)
            .padding(isMine ? .leading : .trailing, 48)
            .accessibilityElement(children: .combine)
            .accessibilityLabel(accessibilityText)
        }
    }

    @ViewBuilder private var bubble: some View {
        if message.kind == .photo, let url = message.photoUrl {
            Button { onOpenPhoto(url) } label: {
                AsyncImage(url: url) { phase in
                    switch phase {
                    case .success(let image):
                        image.resizable().scaledToFill()
                    case .failure:
                        VStack(spacing: 6) {
                            Image(systemName: "photo.badge.exclamationmark")
                            Text("Photo didn't load").font(Fonts.caption)
                        }
                        .foregroundStyle(Palette.muted)
                        .onAppear(perform: onPhotoFailed)
                    default:
                        ProgressView()
                    }
                }
                .frame(width: 220, height: 220)
                .background(Palette.neutralTint)
                .clipShape(.rect(cornerRadius: 18))
            }
            .buttonStyle(.plain)
            .accessibilityHint("Opens the photo full screen")
            if let caption = message.body, !caption.isEmpty { textBubble(caption) }
        } else {
            textBubble(message.body ?? "")
        }
    }

    private func textBubble(_ text: String) -> some View {
        Text(text)
            .font(Fonts.body)
            .foregroundStyle(isMine ? Color.white : Palette.ink)
            .padding(.horizontal, 14)
            .padding(.vertical, 9)
            .background(isMine ? Palette.primary : Palette.surface,
                        in: UnevenRoundedRectangle(topLeadingRadius: 18, bottomLeadingRadius: isMine ? 18 : 6,
                                                   bottomTrailingRadius: isMine ? 6 : 18, topTrailingRadius: 18))
            .overlay {
                if !isMine {
                    UnevenRoundedRectangle(topLeadingRadius: 18, bottomLeadingRadius: 6, bottomTrailingRadius: 18, topTrailingRadius: 18)
                        .stroke(Palette.border)
                }
            }
            .textSelection(.enabled)
    }

    private var accessibilityText: String {
        let who = isMine ? String(localized: "You") : otherName
        let what = message.kind == .photo ? String(localized: "sent a photo") : (message.body ?? "")
        let seen = showSeen ? String(localized: ", seen") : ""
        return "\(who), \(CambodiaTime.time(message.sentAt)): \(what)\(seen)"
    }
}

/// What the customer asked, with their photos and where the request stands.
private struct RequestBubble: View {
    let request: RequestCardInfo
    let photos: [URL]
    let onOpenPhoto: (URL) -> Void
    let onPhotoFailed: () -> Void

    private var service: String? {
        Format.apiLanguage == "km" ? request.serviceTitleKm ?? request.serviceTitle : request.serviceTitle
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline) {
                Text("You asked for a price").font(Fonts.headline).foregroundStyle(Palette.ink)
                Spacer(minLength: 8)
                StatusPill(text: request.choseAnother == true ? String(localized: "Closed") : request.status == .requested ? String(localized: "Waiting") : request.status.label, kind: request.status.pillKind)
            }
            if let service { Text(service).font(Fonts.caption).foregroundStyle(Palette.muted) }
            if !photos.isEmpty {
                HStack(spacing: 6) {
                    ForEach(photos, id: \.self) { url in
                        Button { onOpenPhoto(url) } label: {
                            AsyncImage(url: url) { phase in
                                switch phase {
                                case .success(let image): image.resizable().scaledToFill()
                                case .failure: Image(systemName: "photo.badge.exclamationmark").foregroundStyle(Palette.muted).onAppear(perform: onPhotoFailed)
                                default: ProgressView()
                                }
                            }
                            .frame(maxWidth: .infinity)
                            .frame(height: photos.count == 1 ? 160 : 90)
                            .background(Palette.neutralTint)
                            .clipShape(.rect(cornerRadius: 12))
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel("Photo of the problem")
                        .accessibilityHint("Opens the photo full screen")
                    }
                }
            }
            if let problem = request.problem { Text(problem).font(Fonts.body).foregroundStyle(Palette.ink) }
            Label(request.start.map { CambodiaTime.when($0) } ?? String(localized: "Any time that suits them"), systemImage: "calendar")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
            NavigationLink {
                BookingLoaderView(bookingId: request.bookingId)
            } label: {
                Text("Open booking").font(Fonts.label).foregroundStyle(Palette.primaryDark).frame(minHeight: 44)
            }
            .buttonStyle(.plain)
        }
        .padding(14)
        .frame(maxWidth: 310, alignment: .leading)
        .card()
    }
}

/// The provider's price. Everything the customer needs is on it: the lines, the time, and the two answers.
private struct PriceBubble: View {
    let price: QuotationCardInfo
    let busy: Bool
    let error: String?
    let onAccept: () -> Void
    let onRefuse: () -> Void

    var body: some View {
        let step = price.step()
        let open = step == .answer || step == .pay
        let newTime = step == .answer ? price.newTime : nil
        VStack(alignment: .leading, spacing: 10) {
            HStack(alignment: .firstTextBaseline) {
                Text(newTime?.samePrice == true ? "New time" : "Price").font(Fonts.headline).foregroundStyle(Palette.ink)
                Spacer(minLength: 8)
                StatusPill(text: Self.label(step), kind: open ? .active : (step == .paid ? .done : .ended))
            }
            if let newTime { NewTimeNote(change: newTime) }
            if step != .replaced, let lines = price.lines {
                ForEach(Array(lines.enumerated()), id: \.offset) { _, line in
                    HStack(alignment: .firstTextBaseline) {
                        Text(line.description)
                        Spacer(minLength: 12)
                        Text(Format.money(line.amount, price.currency))
                    }
                    .font(Fonts.body).foregroundStyle(Palette.ink)
                }
                Divider()
            }
            HStack(alignment: .firstTextBaseline) {
                Text("Total").font(Fonts.headline)
                Spacer(minLength: 12)
                Text(Format.money(price.total, price.currency)).font(Fonts.app(20, .semibold, relativeTo: .title3))
            }
            .foregroundStyle(step == .replaced ? Palette.muted : Palette.ink)
            if newTime?.samePrice == true {
                Text("The price is the same.").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            if step != .replaced, newTime == nil, let start = price.jobStart {
                Label("Job time: \(CambodiaTime.when(start))", systemImage: "calendar").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            if let note = price.note, !note.isEmpty {
                Text(verbatim: "“\(note)”").font(Fonts.body).foregroundStyle(Palette.muted)
            }
            if open {
                PayInAppNote()
                if let error { Text(error).font(Fonts.caption).foregroundStyle(Palette.danger) }
                Button(action: onAccept) {
                    if busy {
                        ProgressView().tint(Palette.onPrimary)
                    } else {
                        if let newTime {
                            Text("Accept \(newTime.short) and pay \(Format.money(price.total, price.currency))")
                        } else {
                            Text(step == .pay ? "Pay \(Format.money(price.total, price.currency))" : "Accept and pay \(Format.money(price.total, price.currency))")
                        }
                    }
                }
                .buttonStyle(.primary)
                .disabled(busy)
                if step == .answer {
                    Button("No, thank you", action: onRefuse).buttonStyle(.secondary).disabled(busy)
                }
            } else if step == .paid, let bookingId = price.bookingId {
                NavigationLink {
                    BookingLoaderView(bookingId: bookingId)
                } label: {
                    Text("Open booking").font(Fonts.label).foregroundStyle(Palette.primaryDark).frame(minHeight: 44)
                }
                .buttonStyle(.plain)
            }
        }
        .padding(14)
        .frame(maxWidth: 310, alignment: .leading)
        .card()
        .opacity(step == .replaced ? 0.75 : 1)
    }

    static func label(_ step: QuotationCardInfo.Step) -> String {
        switch step {
        case .answer: String(localized: "Your turn")
        case .pay: String(localized: "Waiting for payment")
        case .paid: String(localized: "Paid")
        case .replaced: String(localized: "Replaced")
        case .declined: String(localized: "You said no")
        case .tooLate: String(localized: "Expired")
        case .ended: String(localized: "Ended")
        }
    }
}

/// The provider changed the time: the old one crossed out, the new one large. A small grey line is easy to miss.
struct NewTimeNote: View {
    let change: NewTime

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(CambodiaTime.dayAndTime(change.old)).font(Fonts.caption).strikethrough()
            Label(CambodiaTime.dayAndTime(change.new), systemImage: "clock.fill").font(Fonts.app(17, .semibold, relativeTo: .headline))
            Text("The provider changed the time. Is this OK for you?").font(Fonts.caption)
        }
        .foregroundStyle(Palette.warning)
        .fixedSize(horizontal: false, vertical: true)
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(Palette.warningTint, in: .rect(cornerRadius: Metrics.fieldRadius))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(Text("The provider changed the time from \(CambodiaTime.dayAndTime(change.old)) to \(CambodiaTime.dayAndTime(change.new)). Is this OK for you?"))
    }
}

/// Wherever a price is paid: money given outside the app can't be protected.
struct PayInAppNote: View {
    var body: some View {
        Label("Pay only in CamCare. We can't refund money paid outside the app.", systemImage: "lock.shield")
            .font(Fonts.caption)
            .foregroundStyle(Palette.muted)
            .fixedSize(horizontal: false, vertical: true)
    }
}

private struct OutgoingRow: View {
    let message: OutgoingMessage
    let onRetry: () -> Void
    let onDiscard: () -> Void

    var body: some View {
        VStack(alignment: .trailing, spacing: 3) {
            Group {
                if let preview = message.preview {
                    Image(uiImage: preview)
                        .resizable().scaledToFill()
                        .frame(width: 220, height: 220)
                        .clipShape(.rect(cornerRadius: 18))
                } else if let text = message.text {
                    Text(text)
                        .font(Fonts.body)
                        .foregroundStyle(.white)
                        .padding(.horizontal, 14)
                        .padding(.vertical, 9)
                        .background(Palette.primary, in: UnevenRoundedRectangle(topLeadingRadius: 18, bottomLeadingRadius: 18,
                                                                                bottomTrailingRadius: 6, topTrailingRadius: 18))
                }
            }
            .opacity(message.failure == nil ? 0.6 : 1)

            if let failure = message.failure {
                Text(failure).font(Fonts.caption).foregroundStyle(Palette.danger).multilineTextAlignment(.trailing)
                HStack(spacing: 16) {
                    if message.text != nil || message.photo != nil {
                        Button("Try again", action: onRetry)
                    }
                    Button("Remove", role: .destructive, action: onDiscard)
                }
                .font(Fonts.label)
                .frame(minHeight: 44)
            } else {
                Text("Sending…").font(Fonts.app(11, .regular, relativeTo: .caption2)).foregroundStyle(Palette.muted)
            }
        }
        .frame(maxWidth: .infinity, alignment: .trailing)
        .padding(.leading, 48)
    }
}

/// A chat photo on black, as large as it fits.
struct PhotoViewer: View {
    let url: URL
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        ZStack(alignment: .topTrailing) {
            Color.black.ignoresSafeArea()
            AsyncImage(url: url) { image in
                image.resizable().scaledToFit()
            } placeholder: {
                ProgressView().tint(.white)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            Button {
                dismiss()
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 17, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 44, height: 44)
                    .background(.white.opacity(0.2), in: .circle)
            }
            .accessibilityLabel("Close")
            .padding()
        }
    }
}

extension URL: @retroactive Identifiable {
    public var id: String { absoluteString }
}
