import Foundation
import Observation
import SwiftUI

/// App-wide state on the main actor: the Core session, the vault phase and settings. Screens keep their own data
/// (lists, details) and load it through `core`.
@MainActor
@Observable
final class AppModel {
    enum Phase: Equatable {
        case starting
        case failed(String)
        case firstRun
        case locked
        case unlocked
    }

    private(set) var phase: Phase = .starting
    private(set) var coreVersion = ""
    private(set) var settings: SettingsInfo?
    /// A short confirmation shown at the bottom ("Password copied").
    var toast: String?
    /// A vault file offered for import without the picker (UI tests only).
    private(set) var pendingImport: URL?

    /// The last touch, for the idle lock; RootView installs it on the window.
    let idle = IdleMonitor()

    @ObservationIgnored private var client: CoreClient?
    @ObservationIgnored private var started = false
    @ObservationIgnored private var toastTask: Task<Void, Never>?
    @ObservationIgnored private var idleTask: Task<Void, Never>?

    var core: CoreClient {
        get throws {
            guard let client else { throw CoreError(code: CoreError.internal, message: "Erapkey Core is not running.") }
            return client
        }
    }

    var colorScheme: ColorScheme? {
        #if DEBUG
        if let forced = Launch.appearance { return forced }
        #endif
        switch settings?.theme {
        case .light: return .light
        case .dark: return .dark
        default: return nil
        }
    }

    func start() async {
        guard !started else { return }
        started = true
        let linked = CoreClient.libraryVersion
        guard linked == CoreContract.version else {
            phase = .failed("This app was built for Erapkey Core contract \(CoreContract.version), but the included Core uses \(linked). Install a matching build.")
            return
        }
        do {
            let directory = try Self.dataDirectory()
            let deviceKey = try? Keychain.deviceKey()
            let config = BridgeConfig(
                dataDirectory: directory.path(percentEncoded: false),
                deviceKey: deviceKey?.base64EncodedString(),
                culture: Locale.preferredLanguages.first,
                yandex: nil,
                google: nil)
            let client = try await Task.detached(priority: .userInitiated) { try CoreClient(config: config) }.value
            self.client = client
            Task { [weak self] in
                for await event in client.events {
                    self?.handle(event)
                }
            }

            let info: AppInfo = try await client.call("app.info")
            guard info.contractVersion == CoreContract.version else {
                phase = .failed("Erapkey Core answered with contract \(info.contractVersion), the app expects \(CoreContract.version).")
                return
            }
            coreVersion = info.coreVersion
            var vaultExists = info.vaultExists
            #if DEBUG
            if Launch.fixture, info.fixtureAvailable, !vaultExists {
                let _: Empty = try await client.call("debug.seedFixture", FixtureArgs(password: Launch.fixturePassword))
                vaultExists = true
                if Launch.importFixture {
                    // Core checks for the vault file on every call: moving it away leaves an empty device and a
                    // real vault file to import, as if picked in Files.
                    let source = FileManager.default.temporaryDirectory.appending(path: "Fixture vault.dat")
                    try? FileManager.default.removeItem(at: source)
                    try FileManager.default.moveItem(at: directory.appending(path: "erapkey.dat"), to: source)
                    pendingImport = source
                    vaultExists = false
                }
            }
            #endif
            settings = try await client.call("settings.get")
            phase = vaultExists ? .locked : .firstRun
        } catch {
            phase = .failed(error.localizedDescription)
        }
    }

    // MARK: - Vault

    func createVault(password: String) async throws {
        let _: Empty = try await core.call("vault.create", PasswordArgs(password: password))
        didUnlock()
    }

