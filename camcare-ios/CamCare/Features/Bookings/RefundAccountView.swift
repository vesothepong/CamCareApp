import SwiftUI

/// Where CamCare sends a refund: the customer's bank or wallet, the name on the account, and the number or Bakong ID.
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
                Text("CamCare sends your refund here. Check the number carefully: money sent to a wrong account is hard to get back.")
                    .font(Fonts.body).foregroundStyle(Palette.muted)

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

                if let error, !["refund.bank", "refund.name", "refund.number"].contains(error.code) {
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
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
        }
    }

    private func message(for code: String) -> String? {
        error?.code == code ? error?.message : nil
    }

    private func save() async {
        struct Body: Encodable { let bankName: String; let accountName: String; let accountNumber: String }
        saving = true
        defer { saving = false }
        error = nil
        do throws(APIError) {
            let money: BookingMoney = try await APIClient.shared.post("api/v1/bookings/\(bookingId.uuidString)/refund-account",
                                                                      body: Body(bankName: chosenBank, accountName: name, accountNumber: number))
            onSaved(money)
            dismiss()
        } catch {
            if error.isCancelled { return }
            self.error = error
        }
    }
}
