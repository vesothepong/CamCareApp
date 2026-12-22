import SwiftUI

/// Help and support: CamCare's Telegram and email from the server, the hours, and the policies.
struct HelpSupportView: View {
    @Environment(\.openURL) private var openURL
    @State private var contacts: SupportContacts?
    @State private var error: String?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Image(systemName: "lifepreserver")
                    .font(.system(size: 48))
                    .foregroundStyle(Palette.primary)
                    .frame(maxWidth: .infinity)
                    .padding(.top, 8)
                    .accessibilityHidden(true)

                if let contacts {
                    if contacts.available {
                        Text("Questions about a booking, a payment or your account? Message CamCare and a person will answer.")
                            .font(Fonts.body).foregroundStyle(Palette.ink)
                        if let hours = contacts.hours {
                            Text("Open \(hours)").font(Fonts.caption).foregroundStyle(Palette.muted)
                        }
                        if let url = contacts.telegramUrl, let name = contacts.telegram {
                            Button {
                                openURL(url)
                            } label: {
                                Label(String(localized: "Message @\(name) on Telegram"), systemImage: "paperplane.fill")
                            }
                            .buttonStyle(.primary)
                        }
                        if let email = contacts.email, let url = URL(string: "mailto:\(email)") {
                            Button {
                                openURL(url)
                            } label: {
                                Label(email, systemImage: "envelope")
                            }
                            .buttonStyle(.secondary)
                        }
                        Text("Please don't send passwords or card numbers. CamCare will never ask for them.")
                            .font(Fonts.caption).foregroundStyle(Palette.muted)
                    } else {
                        Text("Support contacts are not set up yet.").font(Fonts.body).foregroundStyle(Palette.muted)
                    }
                } else if let error {
                    ErrorStateView(message: error) { Task { await load() } }
                } else {
                    ProgressView().frame(maxWidth: .infinity).padding(.top, 24)
                }
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle("Help and support")
        .navigationBarTitleDisplayMode(.inline)
        .task { await load() }
    }

    private func load() async {
        do throws(APIError) {
            contacts = try await APIClient.shared.get("api/v1/support")
            error = nil
        } catch where !error.isCancelled {
            self.error = error.message
        } catch {}
    }
}

/// The privacy policy or the terms, in the app's language, from the server (the same text as the website).
struct LegalDocumentView: View {
    let kind: LegalDocument.Kind
    @State private var document: LegalDocument?
    @State private var error: String?

    var body: some View {
        ScrollView {
            if let document {
                VStack(alignment: .leading, spacing: 20) {
                    VStack(alignment: .leading, spacing: 6) {
                        Text(document.title).font(Fonts.title).foregroundStyle(Palette.ink)
                        Text("Last updated \(Self.updated(document.updated))").font(Fonts.caption).foregroundStyle(Palette.muted)
                    }
                    ForEach(document.sections, id: \.self) { section in
                        VStack(alignment: .leading, spacing: 8) {
                            Text(section.heading).font(Fonts.headline).foregroundStyle(Palette.ink)
                            Text(section.body).font(Fonts.body).foregroundStyle(Palette.ink).lineSpacing(4)
                        }
                    }
                }
                .padding(Metrics.screenPadding)
                .frame(maxWidth: .infinity, alignment: .leading)
            } else if let error {
                ErrorStateView(message: error) { Task { await load() } }.padding(Metrics.screenPadding)
            } else {
                ProgressView().frame(maxWidth: .infinity).padding(.top, 40)
            }
        }
        .background(Palette.page)
        .navigationTitle(kind == .privacy ? Text("Privacy policy") : Text("Terms of use"))
        .navigationBarTitleDisplayMode(.inline)
        .task { await load() }
    }

    private func load() async {
        do throws(APIError) {
            document = try await APIClient.shared.get("api/v1/legal/\(kind.rawValue)", query: [URLQueryItem(name: "lang", value: AppLanguage.current.code)])
            error = nil
        } catch where !error.isCancelled {
            self.error = error.message
        } catch {}
    }

