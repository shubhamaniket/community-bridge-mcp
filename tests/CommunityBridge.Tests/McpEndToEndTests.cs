using System.Text.Json;

namespace CommunityBridge.Tests;

/// <summary>Runs the real server process over stdio, one process per fixture identity.</summary>
[TestFixture]
public class McpEndToEndTests : DatabaseTestBase
{
    private static readonly string[] ExpectedTools =
    [
        "get_current_staff", "list_participants", "list_funds", "get_funding_summary",
        "create_assistance_request", "approve_request", "reject_request", "record_payment",
        "get_request", "list_requests",
    ];

    [Test] // AC-15
    public async Task FullFlow_OverMcp()
    {
        long requestId;

        await using (var caseWorker = await McpTestServer.ConnectAsync("cw-cb-1", Db.Path))
        {
            var created = await McpTestServer.CallAsync(caseWorker, "create_assistance_request", new()
            {
                ["participantId"] = "p-cb-001",
                ["fundId"] = "f-cb-housing",
                ["purpose"] = "Rent",
                ["amount"] = "300.00",
            });
            Assert.That(created.GetProperty("ok").GetBoolean(), Is.True, created.ToString());
            requestId = created.GetProperty("data").GetProperty("request").GetProperty("id").GetInt64();
        }

        await using (var manager = await McpTestServer.ConnectAsync("pm-cb-1", Db.Path))
        {
            var approved = await McpTestServer.CallAsync(manager, "approve_request", new() { ["requestId"] = requestId });
            Assert.That(approved.GetProperty("ok").GetBoolean(), Is.True, approved.ToString());
        }

        await using (var finance = await McpTestServer.ConnectAsync("fin-cb-1", Db.Path))
        {
            var paid = await McpTestServer.CallAsync(finance, "record_payment", new() { ["requestId"] = requestId });
            Assert.That(paid.GetProperty("ok").GetBoolean(), Is.True, paid.ToString());

            var summary = await McpTestServer.CallAsync(finance, "get_funding_summary", new() { ["fundId"] = "f-cb-housing" });
            var fund = summary.GetProperty("data")[0];
            Assert.That(fund.GetProperty("committed").GetString(), Is.EqualTo("0.00"));
            Assert.That(fund.GetProperty("paid").GetString(), Is.EqualTo("300.00"));
            Assert.That(fund.GetProperty("available").GetString(), Is.EqualTo("9700.00"));
        }
    }

    [Test] // Spec section 7, FR-07, SEC-04
    public async Task Tools_AreDescribed_AndNeverAcceptAnIdentity()
    {
        await using var client = await McpTestServer.ConnectAsync("cw-cb-1", Db.Path);

        var tools = await client.ListToolsAsync();

        Assert.That(tools.Select(t => t.Name), Is.EquivalentTo(ExpectedTools));
        foreach (var tool in tools)
        {
            Assert.That(tool.Description, Is.Not.Empty, tool.Name);
            Assert.That(tool.ProtocolTool.OutputSchema, Is.Not.Null, tool.Name);

            var inputs = tool.JsonSchema.TryGetProperty("properties", out var properties)
                ? properties.EnumerateObject().Select(p => p.Name).ToList()
                : [];
            Assert.That(inputs, Has.None.Contains("role").IgnoreCase.And.None.Contains("staff").IgnoreCase
                                   .And.None.Contains("nonprofit").IgnoreCase.And.None.EqualTo("service")
                                   .And.None.EqualTo("logger"), tool.Name);
        }
    }

