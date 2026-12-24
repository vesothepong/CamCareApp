import PhotosUI
import SwiftUI

/// Where CamCare sends a refund: read from the customer's KHQR, or typed in (bank or wallet, name, and number or Bakong ID).
/// The server keeps the number encrypted and only ever shows its last digits again.
struct RefundAccountView: View {
    let bookingId: UUID
    let current: RefundAccount?
    let onSaved: (BookingMoney) -> Void

    static let banks = ["ABA", "ACLEDA", "Wing", "Bakong", "Canadia", "Prince", "Sathapana", "Chip Mong", "TrueMoney"]

    @Environment(\.dismiss) private var dismiss
    @State private var bank: String
    @State private var otherBank: String
    @State private var isOther: Bool
    @State private var name: String
    @State private var number = ""
    @State private var photo: PhotosPickerItem?
    /// The text of the KHQR found in the chosen photo. While set, it is saved instead of the typed account.
    @State private var khqr: String?
    @State private var reading = false
    @State private var photoProblem: String?
    @State private var saving = false
    @State private var error: APIError?

    init(bookingId: UUID, current: RefundAccount?, onSaved: @escaping (BookingMoney) -> Void) {
        self.bookingId = bookingId
        self.current = current
        self.onSaved = onSaved
        let saved = current?.bankName ?? ""
        let listed = Self.banks.contains(saved)
        _bank = State(initialValue: listed ? saved : "")
        _otherBank = State(initialValue: listed ? "" : saved)
        _isOther = State(initialValue: !listed && !saved.isEmpty)
        _name = State(initialValue: current?.accountName ?? "")
    }

    private var chosenBank: String { isOther ? otherBank : bank }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                Text("CamCare sends your refund here. Check it carefully: money sent to a wrong account is hard to get back.")
                    .font(Fonts.body).foregroundStyle(Palette.muted)

                if let khqr, let owner = KhqrOwner(khqr: khqr) {
                    scanned(khqr, owner)
                } else {
                    uploadKhqr
                    HStack(spacing: 12) {
                        Rectangle().fill(Palette.border).frame(height: 1)
                        Text("or type the account").font(Fonts.caption).foregroundStyle(Palette.muted).fixedSize()
                        Rectangle().fill(Palette.border).frame(height: 1)
                    }
                    typedAccount
                }

