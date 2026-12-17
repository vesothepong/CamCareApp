import SwiftUI

/// Signing in with a phone number: welcome, phone number, then the 6-digit code.
struct SignInFlow: View {
    @State private var path: [Step] = []

    enum Step: Hashable {
        case phone
        case code(phone: String)
    }

    var body: some View {
        NavigationStack(path: $path) {
            WelcomeView { path.append(.phone) }
                .navigationDestination(for: Step.self) { step in
                    switch step {
                    case .phone:
                        PhoneView { phone in path.append(.code(phone: phone)) }
                    case .code(let phone):
                        CodeView(phone: phone)
                    }
                }
        }
        .tint(Palette.primary)
    }
}

// MARK: - Welcome

struct WelcomeView: View {
    let onStart: () -> Void

    var body: some View {
        VStack(spacing: 0) {
            Spacer()
            VStack(spacing: 20) {
                Text("C")
                    .font(Fonts.app(44, .semibold, relativeTo: .largeTitle))
                    .foregroundStyle(.white)
                    .frame(width: 96, height: 96)
                    .background(Palette.primary, in: .rect(cornerRadius: 28))
                    .accessibilityHidden(true)
                Text("CamCare")
                    .font(Fonts.display)
                    .foregroundStyle(Palette.ink)
                Text("Trusted help for your home in Phnom Penh: AC repair, plumbing, electrical work and cleaning.")
                    .font(Fonts.body)
                    .foregroundStyle(Palette.muted)
                    .multilineTextAlignment(.center)
            }
            .padding(.horizontal, 32)
            Spacer()
            VStack(spacing: 12) {
                Button("Continue with phone number", action: onStart)
                    .buttonStyle(.primary)
                Text("By continuing you agree to CamCare's terms and privacy policy.")
                    .font(Fonts.caption)
                    .foregroundStyle(Palette.muted)
                    .multilineTextAlignment(.center)
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        #if DEBUG
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) { DeveloperServerButton() }
        }
        #endif
    }
}

// MARK: - Phone number

struct PhoneView: View {
    let onCodeSent: (String) -> Void

    @Environment(SessionStore.self) private var session
    @State private var phone = ""
    @State private var error: String?
    @State private var offline = false
    #if DEBUG
    @AppStorage(AppConfig.serverKey) private var debugServer = ""
    #endif
    @State private var sending = false
    @FocusState private var focused: Bool

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Your phone number").font(Fonts.title).foregroundStyle(Palette.ink)
                    Text("We'll send you a 6-digit code by SMS.").font(Fonts.body).foregroundStyle(Palette.muted)
                }

                VStack(alignment: .leading, spacing: 6) {
                    Text("Phone number").font(Fonts.label).foregroundStyle(Palette.ink)
                    HStack(spacing: 10) {
                        Text("+855").font(Fonts.body).foregroundStyle(Palette.muted)
                        TextField("12 345 678", text: $phone)
                            .font(Fonts.body)
                            .keyboardType(.phonePad)
                            .textContentType(.telephoneNumber)
                            .focused($focused)
                    }
                    .padding(.horizontal, 14)
                    .frame(minHeight: Metrics.controlHeight)
                    .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                    .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius)
                        .stroke(error == nil ? Palette.border : Palette.danger, lineWidth: 1.5))
                    if let error {
                        Text(error).font(Fonts.app(12, .medium, relativeTo: .caption)).foregroundStyle(Palette.danger)
                    }
                    #if DEBUG
                    if offline {
                        HStack(spacing: 6) {
                            Text(verbatim: "Server: \((AppConfig.serverURL(from: debugServer) ?? AppConfig.defaultServer).absoluteString)")
                                .font(Fonts.caption).foregroundStyle(Palette.muted)
                            Spacer()
                            DeveloperServerButton().font(Fonts.label)
                        }
                    }
                    #endif
                }

                Button {
                    Task { await send() }
                } label: {
                    if sending { ProgressView().tint(.white) } else { Text("Send code") }
                }
                .buttonStyle(.primary)
                .disabled(PhoneInput.normalized(phone) == nil || sending)
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationBarTitleDisplayMode(.inline)
        #if DEBUG
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) { DeveloperServerButton() }
        }
        #endif
        .onAppear { focused = true }
    }

    private func send() async {
        guard let normalized = PhoneInput.normalized(phone) else {
            error = String(localized: "Enter a Cambodian mobile number, for example 012 345 678.")
            return
        }

        sending = true
        defer { sending = false }
        do throws(APIError) {
            try await session.requestCode(phone: normalized)
            error = nil
            offline = false
            onCodeSent(normalized)
        } catch {
            self.error = error.message
            offline = error.code == APIError.offline.code
        }
    }
}

