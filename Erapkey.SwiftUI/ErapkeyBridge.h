#include <stdint.h>

// UTF-8 path and password are borrowed only for the duration of the call.
// A nonzero return is an allocated UTF-8 JSON string, freed via erapkey_free.
intptr_t erapkey_read_vault(const char *file_path, const char *master_password);
void erapkey_free(intptr_t result);
#if defined(ERAPKEY_PREVIEW_DEMO)
intptr_t erapkey_read_demo(void);
#endif
