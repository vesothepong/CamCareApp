#if DEBUG
import SwiftUI

/// Debug builds only: choose which server the app talks to, and check that this iPhone can reach it.
/// Shown in Profile › Developer and, before sign-in, from the server button on the welcome and phone screens.
/// The texts are for developers, so they are not translated.
struct DeveloperServerSection: View {
    @AppStorage(AppConfig.serverKey) private var saved = ""
    @State private var typed = ""
    @State private var result: Check?
    @State private var checking = false

    enum Check: Equatable {
        case good(String)
        case bad(String)
        case note(String)
    }

    private var inUse: URL { AppConfig.serverURL(from: saved) ?? AppConfig.defaultServer }

    var body: some View {
        Section {
            LabeledContent {
                Text(verbatim: inUse.absoluteString).font(Fonts.caption).foregroundStyle(Palette.muted)
            } label: {
                Text(verbatim: "In use").font(Fonts.body)
            }
            TextField(text: $typed, prompt: Text(verbatim: "192.168.1.20:8080")) {
                Text(verbatim: "Server address")
            }
            .keyboardType(.URL)
            .textInputAutocapitalization(.never)
            .autocorrectionDisabled()
            .font(Fonts.body)
            .onSubmit(save)

            HStack {
                Button(action: save) { Text(verbatim: "Save") }
                Spacer()
                Button {
                    Task { await test() }
                } label: {
                    if checking { ProgressView() } else { Text(verbatim: "Test connection") }
                }
                .disabled(checking)
            }
            .buttonStyle(.borderless)
            .font(Fonts.label)

            if !saved.isEmpty {
                Button(role: .destructive) {
                    saved = ""
                    typed = ""
                    result = .note("Back to \(AppConfig.defaultServer.absoluteString).")
                } label: {
                    Text(verbatim: "Use the default (\(AppConfig.defaultServer.host() ?? ""))")
                }
                .buttonStyle(.borderless)
                .font(Fonts.label)
            }

            if let result {
                switch result {
                case .good(let text):
                    Label { Text(verbatim: text) } icon: { Image(systemName: "checkmark.circle.fill") }
                        .font(Fonts.caption).foregroundStyle(Palette.success)
                case .bad(let text):
                    Label { Text(verbatim: text) } icon: { Image(systemName: "exclamationmark.triangle.fill") }
                        .font(Fonts.caption).foregroundStyle(Palette.danger)
                case .note(let text):
                    Text(verbatim: text).font(Fonts.caption).foregroundStyle(Palette.muted)
                }
            }
        } header: {
            Text(verbatim: "Developer")
        } footer: {
            Text(verbatim: """
            Real iPhone: join the same Wi-Fi as your Mac (not 5G), then enter the Mac's address with :8080, \
            for example 192.168.1.20:8080. Find it on the Mac in System Settings › Wi-Fi › Details › IP address.
            """)
            .font(Fonts.caption)
        }
        .onAppear {
            typed = saved
            if !AppConfig.isSimulator && AppConfig.serverURL(from: saved) == nil {
                result = .bad("On a real iPhone, localhost is the iPhone itself. Enter your Mac's address.")
            }
        }
    }

    private func save() {
        guard let url = AppConfig.serverURL(from: typed) else {
            result = .bad("That doesn't look like a server address. Example: 192.168.1.20:8080")
            return
        }
        saved = typed.trimmingCharacters(in: .whitespacesAndNewlines)
        result = .note("Saved. CamCare now uses \(url.absoluteString). Tap Test connection to check it.")
    }

    /// Asks the backend's readiness check, so a wrong address, a stopped Docker or a blocked network shows up here.
    private func test() async {
        checking = true
        defer { checking = false }
        if !typed.isEmpty && AppConfig.serverURL(from: typed) != nil && typed != saved { save() }

        var request = URLRequest(url: inUse.appending(path: "health/ready"))
        request.timeoutInterval = 6
        do {
            let (_, response) = try await URLSession.shared.data(for: request)
            let status = (response as? HTTPURLResponse)?.statusCode ?? 0
            result = status == 200
                ? .good("Connected. The CamCare server answered.")
                : .bad("The server answered with status \(status). On the Mac, check `docker compose ps` and the API log.")
        } catch let error as URLError {
            result = .bad(Self.explain(error, host: inUse.host() ?? ""))
        } catch {
            result = .bad(error.localizedDescription)
        }
    }

    static func explain(_ error: URLError, host: String) -> String {
        if !AppConfig.isSimulator && ["localhost", "127.0.0.1", "::1"].contains(host) {
            return "On a real iPhone, localhost is the iPhone itself. Enter your Mac's address."
        }
        switch error.code {
        case .cannotConnectToHost:
            return "Nothing answered at \(host). Is Docker running on the Mac (`docker compose up -d` in camcare-backend)? Is this the Mac's current address?"
        case .timedOut:
            return "No answer from \(host). Is this iPhone on the same Wi-Fi as the Mac (not 5G)? Is the Mac's firewall blocking Docker?"
        case .notConnectedToInternet, .networkConnectionLost:
            return "This iPhone can't use the local network. Turn on Wi-Fi, and allow CamCare in Settings › Privacy & Security › Local Network."
        case .cannotFindHost, .dnsLookupFailed:
            return "\(host) was not found. Use the Mac's IP address instead."
        case .appTransportSecurityRequiresSecureConnection:
            return "iOS blocked plain http to \(host). Use the Mac's IP address or its .local name."
        default:
            return "\(error.localizedDescription) (code \(error.code.rawValue))"
        }
    }
}

/// The same setting as a sheet, for the screens before sign-in.
struct DeveloperServerSheet: View {
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            Form { DeveloperServerSection() }
                .navigationTitle(Text(verbatim: "Server"))
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .confirmationAction) {
                        Button { dismiss() } label: { Text(verbatim: "Done") }
                    }
                }
        }
        .presentationDetents([.medium, .large])
    }
}

/// A small button that opens the server sheet. Debug builds only.
struct DeveloperServerButton: View {
    @State private var showing = false

    var body: some View {
        Button {
            showing = true
        } label: {
            Image(systemName: "server.rack")
        }
        .accessibilityLabel(Text(verbatim: "Server address"))
        .sheet(isPresented: $showing) { DeveloperServerSheet() }
    }
}

#Preview("Server sheet") {
    DeveloperServerSheet()
}
#endif
