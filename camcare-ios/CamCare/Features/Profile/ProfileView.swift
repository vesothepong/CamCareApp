import SwiftUI

/// The Profile tab: who is signed in, their name, the app's language, help and the policies, signing out, and deleting the account.
struct ProfileView: View {
    @Environment(SessionStore.self) private var session
    @State private var editingName = false
    @State private var editingPhone = false
    @State private var confirmSignOut = false
    @State private var signingOut = false

    var body: some View {
        List {
            if case .signedIn(let me) = session.state {
                Section {
                    HStack(spacing: 14) {
                        Avatar(name: me.displayName.isEmpty ? "?" : me.displayName, size: 56)
                        VStack(alignment: .leading, spacing: 4) {
                            Text(me.displayName.isEmpty ? String(localized: "No name yet") : me.displayName)
                                .font(Fonts.title).foregroundStyle(Palette.ink)
                            if let email = me.email {
                                Text(email).font(Fonts.body).foregroundStyle(Palette.muted).lineLimit(1)
                            }
                            if let phone = me.phone {
                                Text(phone).font(Fonts.body).foregroundStyle(Palette.muted)
                            }
                        }
                    }
                    .padding(.vertical, 6)
                    .accessibilityElement(children: .combine)

                    Button {
                        editingName = true
                    } label: {
                        row(icon: "pencil", title: "Change your name")
                    }

                    Button {
                        editingPhone = true
                    } label: {
                        row(icon: "phone", title: "Change your phone number")
                    }
                }
            }

            Section {
                NavigationLink {
                    TelegramAlertsView()
                } label: {
                    row(icon: "paperplane", title: "Telegram alerts")
                }
            } footer: {
                Text("Free alerts on your phone when a provider answers, sends a price or starts the job.")
                    .font(Fonts.caption)
            }

            Section {
                Button {
                    AppLanguage.openSettings()
                } label: {
                    HStack {
                        row(icon: "globe", title: "Language")
                        Spacer()
                        Text(AppLanguage.current.nativeName).font(Fonts.body).foregroundStyle(Palette.muted)
                        Image(systemName: "arrow.up.forward.app").foregroundStyle(Palette.muted).accessibilityHidden(true)
                    }
                }
                .accessibilityHint(Text("Opens Settings, where you can choose English or Khmer"))
            } footer: {
                Text("Choose English or ខ្មែរ in Settings › CamCare › Language. CamCare restarts in the language you pick.")
                    .font(Fonts.caption)
            }

            Section {
                NavigationLink {
                    HelpSupportView()
                } label: {
                    row(icon: "lifepreserver", title: "Help and support")
                }
                NavigationLink {
                    LegalDocumentView(kind: .privacy)
                } label: {
                    row(icon: "hand.raised", title: "Privacy policy")
                }
                NavigationLink {
                    LegalDocumentView(kind: .terms)
                } label: {
                    row(icon: "doc.text", title: "Terms of use")
                }
            }

            Section {
                LabeledContent {
                    Text(Self.version).font(Fonts.body).foregroundStyle(Palette.muted)
                } label: {
                    row(icon: "info.circle", title: "App version")
                }
            }

            #if DEBUG
            DeveloperServerSection()
            #endif

            Section {
                Button(role: .destructive) {
                    confirmSignOut = true
                } label: {
                    HStack {
                        Spacer()
                        if signingOut { ProgressView() } else { Text("Sign out").font(Fonts.headline) }
                        Spacer()
                    }
                    .frame(minHeight: 44)
                }
                .disabled(signingOut)
            }

            if case .signedIn = session.state {
                Section {
                    NavigationLink {
                        DeleteAccountView()
                    } label: {
                        Label {
                            Text("Delete account").font(Fonts.body).foregroundStyle(Palette.danger)
                        } icon: {
                            Image(systemName: "trash").foregroundStyle(Palette.danger)
                        }
                    }
                } footer: {
                    Text("Removes your details for good. Past bookings and payments stay in CamCare's records without your name.")
                        .font(Fonts.caption)
                }
            }
        }
        .scrollContentBackground(.hidden)
        .background(Palette.page)
        .navigationTitle("Profile")
        .sheet(isPresented: $editingName) { EditNameView() }
        .sheet(isPresented: $editingPhone) { EditPhoneView() }
        .confirmationDialog("Sign out of CamCare?", isPresented: $confirmSignOut, titleVisibility: .visible) {
            Button("Sign out", role: .destructive) {
                Task {
                    signingOut = true
                    await session.signOut()
                }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Your bookings stay safe. Sign in again with your email and password.")
        }
    }

    private func row(icon: String, title: LocalizedStringKey) -> some View {
        Label {
            Text(title).font(Fonts.body).foregroundStyle(Palette.ink)
        } icon: {
            Image(systemName: icon).foregroundStyle(Palette.primary)
        }
    }

    static var version: String {
        let info = Bundle.main.infoDictionary
        let short = info?["CFBundleShortVersionString"] as? String ?? "1.0"
        let build = info?["CFBundleVersion"] as? String ?? "1"
        return "\(short) (\(build))"
    }
}

/// Changing the name providers see.
private struct EditNameView: View {
    @Environment(SessionStore.self) private var session
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var error: String?
    @State private var saving = false

