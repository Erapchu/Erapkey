// The C ABI of Erapkey Core for the iPhone app (Erapkey.NativeBridge/Exports.cs, docs/ios.md).
//
// Strings passed in are UTF-8, NUL-terminated and borrowed only for the duration of the call.
// Every nonzero intptr_t string returned is an allocated UTF-8 JSON string: free it with erapkey_free, exactly once.
// No function lets a .NET exception escape.
#include <stdint.h>

// The JSON contract version; the app refuses to start when it differs from the one it was built for.
int32_t erapkey_version(void);

// Creates a session from the JSON configuration ({"dataDirectory":..., "deviceKey":..., ...}).
// Returns 0 on failure; the reason is written to standard error.
intptr_t erapkey_session_create(const char *config_json);

// Runs one command, {"cmd":"...","args":{...}}, and returns {"ok":true,"result":...} or
// {"ok":false,"error":{"code":"...","message":"..."}}. Blocks until the command ends: call it off the main thread.
// Calls on one session may overlap (a lock may arrive while a sync runs).
intptr_t erapkey_call(intptr_t session, const char *request_json);

// Receives events ({"event":"state","unlocked":false}, sync stages). Runs on any thread; event_json is valid only
// during the call. Pass a NULL handler to stop receiving events.
typedef void (*erapkey_event_handler)(intptr_t context, const char *event_json);
void erapkey_set_event_handler(intptr_t session, erapkey_event_handler handler, intptr_t context);

// Locks the vault and releases the session; the handle is invalid afterwards.
void erapkey_session_destroy(intptr_t session);

void erapkey_free(intptr_t result);