    [Test] // AC-10
    public async Task MissingIdentity_OverMcp_IsUnauthenticated()
    {
        await using var client = await McpTestServer.ConnectAsync(null, Db.Path);

        var result = await McpTestServer.CallAsync(client, "list_funds");

        Assert.That(result.GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(result.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("UNAUTHENTICATED"));
    }

    [Test] // AC-08, and MCP's own error flag
    public async Task WrongRole_OverMcp_IsForbidden()
    {
        await using var client = await McpTestServer.ConnectAsync("cw-cb-1", Db.Path);

        var raw = await client.CallToolAsync("approve_request", new Dictionary<string, object?> { ["requestId"] = 1 });

        Assert.That(raw.IsError, Is.True);
        Assert.That(raw.StructuredContent!.Value.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("FORBIDDEN"));
    }

    [Test] // Sections 5.3 and 7: inputs the SDK cannot read still get the normal envelope
    public async Task MissingOrWronglyTypedInput_OverMcp_IsAValidationError()
    {
        await using var client = await McpTestServer.ConnectAsync("cw-cb-1", Db.Path);
        var noAmount = new Dictionary<string, object?>
        {
            ["participantId"] = "p-cb-001", ["fundId"] = "f-cb-housing", ["purpose"] = "Rent",
        };
        var numericAmount = new Dictionary<string, object?>(noAmount) { ["amount"] = 300.0 };
        var textId = new Dictionary<string, object?> { ["requestId"] = "abc" };

        foreach (var (tool, args) in new[]
                 {
                     ("create_assistance_request", noAmount),
                     ("create_assistance_request", numericAmount),
                     ("get_request", textId),
                 })
        {
            var result = await McpTestServer.CallAsync(client, tool, args);
            Assert.That(result.GetProperty("error").GetProperty("code").GetString(), Is.EqualTo("VALIDATION_ERROR"));
        }

        Assert.That(ScalarSql("SELECT COUNT(*) FROM AssistanceRequests"), Is.Zero);
    }

    [Test] // Section 7: unexpected errors never leak details
    public async Task MissingDatabase_IsAnInternalError_WithoutDetails()
    {
        var missing = Db.Path + ".missing";
        await using var client = await McpTestServer.ConnectAsync("cw-cb-1", missing);

        var result = await McpTestServer.CallAsync(client, "list_funds");

        var error = result.GetProperty("error");
        Assert.That(error.GetProperty("code").GetString(), Is.EqualTo("INTERNAL_ERROR"));
        Assert.That(error.GetProperty("message").GetString(), Does.Not.Contain("SQLite").IgnoreCase);
        Assert.That(missing, Does.Not.Exist);   // the server did not create an empty database
    }

    [Test, CancelAfter(30_000)] // OPS-01
    public async Task Stdout_ContainsOnlyProtocolMessages(CancellationToken cancel)
    {
        using var server = McpTestServer.StartRaw(Db.Path);
        var errors = server.StandardError.ReadToEndAsync(cancel);
        await server.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""");
        var first = await server.StandardOutput.ReadLineAsync(cancel);
        await server.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        await server.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"list_funds","arguments":{}}}""");
        var second = await server.StandardOutput.ReadLineAsync(cancel);
        server.StandardInput.Close();   // the client has gone, so the server stops
        var rest = await server.StandardOutput.ReadToEndAsync(cancel);
        await server.WaitForExitAsync(cancel);

        foreach (var line in new[] { first!, second! }.Concat(rest.Split('\n', StringSplitOptions.RemoveEmptyEntries)))
        {
            using var message = JsonDocument.Parse(line);
            Assert.That(message.RootElement.GetProperty("jsonrpc").GetString(), Is.EqualTo("2.0"));
        }

        Assert.That(await errors, Does.Contain("list_funds succeeded"));   // the logs went to stderr
    }

    [Test, CancelAfter(30_000)] // OPS-02
    public async Task Reset_RestoresSeedData_AndNormalStartupKeepsData(CancellationToken cancel)
    {
        InsertRequest();

        await using (var client = await McpTestServer.ConnectAsync("cw-cb-1", Db.Path))
        {
            var kept = await McpTestServer.CallAsync(client, "list_requests");
            Assert.That(kept.GetProperty("data").GetArrayLength(), Is.EqualTo(1));
        }

        using var reset = McpTestServer.StartRaw(Db.Path, "--reset");
        await reset.WaitForExitAsync(cancel);

        Assert.That(reset.ExitCode, Is.Zero);
        Assert.That(await reset.StandardOutput.ReadToEndAsync(cancel), Is.Empty);
        Assert.That(ScalarSql("SELECT COUNT(*) FROM AssistanceRequests"), Is.Zero);
        Assert.That(ScalarSql("SELECT COUNT(*) FROM Funds"), Is.EqualTo(5));
    }
}
