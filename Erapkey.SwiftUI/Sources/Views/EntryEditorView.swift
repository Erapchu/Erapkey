import SwiftUI
import UIKit

/// Creating or editing one entry in a sheet. Editing reads the entry's secrets from Core when the sheet opens and
/// sends back only the fields that changed (design Decision 7): Core keeps everything else as stored.
struct EntryEditorView: View {
    enum Mode {
        case create(EntryKind, groupId: UUID?)
        case edit(EntryDetail)
    }

    let mode: Mode
    let onSaved: (EntryDetail) -> Void

    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var draft = EntryDraft()
    @State private var original = EntryDraft()
    @State private var loaded = false
    @State private var saving = false
    @State private var error: String?
    @State private var groups: [GroupInfo] = []
    @State private var sshKeys: [EntryRow] = []
    @State private var cardCheck: CardCheck?
    @State private var generatedKey: GeneratedSshKey?
    @State private var showPassword = false
    @State private var hasTotp = false
    @State private var totpPreview: TotpPreview?

    private var kind: EntryKind {
        switch mode {
        case .create(let kind, _): kind
        case .edit(let detail): detail.kind
        }
    }

    private var isNew: Bool {
        if case .create = mode { return true }
        return false
    }

    var body: some View {
        NavigationStack {
            Form {
                if let error {
                    Section {
                        Label(error, systemImage: "exclamationmark.triangle")
                            .foregroundStyle(.red)
                            .accessibilityIdentifier("editError")
                    }
                }
                Section {
                    TextField("Name", text: $draft.title)
                        .accessibilityIdentifier("edit-title")
                }
                if loaded {
                    switch kind {
                    case .login: loginFields
                    case .card: cardFields
                    case .host: hostFields
                    case .sshKey: sshKeyFields
                    }
                }
                if !groups.isEmpty {
                    Section {
                        Picker("Group", selection: $draft.groupId) {
                            Text("No group").tag(UUID?.none)
                            ForEach(groups) { group in
                                Text(group.name).tag(UUID?.some(group.id))
                            }
                        }
                        .accessibilityIdentifier("edit-group")
                    }
                }
                Section("Notes") {
                    TextField("Notes", text: $draft.notes, axis: .vertical)
                        .lineLimit(3...10)
                        .accessibilityIdentifier("edit-notes")
                }
            }
            .navigationTitle(isNew ? newTitle : String(localized: "Edit"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                        .accessibilityIdentifier("cancel")
                }
                ToolbarItem(placement: .confirmationAction) {
                    if saving {
                        ProgressView()
                    } else {
                        Button("Save") { Task { await save() } }
                            .disabled(!loaded || draft.title.trimmingCharacters(in: .whitespaces).isEmpty
                                      || (!draft.totpKey.isEmpty && totpPreview == nil))
                            .accessibilityIdentifier("save")
                    }
                }
            }
            .interactiveDismissDisabled(draft != original)
            .task { await load() }
        }
    }

    private var newTitle: String {
        switch kind {
        case .login: String(localized: "New login")
        case .card: String(localized: "New card")
        case .host: String(localized: "New host")
        case .sshKey: String(localized: "New SSH key")
        }
    }

    // MARK: - Fields

    @ViewBuilder
    private var loginFields: some View {
        Section {
            TextField("Username", text: $draft.username)
                .textContentType(.username)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .accessibilityIdentifier("edit-username")
            HStack {
                Group {
                    if showPassword {
                        TextField("Password", text: $draft.password)
                            .font(.body.monospaced())
                    } else {
                        SecureField("Password", text: $draft.password)
                    }
                }
                .textContentType(.newPassword)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .accessibilityIdentifier("edit-password")
                Button(showPassword ? "Hide" : "Show", systemImage: showPassword ? "eye.slash" : "eye") {
                    showPassword.toggle()
                }
                .labelStyle(.iconOnly)
                .buttonStyle(.borderless)
                .accessibilityIdentifier("edit-password-reveal")
            }
            TextField("Website", text: $draft.website)
                .keyboardType(.URL)
                .textContentType(.URL)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .accessibilityIdentifier("edit-website")
        }
        TotpSetupSection(key: $draft.totp, remove: $draft.removeTotp, stored: hasTotp, preview: $totpPreview)
    }

