using System.ComponentModel;
using CommunityBridge.Core;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CommunityBridge.Server.Tools;

[McpServerToolType]
public sealed class LookupTools
{
    [McpServerTool(Name = "get_current_staff", ReadOnly = true, UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<StaffView>))]
    [Description("Shows which staff member this server acts as, with their role and nonprofit. Any role.")]
    public static CallToolResult GetCurrentStaff(AssistanceService service, ILogger<LookupTools> logger)
        => ToolRunner.Run("get_current_staff", logger, service.GetCurrentStaff);

    [McpServerTool(Name = "list_participants", ReadOnly = true, UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<IReadOnlyList<ParticipantView>>))]
    [Description("Lists participants of the caller's nonprofit, with the ids needed to create requests. Any role.")]
    public static CallToolResult ListParticipants(AssistanceService service, ILogger<LookupTools> logger)
        => ToolRunner.Run("list_participants", logger, service.ListParticipants);

    [McpServerTool(Name = "list_funds", ReadOnly = true, UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<IReadOnlyList<FundSummary>>))]
    [Description("Lists the caller's nonprofit funds with allocation, committed, paid and available USD amounts. Any role.")]
    public static CallToolResult ListFunds(AssistanceService service, ILogger<LookupTools> logger)
        => ToolRunner.Run("list_funds", logger, () => service.GetFundingSummaries());

    [McpServerTool(Name = "get_funding_summary", ReadOnly = true, UseStructuredContent = true,
                   OutputSchemaType = typeof(ToolResponse<IReadOnlyList<FundSummary>>))]
    [Description("Funding summary (allocation, committed, paid, available) for one fund, or all funds when fundId " +
                 "is omitted. Available = allocation - committed - paid. Any role.")]
    public static CallToolResult GetFundingSummary(
        AssistanceService service,
        ILogger<LookupTools> logger,
        [Description("Optional fund id, e.g. f-cb-housing. Omit for all funds.")] string? fundId = null)
        => ToolRunner.Run("get_funding_summary", logger, () => service.GetFundingSummaries(fundId));
}
