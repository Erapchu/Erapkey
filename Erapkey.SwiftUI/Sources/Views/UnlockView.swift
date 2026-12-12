import SwiftUI

struct UnlockView: View {
    @Environment(AppModel.self) private var model
    @State private var password = ""
    @State private var busy = false
    @State private var error: String?
    @FocusState private var focused: Bool

    var body: some View {
        VStack(spacing: 20) {
            Spacer()
            Image(systemName: "lock.shield.fill")
                .font(.system(size: 56))
                .foregroundStyle(.tint)
                .accessibilityHidden(true)
            Text("Erapkey")
                .font(.largeTitle.bold())
            Text("Enter the master password to unlock your vault.")
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
            SecureField("Master password", text: $password)
                .textFieldStyle(.roundedBorder)
                .focused($focused)
                .submitLabel(.go)
                .onSubmit(unlock)
                .accessibilityIdentifier("password")
            Button(action: unlock) {
                ZStack {
                    Text("Unlock").opacity(busy ? 0 : 1)
                    if busy { ProgressView() }
                }
                .frame(maxWidth: .infinity)
            }
            .buttonStyle(.borderedProminent)
            .controlSize(.large)
            .disabled(password.isEmpty || busy)
            .accessibilityIdentifier("unlock")
            if let error {
                Text(error)
                    .font(.footnote)
                    .foregroundStyle(.red)
                    .multilineTextAlignment(.center)
                    .accessibilityIdentifier("unlockError")
            }
            Spacer()
            Spacer()
        }
        .padding(24)
        .frame(maxWidth: 480)
        .onAppear { focused = true }
    }

    private func unlock() {
        guard !password.isEmpty, !busy else { return }
        // The field is emptied after every attempt.
        let secret = password
        password = ""
        busy = true
        error = nil
        Task {
            defer { busy = false }
            do {
                try await model.unlock(password: secret)
            } catch {
                self.error = ErrorText.describe(error)
                focused = true
            }
        }
    }
}
