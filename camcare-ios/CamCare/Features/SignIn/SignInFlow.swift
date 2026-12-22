import SwiftUI

/// Signing in with email and password: welcome, sign in, create an account, or reset a forgotten password.
struct SignInFlow: View {
    @Environment(SessionStore.self) private var session
    @State private var path: [Step] = []

    enum Step: Hashable {
        case signIn
        case createAccount
        case forgotPassword(email: String)
    }

    var body: some View {
        NavigationStack(path: $path) {
            WelcomeView(onStart: { path.append(.signIn) }, onLookAround: { session.browseAsGuest() })
                .navigationDestination(for: Step.self) { step in
                    switch step {
                    case .signIn:
                        SignInView(
                            onCreateAccount: { path.append(.createAccount) },
                            onForgot: { email in path.append(.forgotPassword(email: email)) })
                    case .createAccount:
                        CreateAccountView { path = [.signIn] }
                    case .forgotPassword(let email):
                        ForgotPasswordView(email: email)
                    }
                }
        }
        .tint(Palette.primary)
    }
}

// MARK: - Welcome

struct WelcomeView: View {
    let onStart: () -> Void
    var onLookAround: (() -> Void)?

    @Environment(SessionStore.self) private var session
    @State private var legal: LegalDocument.Kind?

    var body: some View {
        VStack(spacing: 0) {
            if let reason = session.endReason {
                EndedBanner(reason: reason) { session.clearEndReason() }
                    .padding([.horizontal, .top], Metrics.screenPadding)
            }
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
                Button("Continue with email", action: onStart)
                    .buttonStyle(.primary)
                if let onLookAround {
                    Button("Look around first", action: onLookAround)
                        .buttonStyle(.secondary)
                        .accessibilityHint(Text("Browse services and providers without an account"))
                }
                Text("By continuing you agree to CamCare's [terms](camcare-legal://terms) and [privacy policy](camcare-legal://privacy).")
                    .font(Fonts.caption)
                    .foregroundStyle(Palette.muted)
                    .tint(Palette.primaryDark)
                    .multilineTextAlignment(.center)
                    .environment(\.openURL, OpenURLAction { url in
                        guard url.scheme == "camcare-legal", let kind = LegalDocument.Kind(rawValue: url.host() ?? "") else { return .systemAction }
                        legal = kind
                        return .handled
                    })
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .sheet(item: $legal) { kind in
            NavigationStack {
                LegalDocumentView(kind: kind)
                    .toolbar { ToolbarItem(placement: .confirmationAction) { Button("Done") { legal = nil } } }
            }
        }
        #if DEBUG
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) { DeveloperServerButton() }
        }
        #endif
    }
}

/// Why the person was just signed out: their account was suspended by CamCare, or they deleted it.
private struct EndedBanner: View {
    let reason: SessionStore.EndReason
    let onClose: () -> Void

    var body: some View {
        HStack(alignment: .top, spacing: 10) {
            Image(systemName: reason == .suspended ? "exclamationmark.triangle.fill" : "checkmark.circle.fill")
                .foregroundStyle(reason == .suspended ? Palette.danger : Palette.success)
                .accessibilityHidden(true)
            Text(reason == .suspended
                 ? "This account is suspended. If you think this is a mistake, contact CamCare support."
                 : "Your account was deleted. Thank you for using CamCare.")
                .font(Fonts.body).foregroundStyle(Palette.ink)
                .frame(maxWidth: .infinity, alignment: .leading)
            Button(action: onClose) {
                Image(systemName: "xmark").foregroundStyle(Palette.muted).frame(width: 44, height: 44)
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Close")
        }
        .padding(.leading, 14)
        .background(reason == .suspended ? Palette.dangerTint : Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
        .accessibilityElement(children: .combine)
    }
}

extension LegalDocument.Kind: Identifiable {
    var id: String { rawValue }
}

// MARK: - Sign in

struct SignInView: View {
    let onCreateAccount: () -> Void
    let onForgot: (String) -> Void

    @Environment(SessionStore.self) private var session
    @State private var email = ""
    @State private var password = ""
    @State private var error: String?
    @State private var offline = false
    @State private var working = false
    @FocusState private var field: Field?
    #if DEBUG
    @AppStorage(AppConfig.serverKey) private var debugServer = ""
    #endif

    private enum Field { case email, password }

    private var canSubmit: Bool { EmailInput.isValid(email) && !password.isEmpty && !working }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Sign in").font(Fonts.title).foregroundStyle(Palette.ink)
                    Text("Welcome back. Use the email and password of your CamCare account.").font(Fonts.body).foregroundStyle(Palette.muted)
                }

                EmailField(text: $email)
                    .focused($field, equals: .email)
                    .submitLabel(.next)
                    .onSubmit { field = .password }

                VStack(alignment: .trailing, spacing: 4) {
                    PasswordField(label: "Password", text: $password, isNew: false)
                        .focused($field, equals: .password)
                        .submitLabel(.go)
                        .onSubmit { if canSubmit { Task { await submit() } } }
                    Button("Forgot password?") { onForgot(email.trimmingCharacters(in: .whitespaces)) }
                        .font(Fonts.label)
                        .foregroundStyle(Palette.primaryDark)
                        .frame(minHeight: 44)
                }

                if let error {
                    ErrorText(error)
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
                    Task { await submit() }
                } label: {
                    if working { ProgressView().tint(.white) } else { Text("Sign in") }
                }
                .buttonStyle(.primary)
                .disabled(!canSubmit)

                HStack(spacing: 4) {
                    Text("New to CamCare?").font(Fonts.body).foregroundStyle(Palette.muted)
                    Button("Create an account", action: onCreateAccount)
                        .font(Fonts.app(15, .semibold, relativeTo: .body))
                        .foregroundStyle(Palette.primaryDark)
                        .frame(minHeight: 44)
                }
                .frame(maxWidth: .infinity)
            }
            .padding(Metrics.screenPadding)
        }
        .scrollDismissesKeyboard(.interactively)
        .background(Palette.page)
        .navigationBarTitleDisplayMode(.inline)
        #if DEBUG
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) { DeveloperServerButton() }
        }
        #endif
        .onAppear { field = .email }
    }

    private func submit() async {
        field = nil
        working = true
        defer { working = false }
        do throws(APIError) {
            try await session.signIn(email: email.trimmingCharacters(in: .whitespaces), password: password)
            // Signed in: the app switches to the home screen by itself.
        } catch {
            self.error = error.message
            offline = error.code == APIError.offline.code
        }
    }
}

