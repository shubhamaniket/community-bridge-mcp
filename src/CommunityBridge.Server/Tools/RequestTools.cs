using System.ComponentModel;
using CommunityBridge.Core;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CommunityBridge.Server.Tools;

[McpServerToolType]
public sealed class RequestTools
{
    [McpServerTool(Name = "create_assistance_request", UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<CreateRequestResult>))]
    [Description("Creates a Pending assistance request for an existing participant. Does NOT reserve money. " +
                 "Requests cannot be edited afterwards. Only one request per participant and purpose is allowed per " +
                 "UTC day, from any fund; another fails with DUPLICATE_REQUEST. Requires the CaseWorker role.")]
    public static CallToolResult CreateAssistanceRequest(
        AssistanceService service,
        ILogger<RequestTools> logger,
        [Description("Participant id, e.g. p-cb-001. Use list_participants to find ids.")] string participantId,
        [Description("Id of an active fund, e.g. f-cb-housing. Use list_funds to find ids.")] string fundId,
        [Description("One of: Rent, Utilities, Transportation, Other.")] string purpose,
        [Description("USD amount as a string with up to 2 decimals, e.g. \"300.00\". From 0.01 to 10000.00.")] string amount,
        [Description("Optional notes, at most 500 characters. Stored as plain text only.")] string? notes = null,
        [Description("Optional unique key, at most 100 characters. Repeating a call with the same key and details " +
                     "returns the original request instead of creating a duplicate.")] string? idempotencyKey = null)
        => ToolRunner.Run("create_assistance_request", logger, () => service.CreateRequest(
               new CreateRequestInput(participantId, fundId, purpose, amount, notes, idempotencyKey)));

    [McpServerTool(Name = "approve_request", UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<DecisionResult>))]
    [Description("Approves a Pending request and reserves its full amount against its fund. Fails with " +
                 "INSUFFICIENT_FUNDS if the fund cannot cover it, or VALIDATION_ERROR if the fund is inactive. " +
                 "Requires the ProgramManager role.")]
    public static CallToolResult ApproveRequest(
        AssistanceService service,
        ILogger<RequestTools> logger,
        [Description("Id of the request to approve.")] long requestId)
        => ToolRunner.Run("approve_request", logger, () => service.Approve(requestId));

    [McpServerTool(Name = "reject_request", UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<DecisionResult>))]
    [Description("Rejects a Pending request. Funding is not changed. Requires the ProgramManager role.")]
    public static CallToolResult RejectRequest(
        AssistanceService service,
        ILogger<RequestTools> logger,
        [Description("Id of the request to reject.")] long requestId,
        [Description("Reason for rejecting, at most 500 characters.")] string reason)
        => ToolRunner.Run("reject_request", logger, () => service.Reject(requestId, reason));

    [McpServerTool(Name = "record_payment", UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<PaymentResult>))]
    [Description("Records a simulated payment for the full amount of an Approved request. Moves the amount from " +
                 "committed to paid; available funding does not change. Succeeds only once per request. " +
                 "Requires the Finance role.")]
    public static CallToolResult RecordPayment(
        AssistanceService service,
        ILogger<RequestTools> logger,
        [Description("Id of the Approved request to pay.")] long requestId)
        => ToolRunner.Run("record_payment", logger, () => service.RecordPayment(requestId));

    [McpServerTool(Name = "get_request", ReadOnly = true, UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<RequestView>))]
    [Description("Gets one request of the caller's nonprofit by id. Any role.")]
    public static CallToolResult GetRequest(
        AssistanceService service,
        ILogger<RequestTools> logger,
        [Description("Id of the request.")] long requestId)
        => ToolRunner.Run("get_request", logger, () => service.GetRequest(requestId));

    [McpServerTool(Name = "list_requests", ReadOnly = true, UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<IReadOnlyList<RequestView>>))]
    [Description("Lists requests of the caller's nonprofit, optionally filtered by status and fund. Any role.")]
    public static CallToolResult ListRequests(
        AssistanceService service,
        ILogger<RequestTools> logger,
        [Description("Optional status: Pending, Approved, Rejected or Paid.")] string? status = null,
        [Description("Optional fund id. Use list_funds to find ids.")] string? fundId = null)
        => ToolRunner.Run("list_requests", logger, () => service.ListRequests(status, fundId));
}
