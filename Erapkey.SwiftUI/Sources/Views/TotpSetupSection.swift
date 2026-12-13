import CoreImage
import PhotosUI
import SwiftUI
import Vision
import VisionKit

/// The one-time code part of the login editor. A key comes from the camera, an image or the text field (typed or
/// pasted); only the decoded text goes to Core, which reads it (`totp.parseLink`) and, on save, stores it.
struct TotpSetupSection: View {
    /// The key to save: an otpauth://totp/ link or a Base32 secret; empty keeps what is stored.
    @Binding var key: String
    /// Set when the stored code is to be removed on save.
    @Binding var remove: Bool
    /// The entry has a one-time code now.
    let stored: Bool
    @Binding var preview: TotpPreview?

    @Environment(AppModel.self) private var model
    @State private var problem: String?
    @State private var scanning = false
    @State private var photo: PhotosPickerItem?
    /// What came of the last picked image, shown in the section: a toast would be hidden behind the editor sheet.
    @State private var imageNotice: String?

    var body: some View {
        Section {
            if stored && !remove && key.isEmpty {
                Label("A one-time code is set up", systemImage: "timer")
                    .accessibilityIdentifier("totpStored")
                Button("Remove one-time code", systemImage: "trash", role: .destructive) { remove = true }
                    .accessibilityIdentifier("totpRemove")
            } else {
                if remove && key.isEmpty {
                    HStack {
                        Label("The one-time code will be removed", systemImage: "timer")
                            .foregroundStyle(.secondary)
                        Spacer()
                        Button("Undo") { remove = false }
                            .buttonStyle(.borderless)
                            .accessibilityIdentifier("totpUndoRemove")
                    }
                }
                TextField("otpauth:// link or key", text: $key, axis: .vertical)
                    .font(.callout.monospaced())
                    .lineLimit(1...4)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .accessibilityIdentifier("edit-totp")
                    // Modifiers on a Section in a Form go to each of its rows: these sit on one row each, or the
                    // scanner sheet is presented and dismissed by several rows at once (and takes the editor along).
                    .task(id: key) { await read() }
                if let preview, !key.isEmpty {
                    TotpPreviewRow(preview: preview)
                } else if let problem, !key.isEmpty {
                    Label(problem, systemImage: "exclamationmark.triangle")
                        .font(.footnote)
                        .foregroundStyle(.orange)
                        .accessibilityIdentifier("totpError")
                }
                sources
                if let imageNotice {
                    Label(imageNotice, systemImage: "photo.badge.exclamationmark")
                        .font(.footnote)
                        .foregroundStyle(.secondary)
                        .accessibilityIdentifier("totpImageNotice")
                }
            }
        } header: {
            Text("One-time code")
        } footer: {
            if !stored || remove || !key.isEmpty {
                Text("Scan the QR code a website shows when you turn on two-factor sign-in, or paste its setup key.")
            }
        }
    }

    @ViewBuilder
    private var sources: some View {
        HStack(spacing: 16) {
            if QRScannerSheet.isAvailable {
                Button("Scan", systemImage: "qrcode.viewfinder") { scanning = true }
                    .accessibilityIdentifier("totpScan")
            }
            PhotosPicker(selection: $photo, matching: .images) {
                Label("Image", systemImage: "photo")
            }
            .accessibilityIdentifier("totpImage")
            Spacer(minLength: 0)
            PasteButton(payloadType: String.self) { strings in
                if let text = strings.first { key = text.trimmingCharacters(in: .whitespacesAndNewlines) }
            }
            .labelStyle(.iconOnly)
            .accessibilityIdentifier("totpPaste")
        }
        .buttonStyle(.borderless)
        .sheet(isPresented: $scanning) {
            QRScannerSheet { text in
                key = text
                scanning = false
            }
        }
        .onChange(of: photo) { _, item in
            guard let item else { return }
            Task { await readImage(item) }
        }
    }

