using Erapkey.Core.Helpers;
using System;
using System.IO;
using Xunit;

namespace Erapkey.Core.Tests;

public class DataDirectoryTests
{
    [Fact]
    public void DefaultIsComputedOnceOnFirstRead()
    {
        var calls = 0;
        var directory = new DataDirectory(() => { calls++; return @"C:\default"; });

        Assert.Equal(@"C:\default", directory.Path);
        Assert.Equal(@"C:\default", directory.Path);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ConfiguredFolderReplacesTheDefault()
    {
        var directory = new DataDirectory(() => throw new InvalidOperationException("default must not be computed"));
        var folder = Path.Combine(Path.GetTempPath(), "erapkey-host");

        directory.Configure(folder);

        Assert.Equal(Path.GetFullPath(folder), directory.Path);
    }

    [Fact]
    public void ConfigureAfterFirstReadThrows()
    {
        var directory = new DataDirectory(() => @"C:\default");
        _ = directory.Path;

        Assert.Throws<InvalidOperationException>(() => directory.Configure(@"C:\other"));
        Assert.Equal(@"C:\default", directory.Path);
    }

    [Fact]
    public void ConfigureTwiceThrows()
    {
        var directory = new DataDirectory(() => @"C:\default");
        directory.Configure(@"C:\first");

        Assert.Throws<InvalidOperationException>(() => directory.Configure(@"C:\second"));
        Assert.Equal(@"C:\first", directory.Path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void ConfigureRejectsEmptyPath(string path)
    {
        var directory = new DataDirectory(() => @"C:\default");

        Assert.Throws<ArgumentException>(() => directory.Configure(path));
    }
}
