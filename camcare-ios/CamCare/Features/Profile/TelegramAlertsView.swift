import SwiftUI

/// Telegram alerts: CamCare's alerts on Telegram, free, through the CamCare bot. Apple's push notifications need a paid
/// developer account; Telegram already rings on the phone. Connecting opens the bot with a one-time link.
struct TelegramAlertsView: View {
    @Environment(\.openURL) private var openURL
    @Environment(\.scenePhase) private var scenePhase
    @State private var status: TelegramStatus?
    @State private var link: TelegramLink?
    @State private var error: String?
    @State private var working = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Image(systemName: "paperplane.circle.fill")
                    .font(.system(size: 56))
                    .foregroundStyle(Palette.primary)
                    .frame(maxWidth: .infinity)
                    .padding(.top, 8)
                    .accessibilityHidden(true)

                if let status {
                    content(status)
                } else if let error {
                    ErrorStateView(message: error) { Task { await load() } }
                } else {
                    ProgressView().frame(maxWidth: .infinity).padding(.top, 24)
                }

                if let error, status != nil {
                    Text(error).font(Fonts.label).foregroundStyle(Palette.danger)
                }
            }
            .padding(Metrics.screenPadding)
        }
        .background(Palette.page)
        .navigationTitle("Telegram alerts")
        .navigationBarTitleDisplayMode(.inline)
        .disabled(working)
        .task { await load() }
        // Back from Telegram after pressing Start: check whether it connected.
        .onChange(of: scenePhase) { _, phase in
            if phase == .active, link != nil { Task { await load() } }
        }
        // While a link is open, check every few seconds too.
        .task(id: link?.url) {
            guard link != nil else { return }
            while !Task.isCancelled, status?.linked != true {
                try? await Task.sleep(for: .seconds(3))
                await load()
                if let link, link.expiresAt < .now { self.link = nil }
            }
        }
    }

    @ViewBuilder private func content(_ s: TelegramStatus) -> some View {
        if !s.available {
            explanation("Telegram alerts are not switched on for this CamCare server yet. Your alerts still show in the bell on Home.")
        } else if s.linked {
            HStack(spacing: 8) {
                StatusPill(text: String(localized: "Connected"), kind: .done)
                if let at = s.linkedAt {
                    Text("Since \(CambodiaTime.when(at))").font(Fonts.caption).foregroundStyle(Palette.muted)
                }
            }
            explanation("When a provider accepts, sends a price, starts or finishes the job, or messages you, Telegram rings on your phone.")
            privacy
            Button("Turn off Telegram alerts", role: .destructive) { Task { await unlink() } }
                .buttonStyle(.secondary)
        } else if let link {
            VStack(alignment: .leading, spacing: 10) {
                step(1, String(localized: "Telegram opens a chat with @\(s.botUsername ?? "CamCare")."))
                step(2, String(localized: "Press Start at the bottom of the chat."))
                step(3, String(localized: "Come back here. It connects by itself."))
            }
            .padding(16)
            .card()
            Button {
                openURL(link.url)
            } label: {
                Label("Open Telegram", systemImage: "paperplane.fill")
            }
            .buttonStyle(.primary)
            Text("The link works once, for 10 minutes. No Telegram? Install it from the App Store first.")
                .font(Fonts.caption).foregroundStyle(Palette.muted)
        } else {
            explanation("Get a Telegram message when a provider accepts, sends a price, starts or finishes the job, or messages you. It's free.")
            privacy
            Button {
                Task { await connect() }
            } label: {
                if working { ProgressView().tint(.white) } else { Label("Connect Telegram", systemImage: "paperplane.fill") }
            }
            .buttonStyle(.primary)
        }
    }

    private var privacy: some View {
        Label("Alerts never show your address, your phone number or what you write in the chat.", systemImage: "lock")
            .font(Fonts.caption)
            .foregroundStyle(Palette.muted)
    }

    private func explanation(_ text: LocalizedStringKey) -> some View {
        Text(text).font(Fonts.body).foregroundStyle(Palette.ink).fixedSize(horizontal: false, vertical: true)
    }

    private func step(_ number: Int, _ text: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            Text(verbatim: "\(number)")
                .font(Fonts.label)
                .foregroundStyle(Palette.primaryDark)
                .frame(width: 24, height: 24)
                .background(Palette.primaryTint, in: .circle)
            Text(text).font(Fonts.body).foregroundStyle(Palette.ink)
        }
    }

    private func load() async {
        do throws(APIError) {
            let fresh: TelegramStatus = try await APIClient.shared.get("api/v1/me/telegram")
            status = fresh
            if fresh.linked { link = nil }
            error = nil
        } catch {
            if !error.isCancelled { self.error = error.message }
        }
    }

    private func connect() async {
        working = true
        defer { working = false }
        do throws(APIError) {
            let made: TelegramLink = try await APIClient.shared.post("api/v1/me/telegram/link")
            link = made
            error = nil
            openURL(made.url)
        } catch {
            if !error.isCancelled { self.error = error.message }
        }
    }

    private func unlink() async {
        working = true
        defer { working = false }
        do throws(APIError) {
            status = try await APIClient.shared.delete("api/v1/me/telegram")
            error = nil
        } catch {
            if !error.isCancelled { self.error = error.message }
        }
    }
}