    private func read() async {
        imageNotice = nil
        let text = key.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !text.isEmpty else {
            preview = nil
            problem = nil
            return
        }
        try? await Task.sleep(for: .milliseconds(250))
        guard !Task.isCancelled else { return }
        do {
            preview = try await model.core.call("totp.parseLink", TextArgs(text: text))
            problem = nil
        } catch {
            preview = nil
            problem = String(localized: "This is not a one-time code key. Expected an otpauth://totp/ link or a Base32 key.")
        }
    }

    private func readImage(_ item: PhotosPickerItem) async {
        defer { photo = nil }
        guard let data = try? await item.loadTransferable(type: Data.self) else {
            imageNotice = String(localized: "The image could not be read.")
            return
        }
        if let text = await QRImageReader.firstCode(in: data) {
            key = text
        } else {
            // What was typed stays: the image simply had no code.
            imageNotice = String(localized: "No QR code found in the image.")
        }
    }
}

struct TotpPreviewRow: View {
    let preview: TotpPreview

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            if let issuer = preview.issuer {
                Text(verbatim: issuer).font(.body.weight(.medium))
            }
            if let account = preview.account {
                Text(verbatim: account).font(.subheadline).foregroundStyle(.secondary)
            }
            HStack {
                if let code = preview.code {
                    Text(verbatim: TotpRow.grouped(code))
                        .font(.title3.monospacedDigit().weight(.semibold))
                }
                Spacer()
                Text("\(preview.digits) digits, every \(preview.period) s")
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
        .accessibilityElement(children: .combine)
        .accessibilityIdentifier("totpPreview")
    }
}

/// QR codes in a picked image, read with Vision on the device.
enum QRImageReader {
    static func firstCode(in data: Data) async -> String? {
        await Task.detached(priority: .userInitiated) {
            guard let image = CIImage(data: data) else { return nil }
            let request = VNDetectBarcodesRequest()
            request.symbologies = [.qr]
            let handler = VNImageRequestHandler(ciImage: image)
            try? handler.perform([request])
            let payloads = (request.results ?? []).compactMap(\.payloadStringValue)
            return payloads.first { $0.lowercased().hasPrefix("otpauth:") } ?? payloads.first
        }.value
    }
}

/// The camera, through VisionKit's data scanner, reading QR codes; the first one read is handed back.
struct QRScannerSheet: View {
    let onCode: (String) -> Void
    @Environment(\.dismiss) private var dismiss

    static var isAvailable: Bool {
        DataScannerViewController.isSupported && DataScannerViewController.isAvailable
    }

    var body: some View {
        NavigationStack {
            QRScanner(onCode: onCode)
                .ignoresSafeArea()
                .navigationTitle("Scan QR code")
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .cancellationAction) {
                        Button("Cancel") { dismiss() }
                    }
                }
        }
    }
}

private struct QRScanner: UIViewControllerRepresentable {
    let onCode: (String) -> Void

    func makeUIViewController(context: Context) -> DataScannerViewController {
        let scanner = DataScannerViewController(
            recognizedDataTypes: [.barcode(symbologies: [.qr])],
            qualityLevel: .balanced,
            recognizesMultipleItems: false,
            isHighFrameRateTrackingEnabled: false,
            isHighlightingEnabled: true)
        scanner.delegate = context.coordinator
        return scanner
    }

    func updateUIViewController(_ scanner: DataScannerViewController, context: Context) {
        if !scanner.isScanning && !context.coordinator.done {
            try? scanner.startScanning()
        }
    }

    static func dismantleUIViewController(_ scanner: DataScannerViewController, coordinator: Coordinator) {
        scanner.stopScanning()
    }

    func makeCoordinator() -> Coordinator { Coordinator(onCode: onCode) }

    @MainActor
    final class Coordinator: NSObject, DataScannerViewControllerDelegate {
        let onCode: (String) -> Void
        private(set) var done = false

        init(onCode: @escaping (String) -> Void) { self.onCode = onCode }

        func dataScanner(_ scanner: DataScannerViewController, didAdd items: [RecognizedItem], allItems: [RecognizedItem]) {
            guard !done else { return }
            for item in items {
                if case .barcode(let barcode) = item, let text = barcode.payloadStringValue {
                    done = true
                    scanner.stopScanning()
                    onCode(text)
                    return
                }
            }
        }
    }
}
