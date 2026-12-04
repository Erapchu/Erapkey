using System.Runtime.InteropServices;

return RegistrationProbe.Run();

internal static partial class RegistrationProbe
{
    private const int AppModelErrorNoPackage = 15700;
    private const int ErrorInsufficientBuffer = 122;
    private const int NoPackageHResult = unchecked((int)0x80073D54);

    internal static unsafe int Run()
    {
        Console.WriteLine($"Windows build: {Environment.OSVersion.Version} ({RuntimeInformation.ProcessArchitecture})");
        uint length = 0;
        var identity = GetCurrentPackageFullName(ref length, null);
        if (identity == ErrorInsufficientBuffer)
        {
            var buffer = new char[length];
            fixed (char* name = buffer)
            {
                identity = GetCurrentPackageFullName(ref length, name);
                if (identity == 0)
                    Console.WriteLine($"Package identity: {new string(name)}");
            }
        }
        else if (identity == AppModelErrorNoPackage)
            Console.WriteLine("Package identity: none");

        if (identity != AppModelErrorNoPackage)
        {
            Console.Error.WriteLine($"Unpackaged run required (GetCurrentPackageFullName: {identity}).");
            return 1;
        }

        var clsid = Guid.NewGuid();
        Console.WriteLine($"Probe CLSID: {clsid:B}");
        var info = GetAuthenticatorInfo(Guid.NewGuid());
        nint response = 0;
        var added = false;
        try
        {
            fixed (byte* encodedInfo = info)
            fixed (char* name = "Erapkey registration probe")
            fixed (char* rpId = "erapkey.com")
            {
                var options = new AddOptions
                {
                    Name = name,
                    Clsid = &clsid,
                    PluginRpId = rpId,
                    AuthenticatorInfoLength = (uint)info.Length,
                    AuthenticatorInfo = encodedInfo
                };
                var hr = AddAuthenticator(&options, out response);
                Console.WriteLine($"WebAuthNPluginAddAuthenticator: 0x{hr:X8}");
                if (hr < 0)
                    return hr == NoPackageHResult && identity == AppModelErrorNoPackage ? 2 : 1;

                added = true;
            }

            var cleanup = RemoveAuthenticator(&clsid);
            Console.WriteLine($"WebAuthNPluginRemoveAuthenticator: 0x{cleanup:X8}");
            return cleanup < 0 ? 1 : 0;
        }
        catch (EntryPointNotFoundException ex)
        {
            Console.Error.WriteLine(ex.Message);
            if (added)
                Console.Error.WriteLine("The temporary authenticator may still be registered.");
            return 1;
        }
        finally
        {
            if (response != 0)
                FreeAddAuthenticatorResponse(response);
        }
    }

    private static byte[] GetAuthenticatorInfo(Guid aaguid)
    {
        // CTAP2 getInfo: versions, 16-byte AAGUID, rk/up/uv, internal transport, ES256.
        return Convert.FromHexString("A50182684649444F5F325F30684649444F5F325F310350" +
            Convert.ToHexString(aaguid.ToByteArray(bigEndian: true)) +
            "04A362726BF5627570F5627576F5098168696E7465726E616C0A81A263616C672664747970656A7075626C69632D6B6579");
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct AddOptions
    {
        internal char* Name;
        internal Guid* Clsid;
        internal char* PluginRpId;
        internal char* LightThemeLogoSvg;
        internal char* DarkThemeLogoSvg;
        internal uint AuthenticatorInfoLength;
        internal byte* AuthenticatorInfo;
        internal uint SupportedRpIdCount;
        internal char** SupportedRpIds;
    }

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GetCurrentPackageFullName(ref uint length, char* packageFullName);

    [LibraryImport("webauthn.dll", EntryPoint = "WebAuthNPluginAddAuthenticator")]
    private static unsafe partial int AddAuthenticator(AddOptions* options, out nint response);

    [LibraryImport("webauthn.dll", EntryPoint = "WebAuthNPluginFreeAddAuthenticatorResponse")]
    private static partial void FreeAddAuthenticatorResponse(nint response);

    [LibraryImport("webauthn.dll", EntryPoint = "WebAuthNPluginRemoveAuthenticator")]
    private static unsafe partial int RemoveAuthenticator(Guid* clsid);
}
