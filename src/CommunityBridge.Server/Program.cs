using CommunityBridge.Core;
using CommunityBridge.Core.Data;
using CommunityBridge.Server.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;

var dbPath = Environment.GetEnvironmentVariable("CB_DB_PATH") ?? Path.Combine("data", "community-bridge.db");
var staffId = Environment.GetEnvironmentVariable("CB_STAFF_ID");

// Reset is a separate command, never part of normal startup.
if (args.Contains("--reset"))
{
    new Database(dbPath).Reset();
    Console.Error.WriteLine($"Database reset with seed data: {Path.GetFullPath(dbPath)}");
    return 0;
}

var builder = Host.CreateApplicationBuilder(args);

// stdout carries MCP protocol messages, so every log line must go to stderr.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);

builder.Services.AddSingleton(new Database(dbPath));
builder.Services.AddSingleton(sp => new AssistanceService(sp.GetRequiredService<Database>(), staffId));

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<LookupTools>()
    .WithTools<RequestTools>()
    .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (request, cancel) =>
    {
        try
        {
            return await next(request, cancel);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or McpException))
        {
            // ToolRunner handles every error inside a tool, so only unreadable inputs end up here.
            var tool = request.Params?.Name ?? "this tool";
            request.Services?.GetService<ILoggerFactory>()?.CreateLogger("Input")
                .LogWarning(ex, "{Tool} was called with unreadable inputs", tool);
            return ToolRunner.InvalidInput(tool);
        }
    }));

var app = builder.Build();

var startupLog = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
if (!app.Services.GetRequiredService<Database>().Exists)
{
    startupLog.LogError("No database at {Path}. Run the server once with --reset first.", Path.GetFullPath(dbPath));
}

if (string.IsNullOrWhiteSpace(staffId))
{
    startupLog.LogWarning("CB_STAFF_ID is not set. Every tool call will be rejected as UNAUTHENTICATED.");
}

await app.RunAsync();
return 0;
