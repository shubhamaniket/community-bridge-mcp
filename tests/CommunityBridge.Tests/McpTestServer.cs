using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using ModelContextProtocol.Client;

namespace CommunityBridge.Tests;

/// <summary>Starts the real server process and talks to it over stdio, like an AI client would.</summary>
public static class McpTestServer
{
    public static async Task<McpClient> ConnectAsync(string? staffId, string dbPath) =>
        await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
        {
            Name = "community-bridge",
            Command = "dotnet",
            Arguments = [DllPath()],
            EnvironmentVariables = new Dictionary<string, string?> { ["CB_DB_PATH"] = dbPath, ["CB_STAFF_ID"] = staffId },
        }));

    /// <summary>Calls a tool and returns its JSON envelope: { ok, data, error }.</summary>
    public static async Task<JsonElement> CallAsync(McpClient client, string tool, Dictionary<string, object?>? args = null)
    {
        var result = await client.CallToolAsync(tool, args ?? []);
        Assert.That(result.StructuredContent, Is.Not.Null, $"{tool} returned no structured content");
        return result.StructuredContent!.Value;
    }

    /// <summary>Starts the server without an MCP client, to look at its raw output.</summary>
    public static Process StartRaw(string dbPath, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add(DllPath());
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["CB_DB_PATH"] = dbPath;
        start.Environment["CB_STAFF_ID"] = "cw-cb-1";
        return Process.Start(start)!;
    }

    /// <summary>Finds src/CommunityBridge.Server/bin/{Configuration}/net10.0/CommunityBridge.Server.dll.</summary>
    private static string DllPath()
    {
        var configuration = typeof(McpTestServer).Assembly
            .GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";

        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !folder.GetFiles("CommunityBridge.slnx").Any())
        {
            folder = folder.Parent;
        }

        Assert.That(folder, Is.Not.Null, "Could not find the repository root (CommunityBridge.slnx).");
        var dll = Path.Combine(folder!.FullName, "src", "CommunityBridge.Server", "bin", configuration,
                               "net10.0", "CommunityBridge.Server.dll");
        Assert.That(dll, Does.Exist, "Build the solution first (dotnet build).");
        return dll;
    }
}
