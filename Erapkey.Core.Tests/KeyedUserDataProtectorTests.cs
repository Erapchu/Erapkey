using Erapkey.Core.Services;
using System;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Erapkey.Core.Tests;

public class KeyedUserDataProtectorTests
{
    private static byte[] NewKey() => RandomNumberGenerator.GetBytes(32);

    [Fact]
    public void RoundTrip()
    {
        using var protector = new KeyedUserDataProtector(NewKey());
        var plaintext = Encoding.UTF8.GetBytes("{\"access_token\":\"abc\"}");

        var protectedData = protector.Protect(plaintext);

        Assert.NotEqual(plaintext, protectedData[13..^16]);
        Assert.Equal(plaintext, protector.Unprotect(protectedData));
    }

    [Fact]
    public void EmptyPlaintextRoundTrips()
    {
        using var protector = new KeyedUserDataProtector(NewKey());

        Assert.Empty(protector.Unprotect(protector.Protect([])));
    }

    [Fact]
    public void EachProtectUsesANewNonce()
    {
        using var protector = new KeyedUserDataProtector(NewKey());
        var plaintext = Encoding.UTF8.GetBytes("same");

        Assert.NotEqual(protector.Protect(plaintext), protector.Protect(plaintext));
    }

    [Fact]
    public void WrongKeyThrowsCryptographicException()
    {
        using var writer = new KeyedUserDataProtector(NewKey());
        using var reader = new KeyedUserDataProtector(NewKey());
        var protectedData = writer.Protect(Encoding.UTF8.GetBytes("secret"));

        Assert.ThrowsAny<CryptographicException>(() => reader.Unprotect(protectedData));
    }

    [Theory]
    [InlineData(0)]   // version
    [InlineData(5)]   // nonce
    [InlineData(14)]  // ciphertext
    [InlineData(-1)]  // tag
    public void TamperedDataThrowsCryptographicException(int index)
    {
        using var protector = new KeyedUserDataProtector(NewKey());
        var protectedData = protector.Protect(Encoding.UTF8.GetBytes("secret value"));
        protectedData[index < 0 ? protectedData.Length + index : index] ^= 0x01;

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(protectedData));
    }

    [Fact]
    public void TruncatedDataThrowsCryptographicException()
    {
        using var protector = new KeyedUserDataProtector(NewKey());

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(new byte[10]));
    }

    [Fact]
    public void KeyMustBe32Bytes() =>
        Assert.Throws<ArgumentException>(() => new KeyedUserDataProtector(new byte[16]));

    [Fact]
    public void CallerMayZeroItsKeyAfterConstruction()
    {
        var key = NewKey();
        using var protector = new KeyedUserDataProtector(key);
        var protectedData = protector.Protect(Encoding.UTF8.GetBytes("secret"));

        CryptographicOperations.ZeroMemory(key);

        Assert.Equal("secret", Encoding.UTF8.GetString(protector.Unprotect(protectedData)));
    }
}
