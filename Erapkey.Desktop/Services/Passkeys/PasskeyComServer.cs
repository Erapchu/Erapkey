using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using System.Threading.Tasks;

namespace Erapkey.Desktop.Services.Passkeys;

[StructLayout(LayoutKind.Sequential)]
internal struct PluginRequest
{
    internal nint Window;
    internal Guid TransactionId;
    internal uint SignatureLength;
    internal nint Signature;
    internal uint Type;
    internal uint EncodedLength;
    internal nint Encoded;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PluginResponse
{
    internal uint EncodedLength;
    internal nint Encoded;
}

[StructLayout(LayoutKind.Sequential)]
internal struct PluginCancelRequest
{
    internal Guid TransactionId;
    internal uint SignatureLength;
    internal nint Signature;
}

[GeneratedComInterface]
[Guid("d26bcf6f-b54c-43ff-9f06-d5bf148625f7")]
internal partial interface IPluginAuthenticator
{
    [PreserveSig] int MakeCredential(in PluginRequest request, out PluginResponse response);
    [PreserveSig] int GetAssertion(in PluginRequest request, out PluginResponse response);
    [PreserveSig] int CancelOperation(in PluginCancelRequest request);
    [PreserveSig] int GetLockStatus(out int status);
}

[GeneratedComInterface]
[Guid("00000001-0000-0000-C000-000000000046")]
internal partial interface IClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, in Guid iid, out nint instance);
    [PreserveSig] int LockServer(int locked);
}

[GeneratedComClass]
internal sealed partial class PasskeyClassFactory(PasskeyProvider provider) : IClassFactory
{
    internal static readonly StrategyBasedComWrappers Wrappers = new();

    public int CreateInstance(nint outer, in Guid iid, out nint instance)
    {
        instance = 0;
        if (outer != 0)
            return unchecked((int)0x80040110); // CLASS_E_NOAGGREGATION

        var unknown = Wrappers.GetOrCreateComInterfaceForObject(new PasskeyComObject(provider), CreateComInterfaceFlags.None);
        try { return Marshal.QueryInterface(unknown, in iid, out instance); }
        finally { Marshal.Release(unknown); }
    }

    public int LockServer(int locked) => 0;
}

[GeneratedComClass]
internal sealed partial class PasskeyComObject(PasskeyProvider provider) : IPluginAuthenticator
{
    public int MakeCredential(in PluginRequest request, out PluginResponse response) =>
        Perform(request, create: true, out response);

    public int GetAssertion(in PluginRequest request, out PluginResponse response) =>
        Perform(request, create: false, out response);

    private int Perform(in PluginRequest request, bool create, out PluginResponse response)
    {
        var result = provider.Perform(request, create, out response);
        // The Windows COM proxy marshals the [ref] buffer even when the HRESULT reports failure.
        if (result < 0)
            response.Encoded = Marshal.AllocCoTaskMem(1);
        return result;
    }

    public int CancelOperation(in PluginCancelRequest request) => provider.Cancel(request);

    public int GetLockStatus(out int status)
    {
        status = provider.IsUnlocked ? 1 : 0;
        return 0;
    }
}

/// <summary>The class factory lives in the MTA so prompts can await work on the WPF dispatcher.</summary>
internal sealed class PasskeyComServer
{
    private readonly TaskCompletionSource _stop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal PasskeyComServer(PasskeyProvider provider)
    {
        var thread = new Thread(() => Run(provider)) { Name = "Erapkey Passkey COM", IsBackground = true };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    internal Task Started => _started.Task;

    private void Run(PasskeyProvider provider)
    {
        var initialized = false;
        uint cookie = 0;
        nint factory = 0;
        try
        {
            WindowsPasskeyApi.Check(CoInitializeEx(0, 0));
            initialized = true;
            factory = PasskeyClassFactory.Wrappers.GetOrCreateComInterfaceForObject(
                new PasskeyClassFactory(provider), CreateComInterfaceFlags.None);
            WindowsPasskeyApi.Check(CoRegisterClassObject(in WindowsPasskeyApi.ClassId, factory, 4, 1, out cookie));
            _started.SetResult();
            _stop.Task.GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            _started.TrySetException(error);
        }
        finally
        {
            if (cookie != 0)
                CoRevokeClassObject(cookie);
            if (factory != 0)
                Marshal.Release(factory);
            if (initialized)
                CoUninitialize();
            _stopped.SetResult();
        }
    }

    internal Task StopAsync()
    {
        _stop.TrySetResult();
        return _stopped.Task;
    }

    [DllImport("ole32.dll", ExactSpelling = true)] private static extern int CoInitializeEx(nint reserved, uint flags);
    [DllImport("ole32.dll", ExactSpelling = true)] private static extern void CoUninitialize();
    [DllImport("ole32.dll", ExactSpelling = true)] private static extern int CoRegisterClassObject(
        in Guid clsid, nint factory, uint context, uint flags, out uint cookie);
    [DllImport("ole32.dll", ExactSpelling = true)] private static extern int CoRevokeClassObject(uint cookie);
}
