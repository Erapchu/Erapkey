using Erapkey.Core.Authorization.Responses;
using Erapkey.Core.Clouds.Models;
using Erapkey.Core.Clouds.Services;
using Erapkey.Core.Models;
using Erapkey.Core.Services.Browser;
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Erapkey.Core.Serialization
{
    /// <summary>
    /// Source-generated metadata for everything Core serializes with the default options, so the code needs no
    /// reflection and works in a Native AOT build. The output is the same as that of the reflection serializer
    /// with default options, which wrote the vault and the protected files of earlier versions.
    /// </summary>
    [JsonSerializable(typeof(PasswordVault))]
    [JsonSerializable(typeof(List<Credential>))]
    [JsonSerializable(typeof(Credential))]
    [JsonSerializable(typeof(JsonElement))]
    [JsonSerializable(typeof(JsonObject))]
    [JsonSerializable(typeof(OAuthInfo))]
    [JsonSerializable(typeof(TokenResponse))]
    [JsonSerializable(typeof(TokenErrorResponse))]
    [JsonSerializable(typeof(GoogleUserInfo))]
    [JsonSerializable(typeof(GoogleDriveFileList))]
    [JsonSerializable(typeof(List<BrowserPairing>))]
    // Payloads of the crypto tests.
    [JsonSerializable(typeof(string[]))]
    internal sealed partial class CoreJsonContext : JsonSerializerContext
    {
        /// <summary>
        /// Metadata of <typeparamref name="T"/> for the generic helpers of <see cref="Services.CryptoService"/>.
        /// Throws for a type that is not listed above.
        /// </summary>
        internal static JsonTypeInfo<T> TypeInfo<T>() =>
            Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
            ?? throw new NotSupportedException($"{typeof(T)} is not registered in {nameof(CoreJsonContext)}.");
    }

    /// <summary>
    /// Web defaults (camelCase, case-insensitive names), which <c>ReadFromJsonAsync</c> and <c>JsonContent.Create</c>
    /// use when no options are given.
    /// </summary>
    [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
    [JsonSerializable(typeof(YandexDiskCloudService.TransferLink))]
    [JsonSerializable(typeof(YandexDiskCloudService.ResourceInfo))]
    [JsonSerializable(typeof(YandexDiskCloudService.UserProfile))]
    [JsonSerializable(typeof(GoogleDriveFileMetadata))]
    internal sealed partial class CoreWebJsonContext : JsonSerializerContext
    {
    }
}
