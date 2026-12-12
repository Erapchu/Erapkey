import Foundation
import SwiftUI
import UniformTypeIdentifiers

@main
struct ErapkeyApp: App {
    var body: some Scene {
        WindowGroup { VaultScreen() }
    }
}

private struct Entry: Codable, Identifiable, Hashable, Sendable {
    let id: UUID
    let title: String
    let kind: String
    let website: String?
    let username: String?

    var symbol: String {
        switch kind {
        case "SshKey": "terminal.fill"
        case "Card": "creditcard.fill"
        case "Host": "server.rack"
        default: "key.fill"
        }
    }

    var category: String {
        switch kind {
        case "SshKey": "SSH key"
        case "Card": "Payment card"
        default: kind
        }
    }
}

private enum Core {
    static func read(url: URL, password: String) throws -> [Entry] {
        let access = url.startAccessingSecurityScopedResource()
        defer { if access { url.stopAccessingSecurityScopedResource() } }
        return try url.path.withCString { path in
            try password.withCString { secret in
                try decode(erapkey_read_vault(path, secret))
            }
        }
    }

    #if PREVIEW_CAPTURE
    static func demo() throws -> [Entry] { try decode(erapkey_read_demo()) }
    #endif

    private static func decode(_ pointer: Int) throws -> [Entry] {
        guard pointer != 0, let bytes = UnsafePointer<CChar>(bitPattern: pointer) else {
            throw CocoaError(.fileReadCorruptFile)
        }
        defer { erapkey_free(pointer) }
        let data = Data(String(cString: bytes).utf8)
        return try JSONDecoder().decode([Entry].self, from: data)
    }
}

private struct VaultScreen: View {
    @Environment(\.scenePhase) private var phase
    @State private var importPresented = false
    @State private var selectedFile: URL?
    @State private var password = ""
    @State private var error: String?
    @State private var busy = false
    @State private var isOpen = false
    @State private var entries: [Entry] = []
    @State private var route: [Entry] = []
    @State private var query = ""
    @State private var operation = UUID()

    var body: some View {
        NavigationStack(path: $route) {
            Group {
                if isOpen { list } else { unlock }
            }
            .navigationTitle(isOpen ? "Vault" : "Erapkey")
            .navigationDestination(for: Entry.self) { detail($0) }
            .toolbar {
                if isOpen {
                    ToolbarItem(placement: .topBarTrailing) {
                        Button("Lock", systemImage: "lock", action: lock)
                            .labelStyle(.iconOnly)
                    }
                }
            }
        }
        .tint(.blue)
        .overlay {
            if phase == .background { Color(uiColor: .systemBackground).ignoresSafeArea() }
        }
        .onChange(of: phase) { _, value in
            if value == .background { lock() }
        }
        .fileImporter(isPresented: $importPresented, allowedContentTypes: [.data]) { selection in
            do {
                selectedFile = try selection.get()
                error = nil
            } catch {
                self.error = "Could not open that file."
            }
        }
        #if PREVIEW_CAPTURE
        .task { await loadPreviewIfRequested() }
        #endif
    }

