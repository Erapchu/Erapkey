import Foundation

/// One bridge session to Erapkey Core (Erapkey.NativeBridge, docs/ios.md).
///
/// `erapkey_call` blocks until the command ends, so every call runs in a detached task off the main thread. Calls
/// may overlap: the actor is not held while a call runs, so `session.lock` can arrive during a sync.
actor CoreClient {
    /// Events from Core (state changes, sync stages), delivered on any thread; consume them on the main actor.
    nonisolated let events: AsyncStream<BridgeEvent>

    private let handle: Int
    private let sink: Unmanaged<EventSink>

    /// The contract version of the linked library, checked before a session is created.
    static var libraryVersion: Int32 { erapkey_version() }

    init(config: BridgeConfig) throws {
        let json = String(decoding: try JSONEncoder().encode(config), as: UTF8.self)
        let handle = json.withCString { erapkey_session_create($0) }
        guard handle != 0 else {
            throw CoreError(code: CoreError.internal, message: "Erapkey Core could not start.")
        }
        self.handle = handle

        var continuation: AsyncStream<BridgeEvent>.Continuation!
        events = AsyncStream(bufferingPolicy: .bufferingNewest(64)) { continuation = $0 }
        let sink = Unmanaged.passRetained(EventSink(continuation: continuation))
        self.sink = sink
        erapkey_set_event_handler(handle, { context, json in
            guard let json, let pointer = UnsafeRawPointer(bitPattern: context) else { return }
            let sink = Unmanaged<EventSink>.fromOpaque(pointer).takeUnretainedValue()
            let data = Data(bytes: json, count: strlen(json))
            if let event = try? JSONDecoder().decode(BridgeEvent.self, from: data) {
                sink.continuation.yield(event)
            }
        }, Int(bitPattern: sink.toOpaque()))
    }

    deinit {
        erapkey_set_event_handler(handle, nil, 0)
        erapkey_session_destroy(handle)
        sink.takeRetainedValue().continuation.finish()
    }

    /// Runs a command without arguments.
    func call<Result: Decodable>(_ command: String, as type: Result.Type = Result.self) async throws -> Result {
        try await send(BridgeRequest<NoArgs>(cmd: command, args: nil))
    }

    /// Runs a command with arguments.
    func call<Args: Encodable, Result: Decodable>(
        _ command: String, _ args: Args, as type: Result.Type = Result.self
    ) async throws -> Result {
        try await send(BridgeRequest(cmd: command, args: args))
    }

    private func send<Args: Encodable, Result: Decodable>(_ request: BridgeRequest<Args>) async throws -> Result {
        let body = String(decoding: try JSONEncoder().encode(request), as: UTF8.self)
        let handle = self.handle
        let data = await Task.detached(priority: .userInitiated) { () -> Data in
            let pointer = body.withCString { erapkey_call(handle, $0) }
            guard pointer != 0, let text = UnsafePointer<CChar>(bitPattern: pointer) else { return Data() }
            defer { erapkey_free(pointer) }
            return Data(bytes: text, count: strlen(text))
        }.value

        let response: BridgeResponse<Result>
        do {
            response = try JSONDecoder().decode(BridgeResponse<Result>.self, from: data)
        } catch {
            throw CoreError(code: CoreError.internal, message: "Erapkey Core returned an unreadable answer to \(request.cmd).")
        }
        if response.ok, let result = response.result {
            return result
        }
        if let failure = response.error {
            throw CoreError(code: failure.code, message: failure.message)
        }
        throw CoreError(code: CoreError.internal, message: "Erapkey Core returned no result for \(request.cmd).")
    }
}

/// Owns the event stream's continuation for the C callback, which gets it through an unretained context pointer.
private final class EventSink: @unchecked Sendable {
    let continuation: AsyncStream<BridgeEvent>.Continuation

    init(continuation: AsyncStream<BridgeEvent>.Continuation) {
        self.continuation = continuation
    }
}
