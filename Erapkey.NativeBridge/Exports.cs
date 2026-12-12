using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Erapkey.NativeBridge;

/// <summary>
/// The C ABI of the bridge (Erapkey.SwiftUI/ErapkeyBridge.h). Strings are UTF-8 and NUL-terminated. Every string the
/// bridge returns is allocated here and released by the caller with <c>erapkey_free</c>, exactly once. No export
/// lets an exception escape: failures come back as JSON error envelopes or a zero handle.
/// </summary>
public static unsafe class Exports
{
    [UnmanagedCallersOnly(EntryPoint = "erapkey_version")]
    public static int Version() => Contract.Version;

    /// <summary>Creates a session from the JSON configuration; 0 on failure (the reason goes to standard error).</summary>
    [UnmanagedCallersOnly(EntryPoint = "erapkey_session_create")]
    public static nint SessionCreate(byte* configJson)
    {
        try
        {
            var config = Marshal.PtrToStringUTF8((nint)configJson);
            if (string.IsNullOrEmpty(config))
                return 0;
            var session = BridgeSession.Create(config);
            return GCHandle.ToIntPtr(GCHandle.Alloc(session));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Erapkey Error Exports] Session creation failed | {ex.GetType().Name}: {ex.Message}");
            return 0;
        }
    }

    /// <summary>Runs one JSON command; returns the response JSON. Blocks until the command ends; callable from any thread.</summary>
    [UnmanagedCallersOnly(EntryPoint = "erapkey_call")]
    public static nint Call(nint session, byte* requestJson)
    {
        try
        {
            if (Resolve(session) is not { } bridge)
                return Allocate("{\"ok\":false,\"error\":{\"code\":\"invalid_request\",\"message\":\"The session handle is not valid.\"}}");
            return Allocate(bridge.Call(Marshal.PtrToStringUTF8((nint)requestJson) ?? ""));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Erapkey Error Exports] Call failed | {ex.GetType().Name}: {ex.Message}");
            return Allocate("{\"ok\":false,\"error\":{\"code\":\"internal\",\"message\":\"The bridge failed.\"}}");
        }
    }

    /// <summary>
    /// Sets the event handler, or clears it with a null function. The handler gets <paramref name="context"/> and a
    /// UTF-8 JSON event that is valid only during the call. It may run on any thread.
    /// </summary>
    [UnmanagedCallersOnly(EntryPoint = "erapkey_set_event_handler")]
    public static void SetEventHandler(nint session, delegate* unmanaged<nint, byte*, void> handler, nint context)
    {
        try
        {
            if (Resolve(session) is not { } bridge)
                return;
            if (handler is null)
            {
                bridge.SetEventSink(null);
                return;
            }
            bridge.SetEventSink(json =>
            {
                var utf8 = Allocate(json);
                try
                {
                    handler(context, (byte*)utf8);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(utf8);
                }
            });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Erapkey Error Exports] Setting the event handler failed | {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>Locks the vault and releases the session. The handle is invalid afterwards.</summary>
    [UnmanagedCallersOnly(EntryPoint = "erapkey_session_destroy")]
    public static void SessionDestroy(nint session)
    {
        try
        {
            if (session == 0)
                return;
            var handle = GCHandle.FromIntPtr(session);
            if (handle.Target is BridgeSession bridge)
                bridge.Dispose();
            handle.Free();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Erapkey Error Exports] Session destroy failed | {ex.GetType().Name}: {ex.Message}");
        }
    }

    [UnmanagedCallersOnly(EntryPoint = "erapkey_free")]
    public static void Free(nint pointer)
    {
        if (pointer != 0)
            Marshal.FreeCoTaskMem(pointer);
    }

    private static BridgeSession? Resolve(nint session) =>
        session == 0 ? null : GCHandle.FromIntPtr(session).Target as BridgeSession;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static nint Allocate(string text) => Marshal.StringToCoTaskMemUTF8(text);
}