    /// Opens a vault file picked in Files. Core reads a private copy and keeps it only if the password opens it.
    func importVault(from url: URL, password: String) async throws {
        let access = url.startAccessingSecurityScopedResource()
        defer { if access { url.stopAccessingSecurityScopedResource() } }
        let copy = FileManager.default.temporaryDirectory.appending(path: UUID().uuidString + ".dat")
        try FileManager.default.copyItem(at: url, to: copy)
        defer { try? FileManager.default.removeItem(at: copy) }
        let _: Empty = try await core.call("vault.import", ImportArgs(path: copy.path(percentEncoded: false), password: password))
        pendingImport = nil
        didUnlock()
    }

    func unlock(password: String) async throws {
        let _: Empty = try await core.call("session.unlock", PasswordArgs(password: password))
        didUnlock()
    }

    func lock() async {
        guard phase == .unlocked else { return }
        phase = .locked
        idleTask?.cancel()
        _ = try? await core.call("session.lock", as: Empty.self)
    }

    /// Seconds without a touch before the vault locks, or nil when the idle lock is off.
    var idleTimeout: TimeInterval? {
        #if DEBUG
        if let seconds = Launch.idleSeconds { return seconds }
        #endif
        return settings?.idleLockTimeout.minutes.map { TimeInterval($0 * 60) }
    }

    private func didUnlock() {
        phase = .unlocked
        idle.touched()
        idleTask?.cancel()
        idleTask = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(1))
                guard let self, self.phase == .unlocked else { return }
                if let timeout = self.idleTimeout, Date.now.timeIntervalSince(self.idle.lastActivity) >= timeout {
                    await self.lock()
                    return
                }
            }
        }
    }

    // MARK: - Settings

    func updateSettings(_ patch: SettingsPatch) async {
        do {
            settings = try await core.call("settings.set", patch)
        } catch {
            show(error.localizedDescription)
        }
    }

    // MARK: - Entries

    /// Bumped after an entry was saved; lists reload when it changes.
    private(set) var entriesRevision = 0

    func entriesChanged() {
        entriesRevision += 1
    }

    // MARK: - Feedback

    func show(_ message: String) {
        toast = message
        toastTask?.cancel()
        toastTask = Task { [weak self] in
            try? await Task.sleep(for: .seconds(2))
            guard !Task.isCancelled else { return }
            self?.toast = nil
        }
    }

    // MARK: - Private

    private func handle(_ event: BridgeEvent) {
        switch event.event {
        case "state":
            if event.unlocked == false, phase == .unlocked {
                phase = .locked
                idleTask?.cancel()
            }
        default:
            break
        }
    }

    /// Application Support/Erapkey: inside the app container, not visible in Files.
    private static func dataDirectory() throws -> URL {
        let url = URL.applicationSupportDirectory.appending(path: "Erapkey", directoryHint: .isDirectory)
        #if DEBUG
        if Launch.reset {
            try? FileManager.default.removeItem(at: url)
        }
        #endif
        try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }
}

#if DEBUG
/// Launch environment of UI tests (Debug builds only; docs/ios.md).
enum Launch {
    private static var environment: [String: String] { ProcessInfo.processInfo.environment }

    /// Start from an empty data folder.
    static var reset: Bool { environment["ERAPKEY_RESET"] == "1" }
    /// Create the synthetic vault through Core when there is none (the bridge must be a fixture build).
    static var fixture: Bool { environment["ERAPKEY_FIXTURE"] == "1" }
    static var fixturePassword: String { environment["ERAPKEY_FIXTURE_PASSWORD"] ?? "fixture-master-password" }
    /// Offer the fixture vault as a file to import instead of keeping it (needs `fixture`).
    static var importFixture: Bool { environment["ERAPKEY_IMPORT_FIXTURE"] == "1" }
    /// Idle lock after this many seconds instead of the setting.
    static var idleSeconds: TimeInterval? { environment["ERAPKEY_IDLE_SECONDS"].flatMap(TimeInterval.init) }
    static var appearance: ColorScheme? {
        switch environment["ERAPKEY_APPEARANCE"] {
        case "dark": .dark
        case "light": .light
        default: nil
        }
    }
}
#endif