// MARK: - Create an account

struct CreateAccountView: View {
    let onHaveAccount: () -> Void

    @Environment(SessionStore.self) private var session
    @State private var name = ""
    @State private var email = ""
    @State private var phone = ""
    @State private var password = ""
    @State private var error: String?
    @State private var working = false
    @FocusState private var field: Field?

    private enum Field { case name, email, phone, password }

    private var canSubmit: Bool {
        !name.trimmingCharacters(in: .whitespaces).isEmpty && EmailInput.isValid(email)
            && PhoneInput.normalized(phone) != nil && password.count >= 8 && !working
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Create your account").font(Fonts.title).foregroundStyle(Palette.ink)
                    Text("It takes a minute. You can book a provider right after.").font(Fonts.body).foregroundStyle(Palette.muted)
                }

                AppTextField(label: "Your name", text: $name, prompt: "Dara")
                    .textContentType(.name)
                    .focused($field, equals: .name)
                    .submitLabel(.next)
                    .onSubmit { field = .email }

                EmailField(text: $email)
                    .focused($field, equals: .email)
                    .submitLabel(.next)
                    .onSubmit { field = .phone }

                PhoneField(text: $phone, note: "Providers call this number about your booking.")
                    .focused($field, equals: .phone)

                PasswordField(label: "Password", text: $password, isNew: true,
                              note: "At least 8 characters. Don't use your name or email.")
                    .focused($field, equals: .password)
                    .submitLabel(.go)
                    .onSubmit { if canSubmit { Task { await submit() } } }

                if let error { ErrorText(error) }

                Button {
                    Task { await submit() }
                } label: {
                    if working { ProgressView().tint(.white) } else { Text("Create account") }
                }
                .buttonStyle(.primary)
                .disabled(!canSubmit)

                Text("By creating an account you agree to CamCare's terms and privacy policy.")
                    .font(Fonts.caption).foregroundStyle(Palette.muted)
                    .frame(maxWidth: .infinity)
                    .multilineTextAlignment(.center)

                HStack(spacing: 4) {
                    Text("Already have an account?").font(Fonts.body).foregroundStyle(Palette.muted)
                    Button("Sign in", action: onHaveAccount)
                        .font(Fonts.app(15, .semibold, relativeTo: .body))
                        .foregroundStyle(Palette.primaryDark)
                        .frame(minHeight: 44)
                }
                .frame(maxWidth: .infinity)
            }
            .padding(Metrics.screenPadding)
        }
        .scrollDismissesKeyboard(.interactively)
        .background(Palette.page)
        .navigationBarTitleDisplayMode(.inline)
        .onAppear { field = .name }
    }

    private func submit() async {
        guard let normalized = PhoneInput.normalized(phone) else { return }
        field = nil
        working = true
        defer { working = false }
        do throws(APIError) {
            try await session.register(name: name.trimmingCharacters(in: .whitespaces),
                                       email: email.trimmingCharacters(in: .whitespaces),
                                       phone: normalized, password: password)
        } catch {
            self.error = error.message
        }
    }
}

