import SwiftUI

/// The unlocked vault: entries in the desktop order with section headers, search, sort and a group filter.
struct EntryListView: View {
    @Environment(AppModel.self) private var model
    @State private var list: EntryList?
    @State private var query = ""
    @State private var groupId: UUID?
    @State private var error: String?
    @State private var newEntry: EntryKind?
    @State private var path = NavigationPath()
    @State private var showGroups = false
    @State private var showTrash = false

    private struct Filter: Equatable {
        let query: String
        let groupId: UUID?
        let revision: Int
    }

    private struct ListSection: Identifiable {
        let id: Int
        let header: String
        var rows: [EntryRow]
    }

    var body: some View {
        NavigationStack(path: $path) {
            content
                .navigationTitle(title)
                .navigationDestination(for: EntryRow.self) { EntryDetailView(row: $0) }
                .searchable(text: $query, placement: .navigationBarDrawer(displayMode: .always), prompt: "Search")
                .toolbar { toolbar }
                .sheet(isPresented: $showGroups) { GroupsView() }
                .sheet(isPresented: $showTrash) { TrashView() }
                .sheet(item: $newEntry) { kind in
                    EntryEditorView(mode: .create(kind, groupId: groupId)) { saved in
                        model.show(String(localized: "Saved"))
                        path.append(EntryRow(saved))
                    }
                }
                .task(id: Filter(query: query, groupId: groupId, revision: model.entriesRevision)) {
                    if !query.isEmpty {
                        try? await Task.sleep(for: .milliseconds(200))
                        guard !Task.isCancelled else { return }
                    }
                    await reload()
                }
        }
    }

    @ViewBuilder
    private var content: some View {
        if let list {
            if list.items.isEmpty {
                if query.isEmpty, groupId == nil {
                    ContentUnavailableView("No entries yet", systemImage: "key",
                                           description: Text("Entries you add on this iPhone or sync from your computer appear here."))
                } else {
                    ContentUnavailableView.search(text: query)
                }
            } else {
                List {
                    ForEach(sections(of: list.items)) { section in
                        Section(section.header) {
                            ForEach(section.rows) { row in
                                NavigationLink(value: row) { EntryRowView(row: row) }
                                    .accessibilityIdentifier("entry-\(row.title)")
                                    .swipeActions {
                                        Button("Move to trash", systemImage: "trash", role: .destructive) {
                                            Task { await trash(row) }
                                        }
                                    }
                                    .contextMenu { rowMenu(row, groups: list.groups) }
                            }
                        }
                    }
                }
                .listStyle(.insetGrouped)
                .accessibilityIdentifier("entryList")
            }
        } else if let error {
            ContentUnavailableView {
                Label("The vault could not be read", systemImage: "exclamationmark.triangle")
            } description: {
                Text(error)
            } actions: {
                Button("Try again") { Task { await reload() } }
            }
        } else {
            ProgressView()
        }
    }

    @ToolbarContentBuilder
    private var toolbar: some ToolbarContent {
        ToolbarItem(placement: .topBarLeading) {
            Menu {
                Picker("Sort by", selection: sortBinding) {
                    Text("Name").tag(SortType.name)
                    Text("Date modified").tag(SortType.modified)
                    Text("Date created").tag(SortType.created)
                    Text("Website").tag(SortType.website)
                }
                Picker("Order", selection: orderBinding) {
                    Text("Ascending").tag(OrderType.ascending)
                    Text("Descending").tag(OrderType.descending)
                }
                if let groups = list?.groups, !groups.isEmpty {
                    Picker("Group", selection: $groupId) {
                        Text("All entries").tag(UUID?.none)
                        ForEach(groups) { group in
                            Text(group.name).tag(UUID?.some(group.id))
                        }
                    }
                }
            } label: {
                Label("Sort and filter", systemImage: "line.3.horizontal.decrease.circle")
            }
            .accessibilityIdentifier("sortMenu")
        }
        ToolbarItem(placement: .topBarTrailing) {
            Menu {
                Button("Login", systemImage: EntryKind.login.symbol) { newEntry = .login }
                    .accessibilityIdentifier("add-Login")
                Button("Payment card", systemImage: EntryKind.card.symbol) { newEntry = .card }
                    .accessibilityIdentifier("add-Card")
                Button("Host", systemImage: EntryKind.host.symbol) { newEntry = .host }
                    .accessibilityIdentifier("add-Host")
                Button("SSH key", systemImage: EntryKind.sshKey.symbol) { newEntry = .sshKey }
                    .accessibilityIdentifier("add-SshKey")
            } label: {
                Label("Add entry", systemImage: "plus")
            }
            .accessibilityIdentifier("addEntry")
        }
        ToolbarItemGroup(placement: .bottomBar) {
            Button("Groups", systemImage: "folder") { showGroups = true }
                .accessibilityIdentifier("groups")
            Spacer()
            Button("Trash", systemImage: "trash") { showTrash = true }
                .accessibilityIdentifier("trash")
        }
        ToolbarItem(placement: .topBarTrailing) {
            Button("Lock", systemImage: "lock") {
                Task { await model.lock() }
            }
            .accessibilityIdentifier("lock")
        }
    }

