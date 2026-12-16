import SwiftUI

/// The Profile tab: who is signed in, their name, the app's language, and signing out.
struct ProfileView: View {
    @Environment(SessionStore.self) private var session
    @State private var editingName = false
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
                }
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
                LabeledContent {
                    Text(Self.version).font(Fonts.body).foregroundStyle(Palette.muted)
                } label: {
                    row(icon: "info.circle", title: "App version")
                }
            }

            #if DEBUG
            DeveloperSection()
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
        }
        .scrollContentBackground(.hidden)
        .background(Palette.page)
        .navigationTitle("Profile")
        .sheet(isPresented: $editingName) { EditNameView() }
        .confirmationDialog("Sign out of CamCare?", isPresented: $confirmSignOut, titleVisibility: .visible) {
            Button("Sign out", role: .destructive) {
                Task {
                    signingOut = true
                    await session.signOut()
                }
            }
            Button("Cancel", role: .cancel) {}
        } message: {
            Text("Your bookings stay safe. Sign in again with your phone number.")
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

#if DEBUG
/// Debug builds only: point the app at your Mac when testing on a real iPhone.
private struct DeveloperSection: View {
    @AppStorage(AppConfig.serverKey) private var saved = ""
    @State private var typed = ""
    @State private var note: LocalizedStringKey?

    var body: some View {
        Section {
            LabeledContent("In use", value: AppConfig.apiBaseURL.absoluteString)
                .font(Fonts.caption)
            TextField("192.168.1.20:8080", text: $typed)
                .keyboardType(.URL)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .font(Fonts.body)
            HStack {
                Button("Save") {
                    if AppConfig.serverURL(from: typed) != nil {
                        saved = typed
                        note = "Saved. Close CamCare completely and open it again to use it."
                    } else {
                        note = "That doesn't look like a server address."
                    }
                }
                Spacer()
                Button("Use localhost", role: .destructive) {
                    saved = ""
                    typed = ""
                    note = "Back to localhost after the next restart."
                }
            }
            .buttonStyle(.borderless)
            .font(Fonts.label)
            if let note {
                Text(note).font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        } header: {
            Text("Developer")
        } footer: {
            Text("For a real iPhone on the same Wi-Fi: your Mac's address from System Settings › Wi-Fi › Details, with :8080.")
                .font(Fonts.caption)
        }
        .onAppear { typed = saved }
    }
}
#endif

#if DEBUG
#Preview("Profile") {
    NavigationStack { ProfileView() }
        .environment(SessionStore.preview())
}
#endif
