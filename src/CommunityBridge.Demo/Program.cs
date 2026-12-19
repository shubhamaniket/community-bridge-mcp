using System.Reflection;
using System.Text.Json;
using CommunityBridge.Core.Data;
using ModelContextProtocol.Client;

// Runs the full flow through MCP, starting one server process per staff member.
// No language model is involved: this script drives the MCP client directly.

var demoDb = Path.GetFullPath(Path.Combine("data", "demo.db"));
new Database(demoDb).Reset(); // its own file, so it never touches other data
Console.WriteLine("== Community Bridge MCP demo ==\n");

long requestId;

await using (var caseWorker = await Connect("cw-cb-1"))
{
    var tools = await caseWorker.ListToolsAsync();
    Step("CaseWorker", $"Discovered {tools.Count} tools: {string.Join(", ", tools.Select(t => t.Name))}");
    Step("CaseWorker", "Before: " + DescribeFund((await Succeeds(caseWorker, "get_funding_summary", FundArgs()))[0]));

    var rent = new Dictionary<string, object?>
    {
        ["participantId"] = "p-cb-001",
        ["fundId"] = "f-cb-housing",
        ["purpose"] = "Rent",
        ["amount"] = "300.00",
        ["notes"] = "December rent shortfall",
    };
    var request = (await Succeeds(caseWorker, "create_assistance_request", rent)).GetProperty("request");
    requestId = request.GetProperty("id").GetInt64();
    Step("CaseWorker", $"Created request {requestId}: {Text(request, "purpose")} ${Text(request, "amount")}, {Text(request, "status")}");

    Step("CaseWorker", "Same request again: " + await Fails(caseWorker, "create_assistance_request", rent, "DUPLICATE_REQUEST"));
    Step("CaseWorker", "Tries to approve it: " + await Fails(caseWorker, "approve_request", RequestArgs(), "FORBIDDEN"));
}

await using (var manager = await Connect("pm-cb-1"))
{
    var approved = await Succeeds(manager, "approve_request", RequestArgs());
    Step("ProgramManager", $"Approved request {requestId}: " + DescribeFund(approved.GetProperty("fund")));
}

await using (var finance = await Connect("fin-cb-1"))
{
    var paid = await Succeeds(finance, "record_payment", RequestArgs());
    Step("Finance", $"Recorded payment {Text(paid.GetProperty("payment"), "reference")}");
    Step("Finance", "Pays it again: " + await Fails(finance, "record_payment", RequestArgs(), "ALREADY_PAID"));
    Step("Finance", "After: " + DescribeFund((await Succeeds(finance, "get_funding_summary", FundArgs()))[0]));
}

Console.WriteLine("\nDemo complete.");
return;

Dictionary<string, object?> RequestArgs() => new() { ["requestId"] = requestId };

static Dictionary<string, object?> FundArgs() => new() { ["fundId"] = "f-cb-housing" };

async Task<McpClient> Connect(string staffId) =>
    await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
    {
        Name = "community-bridge",
        Command = "dotnet",
        Arguments = [ServerDll()],
        EnvironmentVariables = new Dictionary<string, string?> { ["CB_STAFF_ID"] = staffId, ["CB_DB_PATH"] = demoDb },
    }));

static async Task<JsonElement> Call(McpClient client, string tool, Dictionary<string, object?> args) =>
    (await client.CallToolAsync(tool, args)).StructuredContent
    ?? throw new InvalidOperationException($"{tool} returned no structured content.");

// The demo stops with an error if a step does not behave as expected.
static async Task<JsonElement> Succeeds(McpClient client, string tool, Dictionary<string, object?> args)
{
    var response = await Call(client, tool, args);
    return response.GetProperty("ok").GetBoolean()
        ? response.GetProperty("data")
        : throw new InvalidOperationException($"{tool} failed unexpectedly: {response}");
}

static async Task<string> Fails(McpClient client, string tool, Dictionary<string, object?> args, string expectedCode)
{
    var response = await Call(client, tool, args);
    return !response.GetProperty("ok").GetBoolean() && Text(response.GetProperty("error"), "code") == expectedCode
        ? $"refused with {expectedCode}"
        : throw new InvalidOperationException($"{tool} should have failed with {expectedCode}: {response}");
}

static string Text(JsonElement element, string name) => element.GetProperty(name).GetString() ?? "";

static string DescribeFund(JsonElement fund) =>
    $"committed {Text(fund, "committed")}, paid {Text(fund, "paid")}, available {Text(fund, "available")}";

static void Step(string role, string text) => Console.WriteLine($"[{role}] {text}");

static string ServerDll()
{
    var configuration = Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration ?? "Debug";
    var dll = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "CommunityBridge.Server",
                                            "bin", configuration, "net10.0", "CommunityBridge.Server.dll"));
    return File.Exists(dll) ? dll : throw new FileNotFoundException("Build the solution first (dotnet build).", dll);
}