    private var title: String {
        if let groupId, let group = list?.groups.first(where: { $0.id == groupId }) {
            return group.name
        }
        return String(localized: "Vault")
    }

    private var sortBinding: Binding<SortType> {
        Binding {
            model.settings?.sort ?? .name
        } set: { sort in
            Task {
                await model.updateSettings(SettingsPatch(sort: sort))
                await reload()
            }
        }
    }

    private var orderBinding: Binding<OrderType> {
        Binding {
            model.settings?.order ?? .ascending
        } set: { order in
            Task {
                await model.updateSettings(SettingsPatch(order: order))
                await reload()
            }
        }
    }

    @ViewBuilder
    private func rowMenu(_ row: EntryRow, groups: [GroupInfo]) -> some View {
        if !groups.isEmpty || row.groupId != nil {
            Menu("Move to group", systemImage: "folder") {
                Button("No group") { Task { await move(row, to: nil) } }
                    .disabled(row.groupId == nil)
                ForEach(groups) { group in
                    Button(group.name) { Task { await move(row, to: group.id) } }
                        .disabled(row.groupId == group.id)
                }
            }
            .accessibilityIdentifier("moveToGroup")
        }
        Button("Move to trash", systemImage: "trash", role: .destructive) { Task { await trash(row) } }
            .accessibilityIdentifier("moveToTrash")
    }

    private func move(_ row: EntryRow, to group: UUID?) async {
        await change {
            let _: Empty = try await model.core.call("entries.move", MoveArgs(ids: [row.id], groupId: group ?? UUID.none))
            model.show(String(localized: "Moved"))
        }
    }

    private func trash(_ row: EntryRow) async {
        await change {
            let _: Empty = try await model.core.call("entries.trash", IdArgs(id: row.id))
            model.show(String(localized: "Moved to trash"))
        }
    }

    private func change(_ action: () async throws -> Void) async {
        do {
            try await action()
            model.entriesChanged()
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            model.show(ErrorText.describe(error))
        }
    }

    /// Rows come sorted from Core; consecutive rows with the same header form one section.
    private func sections(of rows: [EntryRow]) -> [ListSection] {
        var result: [ListSection] = []
        for row in rows {
            if let last = result.last, last.header == row.header {
                result[result.count - 1].rows.append(row)
            } else {
                result.append(ListSection(id: result.count, header: row.header, rows: [row]))
            }
        }
        return result
    }

    private func reload() async {
        do {
            let args = ListArgs(query: query.isEmpty ? nil : query, groupId: groupId)
            let loaded: EntryList = try await model.core.call("entries.list", args)
            if let groupId, !loaded.groups.contains(where: { $0.id == groupId }) {
                // The group shown was deleted: show all entries again (the change of filter reloads).
                self.groupId = nil
                return
            }
            list = loaded
            error = nil
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            self.error = ErrorText.describe(error)
        }
    }
}

struct EntryRowView: View {
    let row: EntryRow

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: row.kind.symbol)
                .foregroundStyle(.tint)
                .frame(width: 34, height: 34)
                .background(Color.accentColor.opacity(0.12), in: RoundedRectangle(cornerRadius: 9))
            VStack(alignment: .leading, spacing: 2) {
                Text(row.title)
                    .font(.body.weight(.medium))
                    .lineLimit(1)
                if !row.subtitle.isEmpty {
                    Text(row.subtitle)
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
            }
            Spacer(minLength: 0)
            if row.hasTotp {
                Image(systemName: "timer")
                    .foregroundStyle(.secondary)
                    .accessibilityLabel("Has a one-time code")
            }
        }
        .padding(.vertical, 2)
    }
}
