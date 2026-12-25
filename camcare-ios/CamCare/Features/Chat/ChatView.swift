import PhotosUI
import SwiftUI

/// One chat: messages with day headers, photos, quotation cards and "Seen", plus a composer for text and photos.
struct ChatView: View {
    @State private var model: ChatModel
    @State private var pickedPhoto: PhotosPickerItem?
    @State private var viewing: URL?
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
    }

    // MARK: Messages

    private var messageList: some View {
        ScrollViewReader { proxy in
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
                    ForEach(Array(model.messages.enumerated()), id: \.element.id) { index, message in
                        let previous = index > 0 ? model.messages[index - 1] : nil
                        if previous.map({ !CambodiaTime.calendar.isDate($0.sentAt, inSameDayAs: message.sentAt) }) ?? true {
                            DayHeader(date: message.sentAt)
                        }
                        MessageRow(message: message,
                                   isMine: message.senderId == center.myId,
                                   showSeen: message.id == lastSeenMineId,
                                   otherName: model.opener.title,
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
    let onOpenPhoto: (URL) -> Void
    let onPhotoFailed: () -> Void

    var body: some View {
        switch message.kind {
        case .system:
            Text(message.body ?? "")
                .font(Fonts.caption)
                .foregroundStyle(Palette.muted)
                .multilineTextAlignment(.center)
                .padding(.horizontal, 24)
                .padding(.vertical, 6)
                .frame(maxWidth: .infinity)
        case .quotation:
            if let quote = message.quotation {
                QuotationBubble(quote: quote)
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

private struct QuotationBubble: View {
    let quote: QuotationCardInfo

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Label(quote.versionNo == 1 ? "Quotation" : "Quotation, version \(quote.versionNo)", systemImage: "doc.text")
                    .font(Fonts.label).foregroundStyle(Palette.primaryDark)
                Spacer(minLength: 12)
                StatusPill(text: statusText, kind: quote.status == .pending ? .active : (quote.status == .accepted ? .done : .ended))
            }
            Text(Format.money(quote.total, quote.currency)).font(Fonts.title).foregroundStyle(Palette.ink)
            if quote.status == .pending {
                Text("See every line, then accept, ask for a new price, or decline.").font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            if let bookingId = quote.bookingId {
                NavigationLink {
                    BookingLoaderView(bookingId: bookingId)
                } label: {
                    Text("View quotation")
                        .font(Fonts.label)
                        .frame(maxWidth: .infinity, minHeight: 44)
                        .foregroundStyle(quote.status == .pending ? Palette.onPrimary : Palette.primaryDark)
                        .background(quote.status == .pending ? Palette.primary : Palette.primaryTint, in: .rect(cornerRadius: 12))
                }
                .buttonStyle(.plain)
            }
        }
        .padding(14)
        .frame(maxWidth: 280, alignment: .leading)
        .card()
    }

    private var statusText: String {
        switch quote.status {
        case .pending: String(localized: "Waiting for you")
        case .accepted: String(localized: "Accepted")
        case .revisionRequested: String(localized: "New price asked")
        case .rejected: String(localized: "Declined")
        case .expired: String(localized: "Expired")
        case .superseded: String(localized: "Replaced")
        case .unknown: String(localized: "Updated")
        }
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
private struct PhotoViewer: View {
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
