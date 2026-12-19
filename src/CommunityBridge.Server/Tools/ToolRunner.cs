using System.Text.Json;
using CommunityBridge.Core;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace CommunityBridge.Server.Tools;

public sealed record ToolError(string Code, string Message);

/// <summary>The same envelope for every tool: either data or an error with a code.</summary>
public sealed record ToolResponse<T>(bool Ok, T? Data, ToolError? Error);

internal static class ToolRunner
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static CallToolResult Run<T>(string toolName, ILogger logger, Func<T> action)
    {
        ToolResponse<T> response;
        try
        {
            response = new ToolResponse<T>(true, action(), null);
            logger.LogInformation("{Tool} succeeded", toolName);
        }
        catch (AppException ex)
        {
            // Expected business failure: safe message and a machine-readable code.
            response = new ToolResponse<T>(false, default, new ToolError(ex.Code, ex.Message));
            logger.LogWarning("{Tool} failed with {Code}: {Message}", toolName, ex.Code, ex.Message);
        }
        catch (Exception ex)
        {
            // Unexpected failure: full details go to stderr only, never to the client.
            logger.LogError(ex, "{Tool} failed unexpectedly", toolName);
            response = new ToolResponse<T>(false, default,
                new ToolError(ErrorCodes.Internal, "An unexpected error occurred. See the server logs."));
        }

        return ToResult(response);
    }

    /// <summary>For inputs the SDK could not read, such as a missing field or a number instead of text.</summary>
    public static CallToolResult InvalidInput(string toolName) =>
        ToResult(new ToolResponse<object>(false, null, new ToolError(ErrorCodes.Validation,
            $"The inputs for {toolName} are missing or have the wrong type. Check the tool's input schema.")));

    private static CallToolResult ToResult<T>(ToolResponse<T> response)
    {
        var json = JsonSerializer.SerializeToElement(response, Json);
        return new CallToolResult
        {
            Content = [new TextContentBlock { Text = json.GetRawText() }],
            StructuredContent = json,
            IsError = !response.Ok,
        };
    }
}