/// Turns what the person typed into +855… form, or nil if it can't be a Cambodian mobile number.
/// The backend checks it again; this only gives quick feedback.
enum PhoneInput {
    static func normalized(_ raw: String) -> String? {
        var digits = raw.filter(\.isASCII).filter(\.isNumber)
        if digits.hasPrefix("855") { digits.removeFirst(3) }
        if digits.hasPrefix("0") { digits.removeFirst() }
        guard (8...9).contains(digits.count) else { return nil }
        return "+855" + digits
    }
}

// MARK: - The 6-digit code

struct CodeView: View {
    let phone: String

    @Environment(SessionStore.self) private var session
    @Environment(\.dismiss) private var dismiss
    @State private var code = ""
    @State private var error: String?
    @State private var checking = false
    @State private var resendIn = 60
    @State private var resendRound = 0
    @FocusState private var focused: Bool

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Enter the code").font(Fonts.title).foregroundStyle(Palette.ink)
                    Text("We sent a 6-digit code to \(phone).").font(Fonts.body).foregroundStyle(Palette.muted)
                }

                VStack(alignment: .leading, spacing: 6) {
                    TextField("000000", text: $code)
                        .font(Fonts.app(28, .semibold, relativeTo: .title))
                        .tracking(8)
                        .multilineTextAlignment(.center)
                        .keyboardType(.numberPad)
                        .textContentType(.oneTimeCode)
                        .focused($focused)
                        .frame(minHeight: 60)
                        .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                        .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius)
                            .stroke(error == nil ? Palette.border : Palette.danger, lineWidth: 1.5))
                        .accessibilityLabel("6-digit code")
                        .onChange(of: code) { _, new in
                            let digits = String(new.filter(\.isNumber).prefix(6))
                            if digits != new { code = digits }
                            if digits.count == 6 && !checking { Task { await verify() } }
                        }
                    if let error {
                        Text(error).font(Fonts.app(12, .medium, relativeTo: .caption)).foregroundStyle(Palette.danger)
                    }
                    #if DEBUG
                    Text("Development: the code is printed in the 'docker compose' window.")
                        .font(Fonts.caption).foregroundStyle(Palette.muted)
                    #endif
                }

                Button {
                    Task { await verify() }
                } label: {
                    if checking { ProgressView().tint(.white) } else { Text("Continue") }
                }
                .buttonStyle(.primary)
                .disabled(code.count != 6 || checking)

                HStack {
                    Button("Change number") { dismiss() }
                    Spacer()
                    Button(resendIn > 0 ? "Resend in \(resendIn)s" : "Resend code") {
                        Task { await resend() }
                    }
                    .disabled(resendIn > 0)
                }
                .font(Fonts.label)
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationBarTitleDisplayMode(.inline)
        .onAppear { focused = true }
        .task(id: resendRound) { await countDown() }
    }

    private func countDown() async {
        while resendIn > 0 {
            try? await Task.sleep(for: .seconds(1))
            if Task.isCancelled { return }
            resendIn -= 1
        }
    }

    private func verify() async {
        guard code.count == 6, !checking else { return }
        checking = true
        defer { checking = false }
        do throws(APIError) {
            try await session.verify(phone: phone, code: code)
            // The session is now signed in; the app switches to the home screen by itself.
        } catch {
            self.error = error.message
            code = ""
        }
    }

    private func resend() async {
        do throws(APIError) {
            try await session.requestCode(phone: phone)
            error = nil
            resendIn = 60
            resendRound += 1
        } catch {
            self.error = error.message
        }
    }
}

// MARK: - A new customer's name

struct NameView: View {
    @Environment(SessionStore.self) private var session
    @State private var name = ""
    @State private var error: String?
    @State private var saving = false

    var body: some View {
        NavigationStack {
            VStack(alignment: .leading, spacing: 20) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Welcome to CamCare!").font(Fonts.title).foregroundStyle(Palette.ink)
                    Text("What should providers call you?").font(Fonts.body).foregroundStyle(Palette.muted)
                }
                AppTextField(label: "Your name", text: $name, prompt: "Dara", error: error)
                    .textContentType(.name)
                Button {
                    Task { await save() }
                } label: {
                    if saving { ProgressView().tint(.white) } else { Text("Save") }
                }
                .buttonStyle(.primary)
                .disabled(name.trimmingCharacters(in: .whitespaces).isEmpty || saving)
                Spacer()
            }
            .padding(Metrics.screenPadding)
            .background(Palette.page)
            .toolbar {
                Button("Later") { session.needsName = false }
            }
        }
    }

    private func save() async {
        saving = true
        defer { saving = false }
        do throws(APIError) {
            try await session.saveName(name.trimmingCharacters(in: .whitespaces))
        } catch {
            self.error = error.message
        }
    }
}

#Preview("Welcome") {
    SignInFlow().environment(SessionStore())
}
