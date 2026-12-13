import SwiftUI
import UniformTypeIdentifiers

/// No vault on this iPhone yet: create one, or import a vault file from Files.
struct FirstRunView: View {
    @Environment(AppModel.self) private var model
    @State private var password = ""
    @State private var confirmation = ""
    @State private var importURL: URL?
    @State private var importPassword = ""
    @State private var pickerShown = false
    @State private var busy = false
    @State private var error: String?

    private static let minimumLength = 8

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Label {
                        Text("Erapkey keeps your passwords, cards and keys in one encrypted vault on this iPhone.")
                    } icon: {
                        Image(systemName: "lock.shield.fill").foregroundStyle(.tint)
                    }
                }

                Section {
                    SecureField("Master password", text: $password)
                        .accessibilityIdentifier("newPassword")
                    SecureField("Repeat the master password", text: $confirmation)
                        .accessibilityIdentifier("confirmPassword")
                    Button("Create vault", action: create)
                        .disabled(!canCreate)
                        .accessibilityIdentifier("createVault")
                } header: {
                    Text("New vault")
                } footer: {
                    Text(createHint)
                }

                Section {
                    Button("Choose a vault file", systemImage: "folder") { pickerShown = true }
                        .accessibilityIdentifier("chooseVaultFile")
                    if let importURL {
                        LabeledContent("File", value: importURL.lastPathComponent)
                        SecureField("Master password of this vault", text: $importPassword)
                            .accessibilityIdentifier("importPassword")
                        Button("Open and import", action: importVault)
                            .disabled(importPassword.isEmpty)
                            .accessibilityIdentifier("confirmImport")
                    }
                } header: {
                    Text("Already use Erapkey?")
                } footer: {
                    Text("Import the vault file (erapkey.dat) from your computer or a cloud folder. Erapkey keeps its own copy inside the app only if the master password opens it.")
                }

                if let error {
                    Section {
                        Text(error)
                            .foregroundStyle(.red)
                            .accessibilityIdentifier("firstRunError")
                    }
                }
            }
            .navigationTitle("Welcome")
            .disabled(busy)
            .overlay {
                if busy { ProgressView().controlSize(.large) }
            }
            .task(id: model.pendingImport) {
                if let offered = model.pendingImport { importURL = offered }
            }
            .fileImporter(isPresented: $pickerShown, allowedContentTypes: [.data, .item]) { result in
                switch result {
                case .success(let url):
                    importURL = url
                    error = nil
                case .failure:
                    error = String(localized: "That file could not be opened.")
                }
            }
        }
    }

    private var canCreate: Bool {
        password.count >= Self.minimumLength && password == confirmation && !busy
    }

    private var createHint: LocalizedStringKey {
        if !confirmation.isEmpty, password != confirmation {
            return "The passwords do not match."
        }
        return "At least 8 characters. Nobody can recover the vault if you forget it."
    }

    private func create() {
        guard canCreate else { return }
        let secret = password
        password = ""
        confirmation = ""
        run { try await model.createVault(password: secret) }
    }

    private func importVault() {
        guard let importURL, !importPassword.isEmpty else { return }
        let secret = importPassword
        importPassword = ""
        run { try await model.importVault(from: importURL, password: secret) }
    }

    private func run(_ operation: @escaping () async throws -> Void) {
        busy = true
        error = nil
        Task {
            defer { busy = false }
            do {
                try await operation()
            } catch {
                self.error = ErrorText.describe(error)
            }
        }
    }
}