    /// "2026-12-22" as "22 December 2026" in the app's language.
    static func updated(_ day: String) -> String {
        guard let date = try? Date(day, strategy: .iso8601.year().month().day()) else { return day }
        return date.formatted(.dateTime.day().month(.wide).year().locale(AppLanguage.current.locale))
    }
}

/// Deleting the account: what is removed and kept, what must be done first, then the password and a final confirmation.
struct DeleteAccountView: View {
    @Environment(SessionStore.self) private var session
    @State private var check: DeletionCheck?
    @State private var loadError: String?
    @State private var password = ""
    @State private var error: String?
    @State private var confirming = false
    @State private var deleting = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                VStack(alignment: .leading, spacing: 10) {
                    Text("Your name, phone, email, addresses and photos are removed, and you are signed out everywhere. This cannot be undone.")
                        .font(Fonts.body).foregroundStyle(Palette.ink)
                    Text("Past bookings, payments and reviews stay in CamCare's records without your name, as the law and our books require. Your reviews show \"Former customer\".")
                        .font(Fonts.caption).foregroundStyle(Palette.muted)
                }

                if let check {
                    if !check.blockers.isEmpty {
                        VStack(alignment: .leading, spacing: 8) {
                            Text("Before you can delete the account").font(Fonts.headline).foregroundStyle(Palette.warning)
                            ForEach(check.blockers, id: \.self) { blocker in
                                HStack(alignment: .firstTextBaseline, spacing: 8) {
                                    Image(systemName: "exclamationmark.circle").foregroundStyle(Palette.warning).accessibilityHidden(true)
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(blocker.message).font(Fonts.body).foregroundStyle(Palette.ink)
                                        if !blocker.bookingCodes.isEmpty {
                                            Text(blocker.bookingCodes.joined(separator: ", ")).font(Fonts.label).foregroundStyle(Palette.muted)
                                        }
                                    }
                                }
                            }
                        }
                        .padding(16)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(Palette.warningTint, in: .rect(cornerRadius: Metrics.fieldRadius))
                    } else if check.canDelete {
                        if check.needsPassword {
                            PasswordField(label: "Your password", text: $password, isNew: false)
                        }
                        if let error {
                            Text(error).font(Fonts.label).foregroundStyle(Palette.danger)
                        }
                        let off = deleting || (check.needsPassword && password.isEmpty)
                        Button(role: .destructive) {
                            confirming = true
                        } label: {
                            Group {
                                if deleting { ProgressView() } else { Text("Delete my account") }
                            }
                            .font(Fonts.app(15, .semibold, relativeTo: .headline))
                            .foregroundStyle(Palette.danger)
                            .frame(maxWidth: .infinity, minHeight: Metrics.controlHeight)
                            .background(Palette.surface, in: .rect(cornerRadius: Metrics.controlRadius))
                            .overlay(RoundedRectangle(cornerRadius: Metrics.controlRadius).stroke(Palette.danger, lineWidth: 1.5))
                            .opacity(off ? 0.45 : 1)
                        }
                        .buttonStyle(.plain)
                        .disabled(off)
                    }
                } else if let loadError {
                    ErrorStateView(message: loadError) { Task { await load() } }
                } else {
                    ProgressView().frame(maxWidth: .infinity).padding(.top, 24)
                }
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle("Delete account")
        .navigationBarTitleDisplayMode(.inline)
        .task { await load() }
        .refreshable { await load() }
        .confirmationDialog("Delete your CamCare account?", isPresented: $confirming, titleVisibility: .visible) {
            Button("Delete account", role: .destructive) { Task { await delete() } }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("This removes your details for good and signs you out on every device.")
        }
    }

    private func load() async {
        do throws(APIError) {
            check = try await APIClient.shared.get("api/v1/me/deletion")
            loadError = nil
        } catch where !error.isCancelled {
            loadError = error.message
        } catch {}
    }

    private func delete() async {
        deleting = true
        defer { deleting = false }
        do throws(APIError) {
            try await session.deleteAccount(password: password)
            // Signed out: the app shows the welcome screen with a note.
        } catch {
            self.error = error.message
            if error.code != "account.password" { await load() }
        }
    }
}
