import SwiftUI

/// Entries in the trash: restore them into their group, or delete them for good. Core deletes the expired ones
/// (the Windows retention) when the list is read and after each unlock.
struct TrashView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var trash: TrashList?
    @State private var chosen: TrashRow?
    @State private var purging: [TrashRow] = []
    @State private var error: String?

    var body: some View {
        NavigationStack {
            content
                .navigationTitle("Trash")
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .confirmationAction) {
                        Button("Done") { dismiss() }
                            .accessibilityIdentifier("doneTrash")
                    }
                    ToolbarItem(placement: .primaryAction) {
                        Menu {
                            Button("Restore all", systemImage: "arrow.uturn.backward") {
                                Task { await restore(trash?.items ?? []) }
                            }
                            .accessibilityIdentifier("restoreAll")
                            Button("Empty trash", systemImage: "trash.slash", role: .destructive) {
                                purging = trash?.items ?? []
                            }
                            .accessibilityIdentifier("emptyTrash")
                        } label: {
                            Label("More", systemImage: "ellipsis.circle")
                        }
                        .disabled(trash?.items.isEmpty ?? true)
                        .accessibilityIdentifier("trashMenu")
                    }
                }
                .confirmationDialog(chosen?.title ?? "", isPresented: chosenBinding, titleVisibility: .visible, presenting: chosen) { row in
                    Button(restoreLabel(row)) { Task { await restore([row]) } }
                        .accessibilityIdentifier("restoreEntry")
                    // This dialog is the confirmation: a second dialog opened from it is not shown, as this one
                    // is still being dismissed.
                    Button("Delete for good", role: .destructive) { Task { await purge([row]) } }
                        .accessibilityIdentifier("purgeEntry")
                } message: { row in
                    Text("Deleted for good on \(row.purgeAt.coreDate, format: .dateTime.day().month().year()). Deleting it now cannot be undone.")
                }
                .confirmationDialog(purgeTitle, isPresented: purgingBinding, titleVisibility: .visible) {
                    Button("Delete for good", role: .destructive) { Task { await purge(purging) } }
                        .accessibilityIdentifier("confirmPurge")
                } message: {
                    Text("This cannot be undone. Other devices delete them at their next sync.")
                }
                .task { await reload() }
        }
    }

    @ViewBuilder
    private var content: some View {
        if let trash {
            if trash.items.isEmpty {
                ContentUnavailableView("The trash is empty", systemImage: "trash",
                                       description: Text("Deleted entries stay here for \(trash.retentionDays) days."))
            } else {
                List {
                    if let error {
                        Label(error, systemImage: "exclamationmark.triangle").foregroundStyle(.red)
                    }
                    Section {
                        ForEach(trash.items) { row in
                            Button { chosen = row } label: { TrashRowView(row: row) }
                                .accessibilityIdentifier("trash-\(row.title)")
                                .swipeActions(edge: .leading) {
                                    Button("Restore", systemImage: "arrow.uturn.backward") { Task { await restore([row]) } }
                                        .tint(.green)
                                }
                                .swipeActions(edge: .trailing) {
                                    Button("Delete", systemImage: "trash", role: .destructive) { purging = [row] }
                                }
                        }
                    } footer: {
                        Text("Entries are deleted for good \(trash.retentionDays) days after they were moved here.")
                    }
                }
                .accessibilityIdentifier("trashList")
            }
        } else if let error {
            ContentUnavailableView("The trash could not be read", systemImage: "exclamationmark.triangle",
                                   description: Text(error))
        } else {
            ProgressView()
        }
    }

    private func restoreLabel(_ row: TrashRow) -> String {
        if let group = row.groupName {
            return String(localized: "Restore to “\(group)”")
        }
        return String(localized: "Restore")
    }

    private var chosenBinding: Binding<Bool> {
        Binding { chosen != nil } set: { if !$0 { chosen = nil } }
    }

    private var purgingBinding: Binding<Bool> {
        Binding { !purging.isEmpty } set: { if !$0 { purging = [] } }
    }

    private var purgeTitle: String {
        purging.count == 1
            ? String(localized: "Delete “\(purging[0].title)” for good?")
            : String(localized: "Delete \(purging.count) entries for good?")
    }

    private func reload() async {
        do {
            trash = try await model.core.call("trash.list")
            error = nil
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            self.error = ErrorText.describe(error)
        }
    }

    private func restore(_ rows: [TrashRow]) async {
        guard !rows.isEmpty else { return }
        await change("entries.restore", rows,
                     done: rows.count == 1 ? String(localized: "Restored") : String(localized: "\(rows.count) entries restored"))
    }

    private func purge(_ rows: [TrashRow]) async {
        guard !rows.isEmpty else { return }
        await change("entries.purge", rows, done: String(localized: "Deleted for good"))
    }

    private func change(_ command: String, _ rows: [TrashRow], done: String) async {
        do {
            let _: Empty = try await model.core.call(command, IdsArgs(ids: rows.map(\.id)))
            model.entriesChanged()
            model.show(done)
            await reload()
        } catch let failure as CoreError where failure.code == CoreError.locked {
            await model.lock()
        } catch {
            self.error = ErrorText.describe(error)
        }
    }
}

struct TrashRowView: View {
    let row: TrashRow

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: row.kind.symbol)
                .foregroundStyle(.secondary)
                .frame(width: 34, height: 34)
                .background(Color.secondary.opacity(0.12), in: RoundedRectangle(cornerRadius: 9))
            VStack(alignment: .leading, spacing: 2) {
                Text(row.title)
                    .font(.body.weight(.medium))
                    .foregroundStyle(.primary)
                    .lineLimit(1)
                if !row.subtitle.isEmpty {
                    Text(row.subtitle)
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
                Text("Deleted \(row.deletedAt.coreDate, format: .relative(presentation: .named))")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
            if let group = row.groupName {
                Label(group, systemImage: "folder")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
        }
        .padding(.vertical, 2)
    }
}
