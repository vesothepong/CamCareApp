import SwiftUI

/// Reports the provider's behaviour: a safety worry, rudeness, not coming, or asking to be paid outside the app.
/// A problem with the job or the money stays "Report a problem" (it holds the payment). The provider is not told who
/// reported them or what was written.
struct ReportProviderView: View {
    let bookingId: UUID
    let providerName: String
    let onSent: (MyReport) -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var reason: ReportReason?
    @State private var details = ""
    @State private var sending = false
    @State private var error: String?
    @State private var tried = false

    private var trimmed: String { details.trimmingCharacters(in: .whitespacesAndNewlines) }
    private var needsDetails: Bool { reason == .other && trimmed.count < 10 }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text("An admin will look at it. \(providerName) is not told who reported them or what you wrote.")
                    .font(Fonts.body).foregroundStyle(Palette.muted)

                Text("What happened?").font(Fonts.label).foregroundStyle(Palette.ink).accessibilityAddTraits(.isHeader)
                VStack(spacing: 8) {
                    ForEach(ReportReason.customer, id: \.self) { r in
                        Button { reason = r } label: {
                            HStack {
                                Text(r.title).font(Fonts.app(15, .medium, relativeTo: .body)).foregroundStyle(Palette.ink)
                                Spacer()
                                Image(systemName: reason == r ? "checkmark.circle.fill" : "circle")
                                    .foregroundStyle(reason == r ? Palette.primary : Palette.border)
                                    .font(.system(size: 20))
                            }
                            .padding(14)
                            .frame(minHeight: 52)
                            .background(reason == r ? Palette.primaryTint : Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                            .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(reason == r ? Palette.primary : Palette.border, lineWidth: 1.5))
                        }
                        .buttonStyle(.plain)
                        .accessibilityAddTraits(reason == r ? [.isSelected] : [])
                    }
                }
                if tried && reason == nil {
                    Text("Choose what happened.").font(Fonts.app(13, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.danger)
                }

                if reason == .unsafe {
                    Label("If you are in danger, call 117 first.", systemImage: "phone.fill")
                        .font(Fonts.app(14, .semibold, relativeTo: .body)).foregroundStyle(Palette.ink)
                        .padding(12)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Palette.dangerTint, in: .rect(cornerRadius: Metrics.fieldRadius))
                }

                VStack(alignment: .leading, spacing: 6) {
                    Text("Details").font(Fonts.label).foregroundStyle(Palette.ink)
                    TextEditor(text: $details)
                        .font(Fonts.body)
                        .frame(minHeight: 110)
                        .padding(8)
                        .scrollContentBackground(.hidden)
                        .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                        .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(tried && needsDetails ? Palette.danger : Palette.border, lineWidth: 1.5))
                        .accessibilityLabel(Text("Details"))
                    Text(reason == .other ? String(localized: "Tell us in a sentence what happened.") : String(localized: "Optional. What happened, and when."))
                        .font(Fonts.caption).foregroundStyle(tried && needsDetails ? Palette.danger : Palette.muted)
                }

                if let error {
                    Text(error).font(Fonts.app(13, .medium, relativeTo: .subheadline)).foregroundStyle(Palette.danger)
                }
                Button {
                    Task { await send() }
                } label: {
                    if sending { ProgressView().tint(.white) } else { Text("Send report") }
                }
                .buttonStyle(.primary)
                .disabled(sending)
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle("Report the provider")
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
        }
    }

    private func send() async {
        tried = true
        guard let reason, !needsDetails, trimmed.count <= 1000 else { return }
        struct Body: Encodable { let bookingId: UUID; let reason: String; let details: String? }
        sending = true
        defer { sending = false }
        do throws(APIError) {
            let report: MyReport = try await APIClient.shared.post("api/v1/reports",
                                                                   body: Body(bookingId: bookingId, reason: reason.rawValue, details: trimmed.isEmpty ? nil : trimmed))
            onSent(report)
            dismiss()
        } catch {
            if error.isCancelled { return }
            self.error = error.message
        }
    }
}
