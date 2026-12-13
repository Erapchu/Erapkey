import Foundation

// Swift mirror of Erapkey.NativeBridge/Contract.cs (docs/ios.md). Change both together; bump the version when a
// change is not additive. Field names are camelCase, enums are strings, times are Unix milliseconds (UTC).

enum CoreContract {
    static let version: Int32 = 1
}

// MARK: - Session configuration

struct BridgeConfig: Encodable {
    let dataDirectory: String
    let deviceKey: String?
    let culture: String?
    let yandex: OAuthClientConfig?
    let google: OAuthClientConfig?
}

struct OAuthClientConfig: Codable {
    let clientId: String?
    let redirectUri: String?
    var deviceId: String?
    var deviceName: String?
}

// MARK: - Envelope

struct CoreError: LocalizedError, Equatable {
    let code: String
    let message: String

    var errorDescription: String? { message }

    static let locked = "locked"
    static let wrongPassword = "wrong_password"
    static let unsupportedVaultVersion = "unsupported_vault_version"
    static let noVault = "no_vault"
    static let vaultExists = "vault_exists"
    static let passwordTooShort = "password_too_short"
    static let wrongKey = "wrong_key"
    static let notFound = "not_found"
    static let conflict = "conflict"
    static let network = "network"
    static let cancelled = "cancelled"
    static let needsCloudPassword = "needs_cloud_password"
    static let invalidRequest = "invalid_request"
    static let invalidEntry = "invalid_entry"
    static let unknownCommand = "unknown_command"
    static let `internal` = "internal"
}

struct BridgeRequest<Args: Encodable>: Encodable {
    let cmd: String
    let args: Args?
}

struct BridgeResponse<Result: Decodable>: Decodable {
    struct Failure: Decodable {
        let code: String
        let message: String
    }

    let ok: Bool
    let result: Result?
    let error: Failure?
}

struct NoArgs: Encodable {}
struct Empty: Decodable {}

// MARK: - Arguments

struct PasswordArgs: Encodable { let password: String }
struct ImportArgs: Encodable { let path: String; let password: String }
struct ListArgs: Encodable { let query: String?; let groupId: UUID? }
struct IdArgs: Encodable { let id: UUID }
struct RevealArgs: Encodable { let id: UUID; let field: SecretField; let index: Int? }
struct FixtureArgs: Encodable { let password: String }
struct CommentArgs: Encodable { let comment: String? }
struct CardNumberArgs: Encodable { let number: String? }
struct TextArgs: Encodable { let text: String? }
struct IdsArgs: Encodable { let ids: [UUID] }
/// `entries.move`: the nil UUID (or nil) takes the entries out of their groups.
struct MoveArgs: Encodable { let ids: [UUID]; let groupId: UUID? }
/// `groups.save`: no id creates a group; no icon keeps the stored one.
struct GroupArgs: Encodable { var id: UUID?; var name: String; var icon: String? }

/// `entries.save`: nil keeps the stored value, an empty string clears it; what has no property here is kept.
struct EntryPatch: Encodable {
    var id: UUID?
    var kind: EntryKind?
    var title: String?
    var notes: String?
    /// The nil UUID takes the entry out of its group.
    var groupId: UUID?
    var login: LoginPatch?
    var card: CardPatch?
    var host: HostPatch?
    var sshKey: SshKeyPatch?
}

struct LoginPatch: Encodable {
    var username: String?
    var website: String?
    var password: String?
    /// An otpauth://totp/ link or a Base32 secret; an empty string removes the one-time code.
    var totp: String?
}

struct CardPatch: Encodable {
    var holder: String?
    var number: String?
    var expiry: String?
    var cvv: String?
    var pin: String?
    /// `.unknown` detects the brand from the number.
    var brand: CardBrand?
}

struct HostPatch: Encodable {
    var hostname: String?
    var port: Int?
    var username: String?
    /// The nil UUID unlinks the key.
    var sshKeyId: UUID?
}

struct SshKeyPatch: Encodable {
    var privateKey: String?
    var publicKey: String?
    var passphrase: String?
}

