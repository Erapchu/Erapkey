import SwiftUI

/// Creating, renaming and deleting groups. Deleting a group keeps its entries, without a group.
struct GroupsView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var groups: [GroupInfo] = []
    @State private var counts: [UUID: Int] = [:]
    @State private var editing: GroupEditor.Target?
    @State private var deleting: GroupInfo?
    @State private var error: String?

    var body: some View {
        NavigationStack {
            List {
                if let error {
                    Label(error, systemImage: "exclamationmark.triangle").foregroundStyle(.red)
                }
                ForEach(groups) { group in
                    Button {
                        editing = .rename(group)
                    } label: {
                        HStack {
                            Label {
                                Text(verbatim: group.name).foregroundStyle(.primary)
                            } icon: {
                                Image(systemName: GroupIcons.symbol(for: group.icon))
                            }
                            Spacer()
                            Text("\(counts[group.id] ?? 0)")
                                .foregroundStyle(.secondary)
                                .monospacedDigit()
                        }
                    }
                    .accessibilityIdentifier("group-\(group.name)")
                    .swipeActions {
                        Button("Delete", systemImage: "trash", role: .destructive) { deleting = group }
                    }
                    .contextMenu {
                        Button("Rename", systemImage: "pencil") { editing = .rename(group) }
                        Button("Delete", systemImage: "trash", role: .destructive) { deleting = group }
                    }
                }
            }
            .overlay {
                if groups.isEmpty, error == nil {
                    ContentUnavailableView("No groups", systemImage: "folder",
                                           description: Text("Groups sort entries the same way on every device you sync."))
                }
            }
            .navigationTitle("Groups")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .confirmationAction) {
                    Button("Done") { dismiss() }
                        .accessibilityIdentifier("doneGroups")
                }
                ToolbarItem(placement: .primaryAction) {
                    Button("New group", systemImage: "folder.badge.plus") { editing = .create }
                        .accessibilityIdentifier("addGroup")
                }
            }
            .sheet(item: $editing) { target in
                GroupEditor(target: target) { await reload() }
            }
            .confirmationDialog(deleteTitle, isPresented: deletingBinding, titleVisibility: .visible, presenting: deleting) { group in
                Button("Delete group", role: .destructive) { Task { await delete(group) } }
                    .accessibilityIdentifier("confirmDeleteGroup")
            } message: { group in
                Text("Its \(counts[group.id] ?? 0) entries stay in the vault, without a group.")
            }
            .task { await reload() }
        }
    }

    private var deleteTitle: String {
        deleting.map { String(localized: "Delete “\($0.name)”?") } ?? ""
    }

    private var deletingBinding: Binding<Bool> {
        Binding { deleting != nil } set: { if !$0 { deleting = nil } }
    }

    private func reload() async {
        do {
            let list: EntryList = try await model.core.call("entries.list", ListArgs(query: nil, groupId: nil))
            groups = list.groups.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
            counts = Dictionary(grouping: list.items.compactMap(\.groupId), by: { $0 }).mapValues(\.count)
            error = nil
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            self.error = ErrorText.describe(error)
        }
    }

    private func delete(_ group: GroupInfo) async {
        do {
            let _: Empty = try await model.core.call("groups.delete", IdArgs(id: group.id))
            model.entriesChanged()
            model.show(String(localized: "Group deleted"))
            await reload()
        } catch {
            self.error = ErrorText.describe(error)
        }
    }
}

/// The name and icon of a new or existing group.
struct GroupEditor: View {
    enum Target: Identifiable {
        case create
        case rename(GroupInfo)

        var id: String {
            switch self {
            case .create: "new"
            case .rename(let group): group.id.uuidString
            }
        }
    }

    let target: Target
    let onSaved: () async -> Void

    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var icon = GroupIcons.folder
    @State private var error: String?
    @FocusState private var nameFocused: Bool

