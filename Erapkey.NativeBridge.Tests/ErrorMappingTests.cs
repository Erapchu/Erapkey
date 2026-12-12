using Erapkey.Core.Sessions;
using Xunit;

namespace Erapkey.NativeBridge.Tests;

/// <summary>Exceptions from Core become stable error codes; unexpected ones never leak their text to the app.</summary>
public class ErrorMappingTests
{
    public static TheoryData<Exception, string> Cases => new()
    {
        { new VaultLockedException(), "locked" },
        { new OperationCanceledException(), "cancelled" },
        { new TaskCanceledException(), "cancelled" },
        { new HttpRequestException("dns failed for disk.yandex.net"), "network" },
        { new System.Text.Json.JsonException("bad"), "invalid_request" },
        { new BridgeException("conflict", "changed elsewhere"), "conflict" },
        { new BridgeException("needs_cloud_password", "the cloud vault has another password"), "needs_cloud_password" },
        { new InvalidOperationException("secret path C:\\vault"), "internal" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void ExceptionsMapToCodes(Exception exception, string code)
    {
        Assert.Equal(code, BridgeSession.Map(exception).Code);
    }

    [Fact]
    public void InternalErrorsDoNotCarryTheExceptionText()
    {
        var (_, message) = BridgeSession.Map(new InvalidOperationException("secret path C:\\vault"));

        Assert.DoesNotContain("secret", message);
    }

    [Fact]
    public void NetworkErrorsDoNotCarryTheExceptionText()
    {
        var (_, message) = BridgeSession.Map(new HttpRequestException("token=abc"));

        Assert.DoesNotContain("token", message);
    }
}
