using Erapkey.Core.Helpers;
using Erapkey.Core.Models;
using Erapkey.Core.Services.Passkeys;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Erapkey.Desktop.Services.Passkeys;

internal static unsafe class WindowsPasskeyApi
{
    private const string WebAuthn = "webauthn.dll";
    internal static readonly Guid ClassId = new(Constants.IsDevBuild
        ? "bd413a83-0fea-4367-8cf7-196ce1b53efb"
        : "87f41918-5f37-413a-bfc6-a52e320d30af");
    private const string PackageName = Constants.IsDevBuild ? "Erapkey.Dev.Identity" : "Erapkey.Identity";

    internal const int NotFound = unchecked((int)0x80090011);
    internal const int NotSupported = unchecked((int)0x80090029);
    internal const int AlreadyExists = unchecked((int)0x8009000F);
    internal const int Cancelled = unchecked((int)0x80090036);
    internal const int AccessDenied = unchecked((int)0x80070005);
    internal const int InvalidArgument = unchecked((int)0x80070057);
    internal const int Busy = unchecked((int)0x800700AA);

    internal static bool IsSupported
    {
        get
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100) ||
                !NativeLibrary.TryLoad(WebAuthn, typeof(WindowsPasskeyApi).Assembly, DllImportSearchPath.System32, out var module))
                return false;
            try { return NativeLibrary.TryGetExport(module, nameof(WebAuthNPluginGetOperationSigningPublicKey), out _); }
            finally { NativeLibrary.Free(module); }
        }
    }

    internal static bool HasIdentity
    {
        get
        {
            uint length = 0;
            if (GetCurrentPackageFullName(ref length, null) != 122)
                return false;
            var buffer = new char[length];
            fixed (char* name = buffer)
                return GetCurrentPackageFullName(ref length, name) == 0 &&
                    new string(name).StartsWith(PackageName + "_", StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static int GetState(out int state) => WebAuthNPluginGetAuthenticatorState(in ClassId, out state);

    internal static void Register()
    {
        var clsid = ClassId;
        var info = PasskeyAuthenticator.EncodeGetInfo();
        fixed (byte* data = info)
        fixed (char* name = Constants.DisplayName)
        fixed (char* rpId = "erapkey.com")
        {
            var options = new AddOptions
            {
                Name = name, Class = &clsid, PluginRpId = rpId,
                AuthenticatorInfo = data, AuthenticatorInfoLength = (uint)info.Length
            };
            var hr = WebAuthNPluginAddAuthenticator(&options, out var response);
            try { Check(hr); }
            finally { WebAuthNPluginFreeAddAuthenticatorResponse(response); }
        }
    }

    internal static void Unregister()
    {
        var hr = WebAuthNPluginRemoveAuthenticator(in ClassId);
        if (hr != NotFound)
            Check(hr);
    }

    internal static byte[] ReadSigningKey() => TakePublicKey(
        WebAuthNPluginGetOperationSigningPublicKey(in ClassId, out var length, out var key), key, length, "passkey request signing");

    internal static byte[] ReadUserVerificationKey() => TakePublicKey(
        WebAuthNPluginGetUserVerificationPublicKey(in ClassId, out var length, out var key), key, length, "Hello verification");

    private static byte[] TakePublicKey(int hr, nint key, uint length, string name)
    {
        try
        {
            Check(hr);
            if (key == 0 || length == 0)
                throw new CryptographicException($"Windows did not return a {name} key.");
            return Bytes(key, length);
        }
        finally { WebAuthNPluginFreePublicKeyResponse(key); }
    }

    /// <summary>
    /// Checks a signature Windows made over SHA-256 of <paramref name="data"/>. The key is a BCRYPT_PUBLIC_KEY_BLOB:
    /// Windows Hello keys are RSA (PSS padding, 32-byte salt), other keys are ECDSA (r||s), as in Microsoft's
    /// Passkey Manager sample.
    /// </summary>
    internal static bool VerifySignature(byte[] keyBlob, ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        using var key = ImportPublicKey(keyBlob);
        if (key.AlgorithmGroup == CngAlgorithmGroup.Rsa)
        {
            using var rsa = new RSACng(key);
            return rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        }

        using var ecdsa = new ECDsaCng(key);
        return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <summary>The algorithm of a Windows public key, for the log.</summary>
    internal static string DescribeKey(byte[] keyBlob)
    {
        using var key = ImportPublicKey(keyBlob);
        return $"{key.Algorithm.Algorithm} {key.KeySize}";
    }

    private static CngKey ImportPublicKey(byte[] keyBlob)
    {
        var key = CngKey.Import(keyBlob, CngKeyBlobFormat.GenericPublicBlob);
        if (key.AlgorithmGroup == CngAlgorithmGroup.Rsa || key.AlgorithmGroup == CngAlgorithmGroup.ECDsa ||
            key.AlgorithmGroup == CngAlgorithmGroup.ECDiffieHellman)
            return key;
        var algorithm = key.Algorithm.Algorithm;
        key.Dispose();
        throw new CryptographicException($"Windows returned an unsupported {algorithm} key.");
    }

    internal static void VerifyUser(nint window, Guid transactionId, string userName, string rpId, byte[] requestBytes)
    {
        var key = ReadUserVerificationKey();
        fixed (char* user = userName)
        fixed (char* hint = rpId)
        {
            var request = new UserVerificationRequest { Window = window, Transaction = &transactionId, User = user, Hint = hint };
            var hr = WebAuthNPluginPerformUserVerification(&request, out var length, out var response);
            try
            {
                Check(hr);
                // Windows signs the encoded request with the Hello key, as Microsoft's sample checks it.
                if (response == 0 || length == 0 || !VerifySignature(key, requestBytes, Bytes(response, length)))
                    throw new COMException("Invalid Windows Hello verification signature.", AccessDenied);
            }
            finally { WebAuthNPluginFreeUserVerificationResponse(response); }
        }
    }

    internal static void ReplaceCache(PasskeyData[] passkeys)
    {
        Check(WebAuthNPluginAuthenticatorRemoveAllCredentials(in ClassId));
        if (passkeys.Length == 0)
            return;

        var entries = new CredentialMetadata[passkeys.Length];
        try
        {
            for (var i = 0; i < passkeys.Length; i++)
            {
                var passkey = passkeys[i];
                ref var entry = ref entries[i];
                entry.CredentialIdLength = (uint)passkey.CredentialId.Length;
                entry.CredentialId = CopyForCom(passkey.CredentialId);
                entry.RpId = Marshal.StringToCoTaskMemUni(passkey.RpId);
                entry.RpName = Marshal.StringToCoTaskMemUni(NonEmpty(passkey.RpName, passkey.RpId));
                entry.UserIdLength = (uint)passkey.UserHandle.Length;
                entry.UserId = CopyForCom(passkey.UserHandle);
                entry.UserName = Marshal.StringToCoTaskMemUni(NonEmpty(passkey.UserName, passkey.RpId));
                entry.UserDisplayName = Marshal.StringToCoTaskMemUni(NonEmpty(passkey.UserDisplayName, NonEmpty(passkey.UserName, passkey.RpId)));
            }
            fixed (CredentialMetadata* credentials = entries)
                Check(WebAuthNPluginAuthenticatorAddCredentials(in ClassId, (uint)entries.Length, credentials));
        }
        finally
        {
            foreach (var entry in entries)
            {
                Marshal.FreeCoTaskMem(entry.CredentialId);
                Marshal.FreeCoTaskMem(entry.RpId);
                Marshal.FreeCoTaskMem(entry.RpName);
                Marshal.FreeCoTaskMem(entry.UserId);
                Marshal.FreeCoTaskMem(entry.UserName);
                Marshal.FreeCoTaskMem(entry.UserDisplayName);
            }
        }
    }

    internal static MakeRequest DecodeMake(byte[] data)
    {
        fixed (byte* encoded = data)
        {
            var hr = WebAuthNDecodeMakeCredentialRequest((uint)data.Length, encoded, out var request);
            try
            {
                Check(hr);
                var rpId = Encoding.UTF8.GetString(Bytes(request->RpId, request->RpIdLength));
                if (string.IsNullOrWhiteSpace(rpId) || request->User == null || request->HashLength != 32)
                    throw new COMException("Invalid passkey registration request.", InvalidArgument);
                var name = new string(request->User->Name);
                var user = new PasskeyUser(Bytes(request->User->Id, request->User->IdLength), name,
                    NonEmpty(new string(request->User->DisplayName), name));
                var supportsEs256 = new ReadOnlySpan<Algorithm>(request->Algorithms, checked((int)request->AlgorithmCount))
                    .ToArray().Any(algorithm => PasskeyAuthenticator.IsSupported(algorithm.Identifier) &&
                        new string(algorithm.Type) == "public-key");
                return new(rpId, NonEmpty(request->Rp == null ? null : new string(request->Rp->Name), rpId),
                    user, supportsEs256, ReadCredentialIds(request->Exclude));
            }
            finally { WebAuthNFreeDecodedMakeCredentialRequest(request); }
        }
    }

    internal static GetRequest DecodeGet(byte[] data)
    {
        fixed (byte* encoded = data)
        {
            var hr = WebAuthNDecodeGetAssertionRequest((uint)data.Length, encoded, out var request);
            try
            {
                Check(hr);
                var rpId = Encoding.UTF8.GetString(Bytes(request->RpId, request->RpIdLength));
                if (string.IsNullOrWhiteSpace(rpId) || request->HashLength != 32)
                    throw new COMException("Invalid passkey assertion request.", InvalidArgument);
                return new(rpId, Bytes(request->Hash, request->HashLength), ReadCredentialIds(request->Allow));
            }
            finally { WebAuthNFreeDecodedGetAssertionRequest(request); }
        }
    }

    private static byte[][] ReadCredentialIds(CredentialList list)
    {
        var result = new byte[list.Count][];
        for (var i = 0; i < result.Length; i++)
        {
            var credential = list.Credentials[i];
            result[i] = Bytes(credential->Id, credential->IdLength);
        }
        return result;
    }

    /// <summary>Encodes a registration answer ("none" attestation) with the Windows CTAP2 encoder, as Microsoft's sample does.</summary>
    internal static byte[] EncodeMakeResponse(byte[] authenticatorData)
    {
        fixed (byte* data = authenticatorData)
        fixed (char* format = "none")
        {
            var attestation = new CredentialAttestation
            {
                Version = CredentialAttestationVersion,
                FormatType = format,
                AuthenticatorDataLength = (uint)authenticatorData.Length,
                AuthenticatorData = data
            };
            Check(WebAuthNEncodeMakeCredentialResponse(&attestation, out var length, out var encoded));
            return TakeEncoded(encoded, length);
        }
    }

    /// <summary>Encodes a sign-in answer with the Windows CTAP2 encoder, as Microsoft's sample does.</summary>
    internal static byte[] EncodeGetResponse(PasskeyAssertion assertion)
    {
        fixed (byte* data = assertion.AuthenticatorData)
        fixed (byte* signature = assertion.Signature)
        fixed (byte* credentialId = assertion.CredentialId)
        fixed (byte* userId = assertion.UserHandle)
        fixed (char* type = "public-key")
        {
            var user = new UserEntity { Version = 1, IdLength = (uint)assertion.UserHandle.Length, Id = userId };
            var response = new GetAssertionResponse
            {
                Assertion = new AssertionData
                {
                    Version = AssertionVersion,
                    AuthenticatorDataLength = (uint)assertion.AuthenticatorData.Length,
                    AuthenticatorData = data,
                    SignatureLength = (uint)assertion.Signature.Length,
                    Signature = signature,
                    Credential = new CredentialEntry
                    {
                        Version = 1, IdLength = (uint)assertion.CredentialId.Length, Id = credentialId, Type = type
                    },
                    UserIdLength = (uint)assertion.UserHandle.Length,
                    UserId = userId
                },
                User = &user,
                NumberOfCredentials = 1
            };
            Check(WebAuthNEncodeGetAssertionResponse(&response, out var length, out var encoded));
            return TakeEncoded(encoded, length);
        }
    }

    /// <summary>The encoders allocate with CoTaskMemAlloc: the sample hands their buffer to COM as it is.</summary>
    private static byte[] TakeEncoded(nint encoded, uint length)
    {
        try
        {
            if (encoded == 0 || length == 0)
                throw new COMException("Windows returned an empty passkey response.", InvalidArgument);
            return Bytes(encoded, length);
        }
        finally { Marshal.FreeCoTaskMem(encoded); }
    }

    internal static byte[] Bytes(nint data, uint length) => Bytes((byte*)data, length);
    private static byte[] Bytes(byte* data, uint length) => new ReadOnlySpan<byte>(data, checked((int)length)).ToArray();

    internal static nint CopyForCom(byte[] bytes)
    {
        var result = Marshal.AllocCoTaskMem(bytes.Length);
        bytes.CopyTo(new Span<byte>((void*)result, bytes.Length));
        return result;
    }

    internal static void Check(int hr)
    {
        if (hr < 0)
            Marshal.ThrowExceptionForHR(hr, new IntPtr(-1));
    }

    internal static string NonEmpty(string value, string fallback) => string.IsNullOrEmpty(value) ? fallback : value;

    internal sealed record MakeRequest(string RpId, string RpName, PasskeyUser User, bool SupportsEs256, byte[][] Exclude);
    internal sealed record GetRequest(string RpId, byte[] ClientDataHash, byte[][] Allow);

    [StructLayout(LayoutKind.Sequential)]
    private struct AddOptions
    {
        internal char* Name;
        internal Guid* Class;
        internal char* PluginRpId;
        internal char* LightThemeLogo;
        internal char* DarkThemeLogo;
        internal uint AuthenticatorInfoLength;
        internal byte* AuthenticatorInfo;
        internal uint SupportedRpIdCount;
        internal char** SupportedRpIds;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UserVerificationRequest
    {
        internal nint Window;
        internal Guid* Transaction;
        internal char* User;
        internal char* Hint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CredentialMetadata
    {
        internal uint CredentialIdLength;
        internal nint CredentialId;
        internal nint RpId;
        internal nint RpName;
        internal uint UserIdLength;
        internal nint UserId;
        internal nint UserName;
        internal nint UserDisplayName;
    }

    // The decoder owns the structs. We only read their v1 prefixes up to the credential lists.
    [StructLayout(LayoutKind.Sequential)]
    private struct DecodedMake
    {
        internal uint Version;
        internal uint RpIdLength;
        internal byte* RpId;
        internal uint HashLength;
        internal byte* Hash;
        internal RpEntity* Rp;
        internal UserEntity* User;
        internal uint AlgorithmCount;
        internal Algorithm* Algorithms;
        internal CredentialList Exclude;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DecodedGet
    {
        internal uint Version;
        internal char* RpIdText;
        internal uint RpIdLength;
        internal byte* RpId;
        internal uint HashLength;
        internal byte* Hash;
        internal CredentialList Allow;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RpEntity { internal uint Version; internal char* Id; internal char* Name; }

    [StructLayout(LayoutKind.Sequential)]
    private struct UserEntity
    {
        internal uint Version;
        internal uint IdLength;
        internal byte* Id;
        internal char* Name;
        internal char* Icon;
        internal char* DisplayName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Algorithm { internal uint Version; internal char* Type; internal int Identifier; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CredentialList { internal uint Count; internal CredentialId** Credentials; }

    [StructLayout(LayoutKind.Sequential)]
    private struct CredentialId { internal uint Version; internal uint IdLength; internal byte* Id; }

    // Responses use the versions of Microsoft's sample (WEBAUTHN_CREDENTIAL_ATTESTATION_CURRENT_VERSION and
    // WEBAUTHN_ASSERTION_CURRENT_VERSION of webauthn.h). The structs below are complete for those versions:
    // WEBAUTHN_CTAPCBOR_GET_ASSERTION_RESPONSE embeds the assertion by value.
    private const uint CredentialAttestationVersion = 8;
    private const uint AssertionVersion = 6;

    /// <summary>WEBAUTHN_CREDENTIAL_ATTESTATION, version 8.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CredentialAttestation
    {
        internal uint Version;
        internal char* FormatType;
        internal uint AuthenticatorDataLength;
        internal byte* AuthenticatorData;
        internal uint AttestationLength;
        internal byte* Attestation;
        internal uint AttestationDecodeType;
        internal void* AttestationDecode;
        internal uint AttestationObjectLength;
        internal byte* AttestationObject;
        internal uint CredentialIdLength;
        internal byte* CredentialId;
        internal Extensions Extensions;                  // version 2
        internal uint UsedTransport;                     // version 3
        internal int EpAtt;                              // version 4
        internal int LargeBlobSupported;
        internal int ResidentKey;
        internal int PrfEnabled;                         // version 5
        internal uint UnsignedExtensionOutputsLength;    // version 6
        internal byte* UnsignedExtensionOutputs;
        internal void* HmacSecret;                       // version 7
        internal int ThirdPartyPayment;
        internal uint Transports;                        // version 8
        internal uint ClientDataJsonLength;
        internal byte* ClientDataJson;
        internal uint RegistrationResponseJsonLength;
        internal byte* RegistrationResponseJson;
    }

    /// <summary>WEBAUTHN_ASSERTION, version 6.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct AssertionData
    {
        internal uint Version;
        internal uint AuthenticatorDataLength;
        internal byte* AuthenticatorData;
        internal uint SignatureLength;
        internal byte* Signature;
        internal CredentialEntry Credential;
        internal uint UserIdLength;
        internal byte* UserId;
        internal Extensions Extensions;                  // version 2
        internal uint CredLargeBlobLength;
        internal byte* CredLargeBlob;
        internal uint CredLargeBlobStatus;
        internal void* HmacSecret;                       // version 3
        internal uint UsedTransport;                     // version 4
        internal uint UnsignedExtensionOutputsLength;    // version 5
        internal byte* UnsignedExtensionOutputs;
        internal uint ClientDataJsonLength;              // version 6
        internal byte* ClientDataJson;
        internal uint AuthenticationResponseJsonLength;
        internal byte* AuthenticationResponseJson;
    }

    /// <summary>WEBAUTHN_CTAPCBOR_GET_ASSERTION_RESPONSE (webauthnplugin.h).</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct GetAssertionResponse
    {
        internal AssertionData Assertion;
        internal UserEntity* User;
        internal uint NumberOfCredentials;
        internal int UserSelected;
        internal uint LargeBlobKeyLength;
        internal byte* LargeBlobKey;
        internal uint UnsignedExtensionOutputsLength;
        internal byte* UnsignedExtensionOutputs;
    }

    /// <summary>WEBAUTHN_CREDENTIAL.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct CredentialEntry { internal uint Version; internal uint IdLength; internal byte* Id; internal char* Type; }

    /// <summary>WEBAUTHN_EXTENSIONS.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Extensions { internal uint Count; internal void* Items; }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref uint length, char* name);

    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNPluginGetAuthenticatorState(in Guid clsid, out int state);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNPluginAddAuthenticator(AddOptions* options, out nint response);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern void WebAuthNPluginFreeAddAuthenticatorResponse(nint response);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNPluginRemoveAuthenticator(in Guid clsid);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNPluginGetOperationSigningPublicKey(in Guid clsid, out uint length, out nint key);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern void WebAuthNPluginFreePublicKeyResponse(nint response);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNPluginPerformUserVerification(UserVerificationRequest* request, out uint length, out nint response);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern void WebAuthNPluginFreeUserVerificationResponse(nint response);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNPluginGetUserVerificationPublicKey(in Guid clsid, out uint length, out nint key);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNPluginAuthenticatorAddCredentials(in Guid clsid, uint count, CredentialMetadata* entries);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNPluginAuthenticatorRemoveAllCredentials(in Guid clsid);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNDecodeMakeCredentialRequest(uint length, byte* data, out DecodedMake* request);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern void WebAuthNFreeDecodedMakeCredentialRequest(DecodedMake* request);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNDecodeGetAssertionRequest(uint length, byte* data, out DecodedGet* request);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern void WebAuthNFreeDecodedGetAssertionRequest(DecodedGet* request);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNEncodeMakeCredentialResponse(CredentialAttestation* attestation, out uint length, out nint encoded);
    [DllImport(WebAuthn, ExactSpelling = true)] private static extern int WebAuthNEncodeGetAssertionResponse(GetAssertionResponse* response, out uint length, out nint encoded);
}