    private var unlock: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 22) {
                Image(systemName: "lock.shield.fill")
                    .font(.system(size: 42, weight: .semibold))
                    .foregroundStyle(.blue)
                    .padding(14)
                    .background(.blue.opacity(0.10), in: RoundedRectangle(cornerRadius: 22))
                    .accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 6) {
                    Text("Your vault").font(.title2.bold())
                    Text("Open an encrypted Erapkey vault on this iPhone.")
                        .foregroundStyle(.secondary)
                }
                if let selectedFile {
                    Label(selectedFile.lastPathComponent, systemImage: "doc.badge.lock")
                        .font(.subheadline)
                    SecureField("Master password", text: $password)
                        .textContentType(.password)
                        .textFieldStyle(.roundedBorder)
                        .submitLabel(.go)
                        .onSubmit(unlockSelection)
                    Button(action: unlockSelection) {
                        if busy { ProgressView().frame(maxWidth: .infinity) }
                        else { Text("Unlock").frame(maxWidth: .infinity) }
                    }
                    .buttonStyle(.borderedProminent)
                    .controlSize(.large)
                    .disabled(password.isEmpty || busy)
                }
                Button(selectedFile == nil ? "Choose vault file" : "Choose another file", systemImage: "folder") {
                    importPresented = true
                }
                .buttonStyle(.bordered)
                .controlSize(.large)
                .disabled(busy)
                if let error { Text(error).font(.footnote).foregroundStyle(.red) }
                Label("Your data stays on this device.", systemImage: "iphone")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }
            .padding(24)
            .frame(maxWidth: 560, alignment: .leading)
            .frame(maxWidth: .infinity)
        }
        .background(Color(uiColor: .systemGroupedBackground))
    }

    private var list: some View {
        List {
            Section {
                ForEach(entries.filter {
                    query.isEmpty || $0.title.localizedCaseInsensitiveContains(query)
                    || ($0.website?.localizedCaseInsensitiveContains(query) ?? false)
                }) { entry in
                    NavigationLink(value: entry) {
                        Label {
                            VStack(alignment: .leading, spacing: 4) {
                                Text(entry.title).font(.body.weight(.medium))
                                Text(entry.website ?? entry.category)
                                    .font(.subheadline)
                                    .foregroundStyle(.secondary)
                            }
                        } icon: {
                            Image(systemName: entry.symbol)
                                .foregroundStyle(.blue)
                                .frame(width: 34, height: 34)
                                .background(.blue.opacity(0.10), in: RoundedRectangle(cornerRadius: 10))
                        }
                        .padding(.vertical, 4)
                    }
                }
            } header: {
                Text("All items · \(entries.count)")
            }
        }
        .listStyle(.insetGrouped)
        .searchable(text: $query, prompt: "Search vault")
    }

    private func detail(_ entry: Entry) -> some View {
        List {
            Section {
                Label(entry.category, systemImage: entry.symbol)
                if let username = entry.username { LabeledContent("Username", value: username) }
                if let website = entry.website { LabeledContent("Website", value: website) }
            }
            Section {
                Label("Erapkey Core opens this vault locally.", systemImage: "lock.shield")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }
        }
        .navigationTitle(entry.title)
        .navigationBarTitleDisplayMode(.inline)
    }

    private func unlockSelection() {
        guard !busy, let selectedFile, !password.isEmpty else { return }
        busy = true
        error = nil
        let attempted = UUID()
        operation = attempted
        let secret = password
        password = ""
        Task {
            let result = await Task.detached(priority: .userInitiated) {
                Result { try Core.read(url: selectedFile, password: secret) }
            }.value
            guard operation == attempted else { return }
            busy = false
            switch result {
            case .success(let rows): entries = rows; isOpen = true
            case .failure: error = "Could not open the vault. Check the file and master password."
            }
        }
    }

    private func lock() {
        operation = UUID()
        route.removeAll()
        entries.removeAll()
        password = ""
        query = ""
        error = nil
        busy = false
        isOpen = false
    }

    #if PREVIEW_CAPTURE
    private func loadPreviewIfRequested() async {
        let mode = ProcessInfo.processInfo.arguments.first { $0.hasPrefix("--capture-") }
        guard let mode else { return }
        do {
            let rows = try await Task.detached { try Core.demo() }.value
            guard rows.count == 6 else { return }
            if mode != "--capture-unlock" {
                entries = rows
                isOpen = true
                if mode == "--capture-detail", let first = rows.first { route = [first] }
            }
            let documents = URL.documentsDirectory
            try FileManager.default.createDirectory(at: documents, withIntermediateDirectories: true)
            try mode.write(to: documents.appending(path: "erapkey-preview-ready"), atomically: true, encoding: .utf8)
        } catch { print("SwiftUI preview: NativeAOT Core fixture did not load.") }
    }
    #endif
}