extension UUID {
    /// 00000000-0000-0000-0000-000000000000: "none" for a group or a linked key in a patch.
    static let none = UUID(uuid: (0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0))
}

struct SettingsPatch: Encodable {
    var sort: SortType?
    var order: OrderType?
    var idleLockTimeout: IdleLockTimeout?
    var theme: AppTheme?
}

enum SecretField: String, Encodable {
    case password, history, cardNumber, cvv, pin, privateKey, passphrase
}

// MARK: - Enums

/// Decodes an unknown value from a newer Core as the fallback instead of failing the whole response.
protocol LenientEnum: RawRepresentable, Codable where RawValue == String {
    static var fallback: Self { get }
}

extension LenientEnum {
    init(from decoder: Decoder) throws {
        let raw = try decoder.singleValueContainer().decode(String.self)
        self = Self(rawValue: raw) ?? Self.fallback
    }
}

enum EntryKind: String, LenientEnum, Identifiable {
    var id: String { rawValue }

    case login = "Login", sshKey = "SshKey", card = "Card", host = "Host"
    static let fallback = EntryKind.login

    var symbol: String {
        switch self {
        case .login: "key.fill"
        case .card: "creditcard.fill"
        case .host: "server.rack"
        case .sshKey: "terminal.fill"
        }
    }
}

enum SortType: String, LenientEnum, CaseIterable {
    case name = "Name", modified = "Modified", created = "Created", website = "Website"
    static let fallback = SortType.name
}

enum OrderType: String, LenientEnum {
    case ascending = "Ascending", descending = "Descending"
    static let fallback = OrderType.ascending
}

enum IdleLockTimeout: String, LenientEnum, CaseIterable {
    case disabled = "Disabled", fiveMinutes = "FiveMinutes", tenMinutes = "TenMinutes",
         fifteenMinutes = "FifteenMinutes", thirtyMinutes = "ThirtyMinutes", oneHour = "OneHour", twoHours = "TwoHours"
    static let fallback = IdleLockTimeout.fiveMinutes

    var minutes: Int? {
        switch self {
        case .disabled: nil
        case .fiveMinutes: 5
        case .tenMinutes: 10
        case .fifteenMinutes: 15
        case .thirtyMinutes: 30
        case .oneHour: 60
        case .twoHours: 120
        }
    }
}

enum AppTheme: String, LenientEnum {
    case system = "Inherit", light = "Light", dark = "Dark"
    static let fallback = AppTheme.system
}

enum CardBrand: String, LenientEnum, CaseIterable {
    case unknown = "Unknown", visa = "Visa", mastercard = "Mastercard", mir = "Mir",
         americanExpress = "AmericanExpress", unionPay = "UnionPay", jcb = "Jcb", maestro = "Maestro",
         discover = "Discover", other = "Other"
    static let fallback = CardBrand.unknown

    var displayName: String? {
        switch self {
        case .unknown, .other: nil
        case .visa: "Visa"
        case .mastercard: "Mastercard"
        case .mir: "Mir"
        case .americanExpress: "American Express"
        case .unionPay: "UnionPay"
        case .jcb: "JCB"
        case .maestro: "Maestro"
        case .discover: "Discover"
        }
    }
}

// MARK: - Results

struct AppInfo: Decodable {
    let contractVersion: Int
    let coreVersion: String
    let vaultExists: Bool
    let unlocked: Bool
    let fixtureAvailable: Bool
}

struct SessionState: Decodable {
    let vaultExists: Bool
    let unlocked: Bool
}

struct EntryList: Decodable {
    let sort: SortType
    let order: OrderType
    let total: Int
    let items: [EntryRow]
    let groups: [GroupInfo]
}

/// A list row: display fields only, never a secret.
struct EntryRow: Decodable, Identifiable, Hashable {
    let id: UUID
    let kind: EntryKind
    let title: String
    let subtitle: String
    let website: String?
    let groupId: UUID?
    let header: String
    let createdAt: Int64
    let modifiedAt: Int64
    let hasTotp: Bool
}

