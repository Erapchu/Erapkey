import SwiftUI

/// One entry. Secrets stay hidden until a row asks Core for its one field (entries.reveal).
struct EntryDetailView: View {
    let row: EntryRow
    @Environment(AppModel.self) private var model
    @State private var detail: EntryDetail?
    @State private var error: String?
    @State private var editing = false
    @State private var confirmTrash = false
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        Group {
            if let detail {
                List { sections(detail) }
                    .listStyle(.insetGrouped)
                    .accessibilityIdentifier("entryDetail")
            } else if let error {
                ContentUnavailableView("The entry could not be opened", systemImage: "exclamationmark.triangle",
                                       description: Text(error))
            } else {
                ProgressView()
            }
        }
        .navigationTitle(detail?.title ?? row.title)
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button("Edit") { editing = true }
                    .disabled(detail == nil)
                    .accessibilityIdentifier("edit")
            }
        }
        .confirmationDialog(String(localized: "Move “\(detail?.title ?? row.title)” to the trash?"),
                            isPresented: $confirmTrash, titleVisibility: .visible) {
            Button("Move to trash", role: .destructive) { Task { await moveToTrash() } }
                .accessibilityIdentifier("confirmTrash")
        } message: {
            Text("You can restore it from the trash.")
        }
        .sheet(isPresented: $editing) {
            if let detail {
                EntryEditorView(mode: .edit(detail)) { saved in
                    self.detail = saved
                    model.show(String(localized: "Saved"))
                }
            }
        }
        .task { await load() }
    }

    @ViewBuilder
    private func sections(_ detail: EntryDetail) -> some View {
        switch detail.kind {
        case .login:
            if let login = detail.login { loginSections(detail.id, login) }
        case .card:
            if let card = detail.card { cardSection(detail.id, card) }
        case .host:
            if let host = detail.host { hostSection(host) }
        case .sshKey:
            if let key = detail.sshKey { sshKeySection(detail.id, key) }
        }

        if !detail.extraFields.isEmpty {
            Section("More fields") {
                ForEach(Array(detail.extraFields.enumerated()), id: \.offset) { _, field in
                    CopyRow(verbatim: field.name, value: field.value)
                }
            }
        }

        if let notes = detail.notes, !notes.isEmpty {
            Section("Notes") {
                Text(notes)
                    .textSelection(.enabled)
            }
        }

        Section {
            Button("Move to trash", systemImage: "trash", role: .destructive) { confirmTrash = true }
                .accessibilityIdentifier("trashEntry")
        }

        Section {
            LabeledContent("Modified") { Text(detail.modifiedAt.coreDate, format: .entryTime) }
            LabeledContent("Created") { Text(detail.createdAt.coreDate, format: .entryTime) }
        }
        .font(.footnote)
        .foregroundStyle(.secondary)
    }

    @ViewBuilder
    private func loginSections(_ id: UUID, _ login: LoginDetail) -> some View {
        Section {
            if let username = login.username, !username.isEmpty {
                CopyRow(title: "Username", value: username)
            }
            if login.hasPassword {
                SecretRow(title: "Password", entryId: id, field: .password)
            }
            if let website = login.website, !website.isEmpty {
                CopyRow(title: "Website", value: website)
                if let url = WebAddress.url(website) {
                    Link(destination: url) {
                        Label("Open website", systemImage: "safari")
                    }
                }
            }
            if login.hasTotp {
                TotpRow(entryId: id)
            }
        }
        if !login.history.isEmpty {
            Section("Password history") {
                ForEach(login.history) { item in
                    SecretRow(label: Text(item.changedAt.coreDate, format: .entryTime),
                              entryId: id, field: .history, index: item.index)
                }
            }
        }
    }

    @ViewBuilder
    private func cardSection(_ id: UUID, _ card: CardDetail) -> some View {
        Section {
            if let brand = card.brand.displayName {
                LabeledContent("Payment network", value: brand)
            }
            if let holder = card.holder, !holder.isEmpty {
                CopyRow(title: "Cardholder", value: holder)
            }
            if card.hasNumber {
                SecretRow(title: "Card number", entryId: id, field: .cardNumber, hidden: card.maskedNumber)
                if card.numberLooksWrong {
                    Label("This number fails the card checksum.", systemImage: "exclamationmark.triangle")
                        .font(.footnote)
                        .foregroundStyle(.orange)
                }
            }
            if let expiry = card.expiry, !expiry.isEmpty {
                LabeledContent("Expires") {
                    HStack(spacing: 6) {
                        Text(expiry)
                        if card.expired {
                            Text("Expired")
                                .font(.caption.weight(.semibold))
                                .padding(.horizontal, 6)
                                .padding(.vertical, 2)
                                .background(Color.orange.opacity(0.2), in: Capsule())
                                .foregroundStyle(.orange)
                                .accessibilityIdentifier("expired")
                        } else if card.expiryInvalid {
                            Image(systemName: "exclamationmark.triangle").foregroundStyle(.orange)
                        }
                    }
                }
            }
            if card.hasCvv {
                SecretRow(title: "Security code", entryId: id, field: .cvv)
            }
            if card.hasPin {
                SecretRow(title: "PIN", entryId: id, field: .pin)
            }
        }
    }

    @ViewBuilder
    private func hostSection(_ host: HostDetail) -> some View {
        Section {
            if let hostname = host.hostname, !hostname.isEmpty {
                CopyRow(title: "Host", value: hostname)
            }
            LabeledContent("Port", value: String(host.port))
            if let username = host.username, !username.isEmpty {
                CopyRow(title: "Username", value: username)
            }
            if let username = host.username, let hostname = host.hostname, !hostname.isEmpty {
                let port = host.port == 22 ? "" : " -p \(host.port)"
                CopyRow(title: "SSH command", value: "ssh \(username.isEmpty ? "" : username + "@")\(hostname)\(port)")
            }
            if let key = host.sshKeyTitle {
                LabeledContent("SSH key", value: key)
            }
        }
    }

    @ViewBuilder
    private func sshKeySection(_ id: UUID, _ key: SshKeyDetail) -> some View {
        Section {
            if let type = key.keyType {
                LabeledContent("Key type", value: type)
            }
            if let fingerprint = key.fingerprint {
                CopyRow(title: "Fingerprint", value: fingerprint, monospaced: true)
            }
            if let publicKey = key.publicKey, !publicKey.isEmpty {
                CopyRow(title: "Public key", value: publicKey, monospaced: true)
            }
            if key.hasPrivateKey {
                SecretRow(title: "Private key", entryId: id, field: .privateKey)
            }
            if key.hasPassphrase {
                SecretRow(title: "Passphrase", entryId: id, field: .passphrase)
            }
        }
    }

    private func moveToTrash() async {
        do {
            let _: Empty = try await model.core.call("entries.trash", IdArgs(id: row.id))
            model.entriesChanged()
            model.show(String(localized: "Moved to trash"))
            dismiss()
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            model.show(ErrorText.describe(error))
        }
    }

    private func load() async {
        do {
            detail = try await model.core.call("entries.get", IdArgs(id: row.id))
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            self.error = ErrorText.describe(error)
        }
    }
}

enum WebAddress {
    /// A website field as an http(s) URL to open; a bare host gets https.
    static func url(_ text: String) -> URL? {
        let trimmed = text.trimmingCharacters(in: .whitespaces)
        let candidate = trimmed.contains("://") ? trimmed : "https://" + trimmed
        guard let url = URL(string: candidate), let scheme = url.scheme?.lowercased(),
              scheme == "http" || scheme == "https", url.host() != nil else { return nil }
        return url
    }
}