    var body: some View {
        NavigationStack {
            Form {
                if let error {
                    Label(error, systemImage: "exclamationmark.triangle").foregroundStyle(.red)
                }
                TextField("Name", text: $name)
                    .focused($nameFocused)
                    .submitLabel(.done)
                    .onSubmit { Task { await save() } }
                    .accessibilityIdentifier("groupName")
                Section("Icon") {
                    LazyVGrid(columns: Array(repeating: GridItem(.flexible()), count: 6), spacing: 14) {
                        ForEach(GroupIcons.all, id: \.glyph) { option in
                            Button {
                                icon = option.glyph
                            } label: {
                                Image(systemName: option.symbol)
                                    .font(.title3)
                                    .frame(width: 40, height: 40)
                                    .background(icon == option.glyph ? Color.accentColor.opacity(0.2) : .clear,
                                                in: RoundedRectangle(cornerRadius: 8))
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(Text(option.name))
                            .accessibilityAddTraits(icon == option.glyph ? .isSelected : [])
                        }
                    }
                    .padding(.vertical, 4)
                }
            }
            .navigationTitle(isNew ? String(localized: "New group") : String(localized: "Rename group"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    Button("Cancel") { dismiss() }
                }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Save") { Task { await save() } }
                        .disabled(name.trimmingCharacters(in: .whitespaces).isEmpty)
                        .accessibilityIdentifier("saveGroup")
                }
            }
            .onAppear {
                if case .rename(let group) = target {
                    name = group.name
                    icon = group.icon.flatMap { $0.isEmpty ? nil : $0 } ?? GroupIcons.folder
                }
                nameFocused = true
            }
        }
        .presentationDetents([.medium, .large])
    }

    private var isNew: Bool {
        if case .create = target { return true }
        return false
    }

    private func save() async {
        guard !name.trimmingCharacters(in: .whitespaces).isEmpty else { return }
        var args = GroupArgs(name: name, icon: icon)
        if case .rename(let group) = target { args.id = group.id }
        do {
            let _: GroupInfo = try await model.core.call("groups.save", args)
            model.entriesChanged()
            await onSaved()
            dismiss()
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            self.error = ErrorText.describe(error)
        }
    }
}

/// The group icons of the Windows app (Segoe Fluent glyphs, stored as they are) and the SF Symbols shown for them.
enum GroupIcons {
    struct Option {
        let glyph: String
        let symbol: String
        let name: LocalizedStringResource
    }

    static let folder = "\u{E8B7}"

    static let all: [Option] = [
        Option(glyph: "\u{E8B7}", symbol: "folder", name: "Folder"),
        Option(glyph: "\u{E821}", symbol: "briefcase", name: "Work"),
        Option(glyph: "\u{E80F}", symbol: "house", name: "Home"),
        Option(glyph: "\u{E734}", symbol: "star", name: "Favorites"),
        Option(glyph: "\u{E968}", symbol: "server.rack", name: "Servers"),
        Option(glyph: "\u{E8C7}", symbol: "banknote", name: "Finance"),
        Option(glyph: "\u{E7BF}", symbol: "cart", name: "Shopping"),
        Option(glyph: "\u{E806}", symbol: "airplane", name: "Travel"),
        Option(glyph: "\u{E774}", symbol: "globe", name: "Internet"),
        Option(glyph: "\u{E8D4}", symbol: "book", name: "Books"),
        Option(glyph: "\u{E7FC}", symbol: "gamecontroller", name: "Games"),
        Option(glyph: "\u{E8D6}", symbol: "music.note", name: "Music"),
        Option(glyph: "\u{E8BD}", symbol: "message", name: "Messages"),
        Option(glyph: "\u{E771}", symbol: "person.2", name: "Contacts"),
        Option(glyph: "\u{E790}", symbol: "lightbulb", name: "Ideas"),
        Option(glyph: "\u{EB05}", symbol: "graduationcap", name: "Education"),
        Option(glyph: "\u{EB51}", symbol: "heart", name: "Health"),
        Option(glyph: "\u{EB9F}", symbol: "photo", name: "Photos"),
    ]

    /// The symbol for a stored glyph; a glyph this app does not know, or none, shows a folder.
    static func symbol(for glyph: String?) -> String {
        all.first { $0.glyph == glyph }?.symbol ?? "folder"
    }
}
