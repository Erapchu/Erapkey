using Erapkey.Desktop.Services;
using System.Text.Json.Serialization;

namespace Erapkey.Desktop.Settings
{
    /// <summary>
    /// Source-generated metadata for settings.json. Reading is as lenient as Newtonsoft.Json was, which wrote the files
    /// of earlier versions: names in any case, "NaN" and "Infinity" in quotes, comments and trailing commas.
    /// Properties that are no longer in <see cref="AppSettings"/> are skipped.
    /// </summary>
    [JsonSourceGenerationOptions(
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
        AllowTrailingCommas = true)]
    [JsonSerializable(typeof(AppSettings))]
    internal sealed partial class SettingsJsonContext : JsonSerializerContext
    {
    }

    /// <summary>The native messaging manifest that Chrome and Edge read (see <see cref="NativeMessagingRegistration"/>).</summary>
    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(NativeMessagingManifest))]
    internal sealed partial class ManifestJsonContext : JsonSerializerContext
    {
    }
}
