using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Erapkey.NativeBridge.Tests;

/// <summary>
/// The data folder is process-wide (Constants), so every bridge test is in this collection: they share one folder and
/// run one at a time, each on an emptied folder.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BridgeCollection
{
    public const string Name = "bridge";
}

/// <summary>A bridge session on a fresh data folder, driven through the same JSON the Swift app sends.</summary>
internal sealed class BridgeHarness : IDisposable
{
    public const string Password = "correct horse battery staple";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "ErapkeyBridgeTests", Environment.ProcessId.ToString());
    private static readonly string DeviceKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public BridgeHarness(bool clean = true)
    {
        if (clean && Directory.Exists(Root))
            Directory.Delete(Root, recursive: true);
        Directory.CreateDirectory(Root);
        Session = BridgeSession.Create(ConfigJson);
        Session.SetEventSink(json => Events.Add(JsonNode.Parse(json)!));
    }

    public static string DataDirectory => Root;

    public static string ConfigJson => new JsonObject
    {
        ["dataDirectory"] = Root,
        ["deviceKey"] = DeviceKey,
        ["culture"] = "en",
        ["yandex"] = new JsonObject { ["clientId"] = "yandex-client", ["redirectUri"] = "erapkey://oauth/yandex", ["deviceId"] = "test-device" },
        ["google"] = new JsonObject { ["clientId"] = "google-client", ["redirectUri"] = "com.googleusercontent.apps.1:/oauth2redirect" },
    }.ToJsonString();

    public BridgeSession Session { get; }

    public List<JsonNode> Events { get; } = [];

    /// <summary>Sends a command and returns the raw response envelope.</summary>
    public JsonNode Send(string cmd, object? args = null)
    {
        var request = new JsonObject { ["cmd"] = cmd };
        if (args is not null)
            request["args"] = JsonSerializer.SerializeToNode(args, args.GetType(), TestJson.Options);
        return JsonNode.Parse(Session.Call(request.ToJsonString()))!;
    }

    /// <summary>Sends a command that must succeed and returns its result.</summary>
    public JsonNode? Ok(string cmd, object? args = null)
    {
        var response = Send(cmd, args);
        Assert.True(response["ok"]!.GetValue<bool>(), $"{cmd} failed: {response.ToJsonString()}");
        return response["result"];
    }

    /// <summary>Sends a command that must fail and returns its error code.</summary>
    public string Error(string cmd, object? args = null)
    {
        var response = Send(cmd, args);
        Assert.False(response["ok"]!.GetValue<bool>(), $"{cmd} should have failed: {response.ToJsonString()}");
        return response["error"]!["code"]!.GetValue<string>();
    }

    public void CreateVault() => Ok("vault.create", new { password = Password });

    public void Dispose() => Session.Dispose();
}

internal static class TestJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