extension EntryRow {
    /// The row of a just-saved entry, to open it; the list builds its own rows when it reloads.
    init(_ detail: EntryDetail) {
        self.init(id: detail.id, kind: detail.kind, title: detail.title, subtitle: "", website: detail.login?.website,
                  groupId: detail.groupId, header: "", createdAt: detail.createdAt, modifiedAt: detail.modifiedAt,
                  hasTotp: detail.login?.hasTotp ?? false)
    }
}

struct GroupInfo: Decodable, Identifiable, Hashable {
    let id: UUID
    let name: String
    let icon: String?
}

struct EntryDetail: Decodable {
    let id: UUID
    let kind: EntryKind
    let title: String
    let notes: String?
    let groupId: UUID?
    let createdAt: Int64
    let modifiedAt: Int64
    let extraFields: [FieldInfo]
    let login: LoginDetail?
    let card: CardDetail?
    let host: HostDetail?
    let sshKey: SshKeyDetail?
}

struct FieldInfo: Decodable, Hashable {
    let name: String
    let value: String
}

struct LoginDetail: Decodable {
    let username: String?
    let website: String?
    let hasPassword: Bool
    let hasTotp: Bool
    let history: [PasswordHistoryInfo]
}

struct PasswordHistoryInfo: Decodable, Identifiable, Hashable {
    let index: Int
    let changedAt: Int64
    var id: Int { index }
}

struct CardDetail: Decodable {
    let holder: String?
    let maskedNumber: String?
    let expiry: String?
    let expired: Bool
    let expiryInvalid: Bool
    let numberLooksWrong: Bool
    let brand: CardBrand
    let hasNumber: Bool
    let hasCvv: Bool
    let hasPin: Bool
    /// The owner picked the network; otherwise `brand` is detected from the number.
    let brandChosen: Bool
}

struct HostDetail: Decodable {
    let hostname: String?
    let port: Int
    let username: String?
    let sshKeyId: UUID?
    let sshKeyTitle: String?
}

struct SshKeyDetail: Decodable {
    let publicKey: String?
    let keyType: String?
    let fingerprint: String?
    let hasPrivateKey: Bool
    let hasPassphrase: Bool
}

struct RevealResult: Decodable { let value: String }
struct SavedEntry: Decodable { let entry: EntryDetail }
struct GeneratedSshKey: Decodable {
    let privateKey: String
    let publicKey: String
    let keyType: String?
    let fingerprint: String?
}
struct CardCheck: Decodable {
    let brand: CardBrand
    let valid: Bool
}

/// What `totp.parseLink` read from a scanned or pasted key; the secret itself is not sent back.
struct TotpPreview: Decodable, Equatable {
    let issuer: String?
    let account: String?
    let digits: Int
    let period: Int
    let algorithm: String
    let code: String?
    let secondsLeft: Int
}

struct TrashList: Decodable {
    let retentionDays: Int
    let items: [TrashRow]
}

/// An entry in the trash; the group is the one it returns to, while that group exists.
struct TrashRow: Decodable, Identifiable, Hashable {
    let id: UUID
    let kind: EntryKind
    let title: String
    let subtitle: String
    let groupId: UUID?
    let groupName: String?
    let deletedAt: Int64
    let purgeAt: Int64
}

struct TotpCode: Decodable {
    let code: String
    let secondsLeft: Int
    let period: Int
}

struct SettingsInfo: Decodable {
    let sort: SortType
    let order: OrderType
    let idleLockTimeout: IdleLockTimeout
    let theme: AppTheme
}

struct BridgeEvent: Decodable {
    let event: String
    let unlocked: Bool?
    let cloud: String?
    let stage: String?
}

extension FormatStyle where Self == Date.FormatStyle {
    /// Entry dates everywhere in the app: "12 Dec 2026, 21:48" in the owner's locale.
    static var entryTime: Self { .dateTime.day().month(.abbreviated).year().hour().minute() }
}

extension Int64 {
    /// A Core time (Unix milliseconds) as a date.
    var coreDate: Date { Date(timeIntervalSince1970: TimeInterval(self) / 1000) }
}
