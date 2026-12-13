import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// A field shown in full, copied with a tap.
struct CopyRow: View {
    let label: Text
    let value: String
    var monospaced = false
    @Environment(AppModel.self) private var model

    init(title: LocalizedStringKey, value: String, monospaced: Bool = false) {
        label = Text(title)
        self.value = value
        self.monospaced = monospaced
    }

    init(verbatim title: String, value: String) {
        label = Text(verbatim: title)
        self.value = value
    }

    var body: some View {
        Button {
            Clipboard.copy(value)
            model.show(String(localized: "Copied"))
        } label: {
            VStack(alignment: .leading, spacing: 4) {
                label
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Text(value)
                    .font(monospaced ? .callout.monospaced() : .body)
                    .foregroundStyle(.primary)
                    .multilineTextAlignment(.leading)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityHint("Copies the value")
    }
}

/// A secret field: hidden until shown, fetched from Core one field at a time, forgotten when the row goes away.
struct SecretRow: View {
    let label: Text
    let entryId: UUID
    let field: SecretField
    var index: Int?
    /// What to show while hidden, such as a masked card number.
    var hidden: String?
    @Environment(AppModel.self) private var model
    @State private var value: String?

    init(title: LocalizedStringKey, entryId: UUID, field: SecretField, index: Int? = nil, hidden: String? = nil) {
        self.init(label: Text(title), entryId: entryId, field: field, index: index, hidden: hidden)
    }

    init(label: Text, entryId: UUID, field: SecretField, index: Int? = nil, hidden: String? = nil) {
        self.label = label
        self.entryId = entryId
        self.field = field
        self.index = index
        self.hidden = hidden
    }

    private var identifier: String {
        index.map { "\(field.rawValue)-\($0)" } ?? field.rawValue
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            label
                .font(.caption)
                .foregroundStyle(.secondary)
            HStack(alignment: .firstTextBaseline) {
                Text(value ?? hidden ?? "••••••••")
                    .font(.body.monospaced())
                    .textSelection(.enabled)
                    .lineLimit(value == nil ? 1 : nil)
                    .accessibilityIdentifier("\(identifier)-value")
                Spacer(minLength: 8)
                Button {
                    Task { await toggle() }
                } label: {
                    Image(systemName: value == nil ? "eye" : "eye.slash")
                }
                .buttonStyle(.borderless)
                .accessibilityLabel(value == nil ? "Show" : "Hide")
                .accessibilityIdentifier("\(identifier)-reveal")
                Button {
                    Task { await copy() }
                } label: {
                    Image(systemName: "doc.on.doc")
                }
                .buttonStyle(.borderless)
                .accessibilityLabel("Copy")
                .accessibilityIdentifier("\(identifier)-copy")
            }
        }
        .onDisappear { value = nil }
    }

    private func toggle() async {
        if value != nil {
            value = nil
        } else {
            value = await fetch()
        }
    }

    private func copy() async {
        guard let secret = await fetch() else { return }
        Clipboard.copy(secret)
        model.show(String(localized: "Copied for 30 seconds"))
    }

    private func fetch() async -> String? {
        do {
            let result: RevealResult = try await model.core.call(
                "entries.reveal", RevealArgs(id: entryId, field: field, index: index))
            return result.value
        } catch {
            model.show(ErrorText.describe(error))
            return nil
        }
    }
}

/// A live one-time code with the seconds left; Core computes every code.
struct TotpRow: View {
    let entryId: UUID
    @Environment(AppModel.self) private var model
    @State private var code: TotpCode?
    @State private var expires = Date.now

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { context in
            let left = max(0, Int(expires.timeIntervalSince(context.date).rounded(.up)))
            HStack {
                VStack(alignment: .leading, spacing: 4) {
                    Text("One-time code")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Text(code.map { Self.grouped($0.code) } ?? "––– –––")
                        .font(.title3.monospacedDigit().weight(.semibold))
                        .accessibilityIdentifier("totp-value")
                }
                Spacer()
                Text("\(left)s")
                    .font(.callout.monospacedDigit())
                    .foregroundStyle(left <= 5 ? Color.red : Color.secondary)
                    .accessibilityIdentifier("totp-seconds")
                Button {
                    guard let code else { return }
                    Clipboard.copy(code.code)
                    model.show(String(localized: "Copied for 30 seconds"))
                } label: {
                    Image(systemName: "doc.on.doc")
                }
                .buttonStyle(.borderless)
                .accessibilityLabel("Copy")
                .accessibilityIdentifier("totp-copy")
            }
        }
        .task {
            while !Task.isCancelled {
                guard let next = await fetch() else { return }
                code = next
                expires = Date.now.addingTimeInterval(TimeInterval(next.secondsLeft))
                try? await Task.sleep(for: .seconds(max(1, next.secondsLeft)))
            }
        }
    }

    private func fetch() async -> TotpCode? {
        do {
            return try await model.core.call("totp.code", IdArgs(id: entryId))
        } catch {
            model.show(ErrorText.describe(error))
            return nil
        }
    }

    static func grouped(_ code: String) -> String {
        guard code.count == 6 || code.count == 8 else { return code }
        let middle = code.index(code.startIndex, offsetBy: code.count / 2)
        return String(code[..<middle]) + " " + String(code[middle...])
    }
}

/// The system pasteboard, used local-only (no Universal Clipboard) with a 30-second expiry.
enum Clipboard {
    static let lifetime: TimeInterval = 30

    static func options(now: Date = .now) -> [UIPasteboard.OptionsKey: Any] {
        [.localOnly: true, .expirationDate: now.addingTimeInterval(lifetime)]
    }

    static func copy(_ text: String) {
        UIPasteboard.general.setItems([[UTType.plainText.identifier: text]], options: options())
    }
}

/// Texts for Core errors the owner can act on; other errors keep Core's message.
enum ErrorText {
    static func describe(_ error: Error) -> String {
        guard let failure = error as? CoreError else { return error.localizedDescription }
        switch failure.code {
        case CoreError.wrongPassword:
            return String(localized: "The master password is wrong, or the file is not an Erapkey vault.")
        case CoreError.unsupportedVaultVersion:
            return String(localized: "This vault was saved by a newer Erapkey. Update the app on this iPhone to open it.")
        case CoreError.passwordTooShort:
            return String(localized: "The master password needs at least 8 characters.")
        case CoreError.wrongKey:
            return String(localized: "Face ID can no longer open the vault. Enter the master password.")
        case CoreError.network:
            return String(localized: "The network request failed. Check the connection and try again.")
        case CoreError.locked:
            return String(localized: "The vault is locked.")
        default:
            return failure.message
        }
    }
}
