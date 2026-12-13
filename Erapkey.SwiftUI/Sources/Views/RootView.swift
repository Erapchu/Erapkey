import SwiftUI

struct RootView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        content
            .overlay {
                // Covers secrets in the app switcher; the vault locks once the app is in the background.
                if model.phase == .unlocked, scenePhase != .active {
                    PrivacyCover()
                }
            }
            .overlay(alignment: .bottom) {
                if let toast = model.toast {
                    Text(toast)
                        .font(.subheadline.weight(.medium))
                        .padding(.horizontal, 16)
                        .padding(.vertical, 10)
                        .background(.regularMaterial, in: Capsule())
                        .padding(.bottom, 24)
                        .transition(.move(edge: .bottom).combined(with: .opacity))
                        .accessibilityIdentifier("toast")
                }
            }
            .animation(.snappy, value: model.toast)
            .background(WindowReader { model.idle.install(on: $0) })
            .preferredColorScheme(model.colorScheme)
            .onChange(of: scenePhase) { _, phase in
                if phase == .background {
                    Task { await model.lock() }
                }
            }
    }

    @ViewBuilder
    private var content: some View {
        switch model.phase {
        case .starting:
            ProgressView()
                .accessibilityIdentifier("starting")
        case .failed(let message):
            ContentUnavailableView {
                Label("Erapkey cannot start", systemImage: "exclamationmark.octagon")
            } description: {
                Text(message)
            }
            .accessibilityIdentifier("startupFailure")
        case .firstRun:
            FirstRunView()
        case .locked:
            UnlockView()
        case .unlocked:
            EntryListView()
        }
    }
}

private struct PrivacyCover: View {
    var body: some View {
        ZStack {
            Color(uiColor: .systemBackground)
            Image(systemName: "lock.shield.fill")
                .font(.system(size: 56))
                .foregroundStyle(.tint)
        }
        .ignoresSafeArea()
    }
}