// MARK: - Forgot password

struct ForgotPasswordView: View {
    @Environment(SessionStore.self) private var session
    @State private var email: String
    @State private var codeSent = false
    @State private var code = ""
    @State private var password = ""
    @State private var error: String?
    @State private var working = false
    @State private var resendIn = 0
    @State private var resendRound = 0
    @FocusState private var field: Field?

    private enum Field { case email, code, password }

    init(email: String) {
        _email = State(initialValue: email)
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Reset your password").font(Fonts.title).foregroundStyle(Palette.ink)
                    Text(codeSent
                         ? String(localized: "If \(email) has a CamCare account, we sent it a 6-digit code. It works for 15 minutes. Check your spam folder if it doesn't arrive.")
                         : String(localized: "Enter your account's email. We'll send you a 6-digit code to set a new password."))
                        .font(Fonts.body).foregroundStyle(Palette.muted)
                }

                if !codeSent {
                    EmailField(text: $email)
                        .focused($field, equals: .email)
                        .submitLabel(.send)
                        .onSubmit { Task { await sendCode() } }
                    if let error { ErrorText(error) }
                    Button {
                        Task { await sendCode() }
                    } label: {
                        if working { ProgressView().tint(.white) } else { Text("Send code") }
                    }
                    .buttonStyle(.primary)
                    .disabled(!EmailInput.isValid(email) || working)
                } else {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("6-digit code").font(Fonts.label).foregroundStyle(Palette.ink)
                        TextField("000000", text: $code)
                            .font(Fonts.app(24, .semibold, relativeTo: .title))
                            .tracking(6)
                            .multilineTextAlignment(.center)
                            .keyboardType(.numberPad)
                            .textContentType(.oneTimeCode)
                            .frame(minHeight: 56)
                            .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                            .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(Palette.border, lineWidth: 1.5))
                            .focused($field, equals: .code)
                            .accessibilityLabel("6-digit code")
                            .onChange(of: code) { _, new in
                                let digits = String(new.filter(\.isNumber).prefix(6))
                                if digits != new { code = digits }
                                if digits.count == 6 { field = .password }
                            }
                        #if DEBUG
                        Text("Development: the code is in the 'docker compose' window (search for \"email to\").")
                            .font(Fonts.caption).foregroundStyle(Palette.muted)
                        #endif
                    }

                    PasswordField(label: "New password", text: $password, isNew: true,
                                  note: "At least 8 characters. Don't use your name or email.")
                        .focused($field, equals: .password)

                    if let error { ErrorText(error) }

                    Button {
                        Task { await reset() }
                    } label: {
                        if working { ProgressView().tint(.white) } else { Text("Set new password") }
                    }
                    .buttonStyle(.primary)
                    .disabled(code.count != 6 || password.count < 8 || working)

                    HStack {
                        Button("Change email") {
                            codeSent = false
                            code = ""
                            error = nil
                        }
                        Spacer()
                        Button(resendIn > 0 ? "Resend in \(resendIn)s" : "Resend code") {
                            Task { await sendCode() }
                        }
                        .disabled(resendIn > 0 || working)
                    }
                    .font(Fonts.label)
                    .frame(minHeight: 44)
                }
            }
            .padding(Metrics.screenPadding)
        }
        .scrollDismissesKeyboard(.interactively)
        .background(Palette.page)
        .navigationBarTitleDisplayMode(.inline)
        .onAppear { field = EmailInput.isValid(email) ? nil : .email }
        .task(id: resendRound) { await countDown() }
    }

    private func countDown() async {
        while resendIn > 0 {
            try? await Task.sleep(for: .seconds(1))
            if Task.isCancelled { return }
            resendIn -= 1
        }
    }

    private func sendCode() async {
        guard EmailInput.isValid(email), !working else { return }
        working = true
        defer { working = false }
        do throws(APIError) {
            try await session.requestPasswordReset(email: email.trimmingCharacters(in: .whitespaces))
            error = nil
            withAnimation(.snappy) { codeSent = true }
            field = .code
            resendIn = 60
            resendRound += 1
        } catch {
            self.error = error.message
        }
    }

    private func reset() async {
        field = nil
        working = true
        defer { working = false }
        do throws(APIError) {
            try await session.resetPassword(email: email.trimmingCharacters(in: .whitespaces), code: code, newPassword: password)
            // Signed in with the new password: the app switches to the home screen by itself.
        } catch {
            self.error = error.message
            if error.code == "reset.invalid" { code = "" }
        }
    }
}

// MARK: - Phone number, required once