    @ViewBuilder
    private var cardFields: some View {
        Section {
            TextField("Cardholder", text: $draft.holder)
                .textContentType(.name)
                .textInputAutocapitalization(.characters)
                .accessibilityIdentifier("edit-holder")
            TextField("Card number", text: $draft.number)
                .keyboardType(.numberPad)
                .textContentType(.creditCardNumber)
                .font(.body.monospacedDigit())
                .accessibilityIdentifier("edit-number")
                .onChange(of: draft.number) { _, new in
                    let formatted = CardFormat.number(new)
                    if formatted != new { draft.number = formatted }
                }
            if cardCheck?.valid == false, CardFormat.digits(draft.number).count >= 12 {
                Label("This number fails the card checksum.", systemImage: "exclamationmark.triangle")
                    .font(.footnote)
                    .foregroundStyle(.orange)
                    .accessibilityIdentifier("checksumWarning")
            }
            TextField("Expiry (MM/YY)", text: $draft.expiry)
                .keyboardType(.numberPad)
                .font(.body.monospacedDigit())
                .accessibilityIdentifier("edit-expiry")
                .onChange(of: draft.expiry) { old, new in
                    let formatted = CardFormat.expiry(new, typing: new.count > old.count)
                    if formatted != new { draft.expiry = formatted }
                }
            SecureField("Security code", text: $draft.cvv)
                .keyboardType(.numberPad)
                .accessibilityIdentifier("edit-cvv")
                .onChange(of: draft.cvv) { _, new in
                    let digits = CardFormat.digits(new, max: 4)
                    if digits != new { draft.cvv = digits }
                }
            SecureField("PIN", text: $draft.pin)
                .keyboardType(.numberPad)
                .accessibilityIdentifier("edit-pin")
                .onChange(of: draft.pin) { _, new in
                    let digits = CardFormat.digits(new, max: 12)
                    if digits != new { draft.pin = digits }
                }
            Picker("Payment network", selection: $draft.brand) {
                Text(detectedBrandLabel).tag(CardBrand.unknown)
                ForEach(CardBrand.allCases.filter { $0 != .unknown }, id: \.self) { brand in
                    Text(brand.displayName ?? String(localized: "Other")).tag(brand)
                }
            }
            .accessibilityIdentifier("edit-brand")
            // On one row: a modifier on the Section would run for each of its rows.
            .task(id: CardFormat.digits(draft.number)) {
                try? await Task.sleep(for: .milliseconds(250))
                guard !Task.isCancelled else { return }
                cardCheck = try? await model.core.call("card.check", CardNumberArgs(number: draft.number))
            }
        }
    }

    private var detectedBrandLabel: String {
        if let name = cardCheck?.brand.displayName {
            return String(localized: "Automatic (\(name))")
        }
        return String(localized: "Automatic")
    }

    @ViewBuilder
    private var hostFields: some View {
        Section {
            TextField("Host", text: $draft.hostname)
                .keyboardType(.URL)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .accessibilityIdentifier("edit-hostname")
            TextField("Port", text: $draft.port, prompt: Text(verbatim: "22"))
                .keyboardType(.numberPad)
                .accessibilityIdentifier("edit-port")
                .onChange(of: draft.port) { _, new in
                    let digits = CardFormat.digits(new, max: 5)
                    if digits != new { draft.port = digits }
                }
            TextField("Username", text: $draft.username)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .accessibilityIdentifier("edit-hostUsername")
            Picker("SSH key", selection: $draft.sshKeyId) {
                Text("None").tag(UUID?.none)
                ForEach(sshKeys) { key in
                    Text(key.title).tag(UUID?.some(key.id))
                }
                if let linked = draft.sshKeyId, !sshKeys.contains(where: { $0.id == linked }) {
                    Text("Missing key").tag(UUID?.some(linked))
                }
            }
            .accessibilityIdentifier("edit-sshKey")
        }
    }

