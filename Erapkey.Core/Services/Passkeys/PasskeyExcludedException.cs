using System;

namespace Erapkey.Core.Services.Passkeys;

internal sealed class PasskeyExcludedException() : InvalidOperationException("A passkey in the exclusion list already exists.");