/// Shown when an account has no phone number yet. Providers need it to reach the customer, so it cannot be skipped.
struct PhoneRequiredView: View {
    @Environment(SessionStore.self) private var session
    @State private var phone = ""
    @State private var error: String?
    @State private var saving = false

    var body: some View {
        NavigationStack {
            VStack(alignment: .leading, spacing: 20) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Add your phone number").font(Fonts.title).foregroundStyle(Palette.ink)
                    Text("Providers call this number about your bookings. Only the provider of a booking can see it.")
                        .font(Fonts.body).foregroundStyle(Palette.muted)
                }
                PhoneField(text: $phone, note: nil)
                if let error { ErrorText(error) }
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
            .toolbar {
                Button("Sign out") { Task { await session.signOut() } }
            }
        }
        .interactiveDismissDisabled()
    }

    private func save() async {
        guard let normalized = PhoneInput.normalized(phone) else { return }
        saving = true
        defer { saving = false }
        do throws(APIError) {
            try await session.savePhone(normalized)
        } catch {
            self.error = error.message
        }
    }
}

// MARK: - Fields

/// Email with the right keyboard and autofill, and no capitals or corrections.
struct EmailField: View {
    @Binding var text: String

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Email").font(Fonts.label).foregroundStyle(Palette.ink)
            TextField("you@gmail.com", text: $text)
                .font(Fonts.body)
                .keyboardType(.emailAddress)
                .textContentType(.emailAddress)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .padding(.horizontal, 14)
                .frame(minHeight: Metrics.controlHeight)
                .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
                .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(Palette.border, lineWidth: 1.5))
                .accessibilityLabel("Email")
        }
    }
}

/// A password with a button to show or hide it. `isNew` lets iOS suggest a strong password and save it.
struct PasswordField: View {
    let label: LocalizedStringKey
    @Binding var text: String
    var isNew: Bool
    var note: LocalizedStringKey?

    @State private var visible = false

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(label).font(Fonts.label).foregroundStyle(Palette.ink)
            HStack(spacing: 4) {
                Group {
                    if visible {
                        TextField("", text: $text)
                    } else {
                        SecureField("", text: $text)
                    }
                }
                .font(Fonts.body)
                .textContentType(isNew ? .newPassword : .password)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .accessibilityLabel(Text(label))

                Button {
                    visible.toggle()
                } label: {
                    Image(systemName: visible ? "eye.slash" : "eye")
                        .foregroundStyle(Palette.muted)
                        .frame(width: 44, height: 44)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(visible ? "Hide password" : "Show password")
            }
            .padding(.leading, 14)
            .frame(minHeight: Metrics.controlHeight)
            .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
            .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(Palette.border, lineWidth: 1.5))
            if let note {
                Text(note).font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
    }
}

/// A Cambodian mobile number after a fixed +855.
struct PhoneField: View {
    @Binding var text: String
    var note: LocalizedStringKey?

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Phone number").font(Fonts.label).foregroundStyle(Palette.ink)
            HStack(spacing: 10) {
                Text(verbatim: "+855").font(Fonts.body).foregroundStyle(Palette.muted)
                TextField("12 345 678", text: $text)
                    .font(Fonts.body)
                    .keyboardType(.phonePad)
                    .textContentType(.telephoneNumber)
                    .accessibilityLabel("Phone number")
            }
            .padding(.horizontal, 14)
            .frame(minHeight: Metrics.controlHeight)
            .background(Palette.surface, in: .rect(cornerRadius: Metrics.fieldRadius))
            .overlay(RoundedRectangle(cornerRadius: Metrics.fieldRadius).stroke(Palette.border, lineWidth: 1.5))
            if let note {
                Text(note).font(Fonts.caption).foregroundStyle(Palette.muted)
            }
        }
    }
}

private struct ErrorText: View {
    let message: String

    init(_ message: String) { self.message = message }

    var body: some View {
        Text(message)
            .font(Fonts.app(13, .medium, relativeTo: .subheadline))
            .foregroundStyle(Palette.danger)
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Palette.dangerTint, in: .rect(cornerRadius: Metrics.fieldRadius))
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

/// A quick check before sending; the backend checks again.
enum EmailInput {
    static func isValid(_ raw: String) -> Bool {
        let e = raw.trimmingCharacters(in: .whitespaces)
        guard e.count >= 6, !e.contains(" "), let at = e.firstIndex(of: "@"), e.lastIndex(of: "@") == at else { return false }
        let domain = e[e.index(after: at)...]
        guard let dot = domain.lastIndex(of: "."), dot != domain.startIndex else { return false }
        return domain.distance(from: dot, to: domain.endIndex) > 2 && e.distance(from: e.startIndex, to: at) >= 1
    }
}

#Preview("Welcome") {
    SignInFlow().environment(SessionStore())
}