    @ViewBuilder
    private var sshKeyFields: some View {
        Section {
            TextField("Private key", text: $draft.privateKey, axis: .vertical)
                .font(.caption.monospaced())
                .lineLimit(4...12)
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .accessibilityIdentifier("edit-privateKey")
            HStack {
                Button("Paste", systemImage: "doc.on.clipboard") {
                    if let text = UIPasteboard.general.string { draft.privateKey = text }
                }
                .accessibilityIdentifier("pasteKey")
                Spacer()
                Button("Generate Ed25519", systemImage: "wand.and.stars") {
                    Task { await generateKey() }
                }
                .accessibilityIdentifier("generateKey")
            }
            .buttonStyle(.borderless)
            SecureField("Passphrase", text: $draft.passphrase)
                .accessibilityIdentifier("edit-passphrase")
        } footer: {
            Text("A generated key has no passphrase: the vault protects it.")
        }
        if let generatedKey, draft.privateKey == generatedKey.privateKey {
            Section("Public key") {
                CopyRow(title: "Public key", value: generatedKey.publicKey, monospaced: true)
                    .accessibilityIdentifier("generatedPublicKey")
                if let fingerprint = generatedKey.fingerprint {
                    LabeledContent("Fingerprint") { Text(fingerprint).font(.caption.monospaced()) }
                }
            }
        }
    }

    // MARK: - Loading and saving

    private func load() async {
        guard !loaded else { return }
        do {
            let list: EntryList = try await model.core.call("entries.list", ListArgs(query: nil, groupId: nil))
            groups = list.groups
            sshKeys = list.items.filter { $0.kind == .sshKey }
            switch mode {
            case .create(_, let groupId):
                draft.groupId = groupId
            case .edit(let detail):
                draft = try await EntryDraft.of(detail) { field in
                    let result: RevealResult = try await model.core.call("entries.reveal",
                                                                        RevealArgs(id: detail.id, field: field, index: nil))
                    return result.value
                }
                sshKeys.removeAll { $0.id == detail.id }
                hasTotp = detail.login?.hasTotp ?? false
            }
            original = draft
            loaded = true
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            self.error = ErrorText.describe(error)
        }
    }

    private func generateKey() async {
        do {
            let comment = draft.title.trimmingCharacters(in: .whitespaces)
            let key: GeneratedSshKey = try await model.core.call("ssh.generate", CommentArgs(comment: comment.isEmpty ? nil : comment))
            generatedKey = key
            draft.privateKey = key.privateKey
            draft.passphrase = ""
        } catch {
            self.error = ErrorText.describe(error)
        }
    }

    private func save() async {
        saving = true
        defer { saving = false }
        var patch = draft.patch(from: isNew ? nil : original, kind: kind)
        switch mode {
        case .create(let kind, _):
            patch.kind = kind
        case .edit(let detail):
            patch.id = detail.id
        }
        if let generatedKey, draft.privateKey == generatedKey.privateKey {
            patch.sshKey = patch.sshKey ?? SshKeyPatch()
            patch.sshKey?.publicKey = generatedKey.publicKey
        }
        do {
            let saved: SavedEntry = try await model.core.call("entries.save", patch)
            model.entriesChanged()
            onSaved(saved.entry)
            dismiss()
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            self.error = ErrorText.describe(error)
        }
    }
}

/// The editable fields of an entry as text, for every type at once; only the type's own fields are sent.
struct EntryDraft: Equatable {
    var title = ""
    var notes = ""
    var groupId: UUID?
    var username = ""
    var password = ""
    var website = ""
    var holder = ""
    var number = ""
    var expiry = ""
    var cvv = ""
    var pin = ""
    var brand = CardBrand.unknown
    var hostname = ""
    var port = ""
    var sshKeyId: UUID?
    var privateKey = ""
    var passphrase = ""
    /// A new one-time code key (link or secret) to store; empty keeps the stored one.
    var totp = ""
    /// Remove the stored one-time code on save.
    var removeTotp = false

    var totpKey: String { totp.trimmingCharacters(in: .whitespacesAndNewlines) }

    static func of(_ detail: EntryDetail, reveal: (SecretField) async throws -> String) async throws -> EntryDraft {
        var draft = EntryDraft(title: detail.title, notes: detail.notes ?? "", groupId: detail.groupId)
        if let login = detail.login {
            draft.username = login.username ?? ""
            draft.website = login.website ?? ""
            if login.hasPassword { draft.password = try await reveal(.password) }
        }
        if let card = detail.card {
            draft.holder = card.holder ?? ""
            draft.expiry = card.expiry ?? ""
            draft.brand = card.brandChosen ? card.brand : .unknown
            if card.hasNumber { draft.number = try await reveal(.cardNumber) }
            if card.hasCvv { draft.cvv = try await reveal(.cvv) }
            if card.hasPin { draft.pin = try await reveal(.pin) }
        }
        if let host = detail.host {
            draft.hostname = host.hostname ?? ""
            draft.port = host.port == 22 ? "" : String(host.port)
            draft.username = host.username ?? ""
            draft.sshKeyId = host.sshKeyId
        }
        if let key = detail.sshKey {
            if key.hasPrivateKey { draft.privateKey = try await reveal(.privateKey) }
            if key.hasPassphrase { draft.passphrase = try await reveal(.passphrase) }
        }
        return draft
    }