                if let error, khqr != nil || !["refund.bank", "refund.name", "refund.number"].contains(error.code) {
                    Text(error.message).font(Fonts.app(13, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.danger)
                }
                Button {
                    Task { await save() }
                } label: {
                    if saving { ProgressView().tint(.white) } else { Text("Save refund account") }
                }
                .buttonStyle(.primary)
                .disabled(saving)
                Label("Stored encrypted and kept for your next refund. The provider never sees it. CamCare never asks for your PIN or password.", systemImage: "lock.fill")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            .padding(Metrics.screenPadding)
        }
        .scrollDismissesKeyboard(.interactively)
        .background(Palette.page)
        .navigationTitle("Refund account")
        .onChange(of: photo) { _, picked in
            if let picked { Task { await read(picked) } }
        }
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
        }
    }

    /// The quick way: a photo or screenshot of the customer's own KHQR.
    private var uploadKhqr: some View {
        VStack(alignment: .leading, spacing: 8) {
            PhotosPicker(selection: $photo, matching: .images) {
                HStack(spacing: 12) {
                    Image(systemName: "qrcode").font(.system(size: 26)).accessibilityHidden(true)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("Upload your KHQR").font(Fonts.headline)
                        Text("Fastest: the name and bank fill in by themselves.").font(Fonts.caption)
                    }
                    Spacer(minLength: 0)
                    if reading { ProgressView() } else { Image(systemName: "photo.on.rectangle").accessibilityHidden(true) }
                }
                .foregroundStyle(Palette.primaryDark)
                .padding(14)
                .frame(maxWidth: .infinity, minHeight: 64)
                .background(Palette.primaryTint, in: .rect(cornerRadius: Metrics.fieldRadius))
            }
            .buttonStyle(.plain)
            .disabled(reading || saving)
            if let photoProblem {
                Text(photoProblem).font(Fonts.app(13, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.danger)
            }
            Text("In your bank app, open the QR you use to receive money, without an amount, and save it to Photos.")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
        }
    }

    /// Shown after a KHQR was read, so the customer checks the name before saving.
    private func scanned(_ khqr: String, _ owner: KhqrOwner) -> some View {
        VStack(spacing: 12) {
            if let image = QRCode.image(for: khqr, side: 160) {
                Image(uiImage: image).resizable().interpolation(.none).scaledToFit().frame(width: 160, height: 160)
                    .accessibilityLabel(Text("Your KHQR"))
            }
            VStack(spacing: 2) {
                Text(verbatim: owner.name).font(Fonts.headline).foregroundStyle(Palette.ink)
                Text(verbatim: owner.bank).font(Fonts.caption).foregroundStyle(Palette.muted)
            }
            Text("Is this your name? The refund goes to this account.")
                .font(Fonts.body).foregroundStyle(Palette.ink).multilineTextAlignment(.center)
            Button("Use another account") {
                self.khqr = nil
                photo = nil
                error = nil
            }
            .font(Fonts.label)
            .foregroundStyle(Palette.primaryDark)
            .frame(minHeight: 44)
            .disabled(saving)
        }
        .padding(16)
        .frame(maxWidth: .infinity)
        .card()
    }

    @ViewBuilder private var typedAccount: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Bank or wallet").font(Fonts.label).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
            FlowLayout(spacing: 8) {
                ForEach(Self.banks, id: \.self) { item in
                    Chip(text: item, on: !isOther && bank == item) {
                        bank = item
                        isOther = false
                    }
                    .accessibilityAddTraits(!isOther && bank == item ? [.isSelected] : [])
                }
                Chip(text: String(localized: "Other"), on: isOther) { isOther = true }
                    .accessibilityAddTraits(isOther ? [.isSelected] : [])
            }
            if !isOther, let problem = message(for: "refund.bank") {
                Text(problem).font(Fonts.app(12, .medium, relativeTo: .caption)).foregroundStyle(Palette.danger)
            }
        }
        if isOther {
            AppTextField(label: "Name of your bank or wallet", text: $otherBank, error: message(for: "refund.bank"))
        }
        AppTextField(label: "Name on the account", text: $name, prompt: "SOK DARA", error: message(for: "refund.name"))
            .textInputAutocapitalization(.characters)
            .autocorrectionDisabled()
        VStack(alignment: .leading, spacing: 6) {
            AppTextField(label: "Account number or Bakong ID", text: $number, prompt: "000 123 456", error: message(for: "refund.number"))
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .keyboardType(.asciiCapable)
            if let current {
                Text("Now: \(current.accountNumberMasked). Type the full number to change it.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
    }

    private func message(for code: String) -> String? {
        error?.code == code ? error?.message : nil
    }

    private func read(_ item: PhotosPickerItem) async {
        reading = true
        photoProblem = nil
        error = nil
        defer {
            reading = false
            photo = nil // the same photo can be picked again
        }
        guard let data = try? await item.loadTransferable(type: Data.self) else {
            photoProblem = String(localized: "That photo could not be opened. Try another one.")
            return
        }
        let found = await Task.detached { KhqrPhoto.text(in: data) }.value
        if let found, KhqrOwner(khqr: found) != nil {
            khqr = found
        } else if found == nil {
            photoProblem = String(localized: "No QR code found in that photo. Use a clear screenshot that shows the whole QR.")
        } else {
            photoProblem = String(localized: "That QR code isn't a KHQR. Use the QR your bank app shows to receive money.")
        }
    }

    private func save() async {
        struct Body: Encodable { var bankName: String?; var accountName: String?; var accountNumber: String?; var khqr: String? }
        let body = khqr.map { Body(khqr: $0) } ?? Body(bankName: chosenBank, accountName: name, accountNumber: number)
        saving = true
        defer { saving = false }
        error = nil
        do throws(APIError) {
            let money: BookingMoney = try await APIClient.shared.post("api/v1/bookings/\(bookingId.uuidString)/refund-account",
                                                                      body: body)
            onSaved(money)
            dismiss()
        } catch {
            if error.isCancelled { return }
            self.error = error
        }
    }
}