    var body: some View {
        NavigationStack {
            VStack(alignment: .leading, spacing: 20) {
                AppTextField(label: "Your name", text: $name, prompt: "Dara", error: error)
                    .textContentType(.name)
                Text("Providers see this name on your bookings and in chat.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
                Button {
                    Task { await save() }
                } label: {
                    if saving { ProgressView().tint(.white) } else { Text("Save") }
                }
                .buttonStyle(.primary)
                .disabled(trimmed.isEmpty || saving)
                Spacer()
            }
            .padding(Metrics.screenPadding)
            .background(Palette.page)
            .navigationTitle("Your name")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
            }
            .onAppear {
                if case .signedIn(let me) = session.state { name = me.displayName }
            }
        }
        .presentationDetents([.medium])
    }

    private var trimmed: String { name.trimmingCharacters(in: .whitespaces) }

    private func save() async {
        saving = true
        defer { saving = false }
        do throws(APIError) {
            try await session.saveName(trimmed)
            dismiss()
        } catch {
            self.error = error.message
        }
    }
}

/// Changing the phone number providers call.
private struct EditPhoneView: View {
    @Environment(SessionStore.self) private var session
    @Environment(\.dismiss) private var dismiss
    @State private var phone = ""
    @State private var error: String?
    @State private var saving = false

    var body: some View {
        NavigationStack {
            VStack(alignment: .leading, spacing: 20) {
                PhoneField(text: $phone, note: "Providers call this number about your bookings.")
                if let error {
                    Text(error).font(Fonts.app(12, .medium, relativeTo: .caption)).foregroundStyle(Palette.danger)
                }
                Button {
                    Task { await save() }
                } label: {
                    if saving { ProgressView().tint(.white) } else { Text("Save") }
                }
                .buttonStyle(.primary)
                .disabled(PhoneInput.normalized(phone) == nil || saving)
                Spacer()
            }
            .padding(Metrics.screenPadding)
            .background(Palette.page)
            .navigationTitle("Your phone number")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
            }
            .onAppear {
                if case .signedIn(let me) = session.state, let current = me.phone {
                    phone = current.hasPrefix("+855") ? "0" + current.dropFirst(4) : current
                }
            }
        }
        .presentationDetents([.medium])
    }

    private func save() async {
        guard let normalized = PhoneInput.normalized(phone) else { return }
        saving = true
        defer { saving = false }
        do throws(APIError) {
            try await session.savePhone(normalized)
            dismiss()
        } catch {
            self.error = error.message
        }
    }
}

#if DEBUG
#Preview("Profile") {
    NavigationStack { ProfileView() }
        .environment(SessionStore.preview())
}
#endif