    /// The fields that differ from `original` (all non-empty ones for a new entry), as a patch for `entries.save`.
    func patch(from original: EntryDraft?, kind: EntryKind) -> EntryPatch {
        func changed<T: Equatable>(_ path: KeyPath<EntryDraft, T>, empty: T) -> T? {
            let value = self[keyPath: path]
            if let original { return value == original[keyPath: path] ? nil : value }
            return value == empty ? nil : value
        }

        var patch = EntryPatch()
        patch.title = changed(\.title, empty: "")
        patch.notes = changed(\.notes, empty: "")
        if original == nil ? groupId != nil : groupId != original?.groupId {
            patch.groupId = groupId ?? UUID.none
        }
        switch kind {
        case .login:
            var login = LoginPatch(username: changed(\.username, empty: ""), website: changed(\.website, empty: ""),
                                   password: changed(\.password, empty: ""))
            if !totpKey.isEmpty {
                login.totp = totpKey
            } else if removeTotp {
                login.totp = ""
            }
            if login.username != nil || login.password != nil || login.website != nil || login.totp != nil { patch.login = login }
        case .card:
            let card = CardPatch(holder: changed(\.holder, empty: ""), number: changed(\.number, empty: ""),
                                 expiry: changed(\.expiry, empty: ""), cvv: changed(\.cvv, empty: ""),
                                 pin: changed(\.pin, empty: ""), brand: changed(\.brand, empty: .unknown))
            if card.holder != nil || card.number != nil || card.expiry != nil || card.cvv != nil || card.pin != nil
                || card.brand != nil { patch.card = card }
        case .host:
            var host = HostPatch(hostname: changed(\.hostname, empty: ""), username: changed(\.username, empty: ""))
            if changed(\.port, empty: "") != nil { host.port = Int(port) ?? 22 }
            if original == nil ? sshKeyId != nil : sshKeyId != original?.sshKeyId { host.sshKeyId = sshKeyId ?? UUID.none }
            if host.hostname != nil || host.port != nil || host.username != nil || host.sshKeyId != nil { patch.host = host }
        case .sshKey:
            let key = SshKeyPatch(privateKey: changed(\.privateKey, empty: ""), passphrase: changed(\.passphrase, empty: ""))
            if key.privateKey != nil || key.passphrase != nil { patch.sshKey = key }
        }
        return patch
    }
}

/// What card fields show while typing, as Core's CardNumbers formats them (Core formats the number again on save).
enum CardFormat {
    static func digits(_ text: String, max: Int = 19) -> String {
        String(text.filter(\.isASCIIDigit).prefix(max))
    }

    /// Groups as printed: 4-6-5 for American Express (34, 37) up to 15 digits, groups of four otherwise; at most 19 digits.
    static func number(_ text: String) -> String {
        let digits = Array(digits(text))
        let amex = digits.count <= 15 && (digits.starts(with: ["3", "4"] as [Character]) || digits.starts(with: ["3", "7"] as [Character]))
        var sizes = amex ? [4, 6, 5] : []
        var result = ""
        var index = 0
        while index < digits.count {
            let size = sizes.isEmpty ? 4 : sizes.removeFirst()
            if !result.isEmpty { result += " " }
            let end = min(index + size, digits.count)
            result += String(digits[index..<end])
            index = end
        }
        return result
    }

    /// `MM/YY` from the digits typed; a first digit above 1 is a month on its own, a month 00 or above 12 is cut.
    static func expiry(_ text: String, typing: Bool) -> String {
        var digits = digits(text, max: 4)
        if digits.isEmpty { return "" }
        if let first = digits.first, first > "1" { digits = String(("0" + digits).prefix(4)) }
        if digits.count >= 2, let month = Int(digits.prefix(2)), month == 0 || month > 12 { digits = String(digits.prefix(1)) }
        switch digits.count {
        case 1: return digits
        case 2: return typing ? digits + "/" : digits
        default: return String(digits.prefix(2)) + "/" + String(digits.dropFirst(2))
        }
    }
}

extension Character {
    var isASCIIDigit: Bool { isASCII && isNumber }
}
