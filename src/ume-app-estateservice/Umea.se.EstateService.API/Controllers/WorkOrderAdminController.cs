using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Umea.se.EstateService.API.Responses;
using Umea.se.EstateService.Logic.Handlers.WorkOrder;
using Umea.se.EstateService.Shared.Models;
using Umea.se.Toolkit.Auth;

namespace Umea.se.EstateService.API.Controllers;

/// <summary>
/// Service-to-service endpoints for monitoring and remediating permanently failed work orders,
/// consumed by the status dashboard. Protected by an API key (no user context), unlike the
/// user-scoped <see cref="WorkOrderController"/>.
/// </summary>
[ApiController]
[Produces("application/json")]
[Route(ApiRoutes.WorkOrders)]
[AuthorizeApiKey]
public class WorkOrderAdminController(IWorkOrderHandler workOrderHandler, WorkOrderProcessor workOrderProcessor) : ControllerBase
{
    [HttpGet("failed/count")]
    [SwaggerOperation(Summary = "Count failed work orders", Description = "Number of permanently failed work orders awaiting admin remediation.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Failed work order count.", typeof(FailedWorkOrdersCountResponse))]
    public async Task<ActionResult<FailedWorkOrdersCountResponse>> GetFailedWorkOrdersCountAsync(CancellationToken cancellationToken)
    {
        int count = await workOrderHandler.GetFailedCountAsync(cancellationToken);

        return Ok(new FailedWorkOrdersCountResponse { Count = count });
    }

    [HttpGet("failed")]
    [SwaggerOperation(Summary = "List failed work orders", Description = "List permanently failed work orders with their error details for admin remediation.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Failed work orders.", typeof(IReadOnlyList<FailedWorkOrderModel>))]
    public async Task<ActionResult<IReadOnlyList<FailedWorkOrderModel>>> GetFailedWorkOrdersAsync(CancellationToken cancellationToken)
    {
        return Ok(await workOrderHandler.GetFailedWorkOrdersAsync(cancellationToken));
    }

    [HttpPost("failed/{id:guid}/retry")]
    [SwaggerOperation(Summary = "Retry failed work order", Description = "Re-queue a permanently failed work order for submission to Pythagoras.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Work order queued for retry.", typeof(FailedWorkOrderModel))]
    [SwaggerResponse(StatusCodes.Status404NotFound, "WorkOrder not found.")]
    [SwaggerResponse(StatusCodes.Status409Conflict, "WorkOrder is not in a permanently failed state.")]
    public async Task<ActionResult<FailedWorkOrderModel>> RetryFailedWorkOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        return Ok(await workOrderHandler.AdminRetryWorkOrderAsync(id, cancellationToken));
    }

    [HttpPost("failed/{id:guid}/dismiss")]
    [SwaggerOperation(Summary = "Dismiss failed work order", Description = "Mark a permanently failed work order as manually resolved; it will not be sent to Pythagoras.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Work order dismissed.", typeof(FailedWorkOrderModel))]
    [SwaggerResponse(StatusCodes.Status404NotFound, "WorkOrder not found.")]
    [SwaggerResponse(StatusCodes.Status409Conflict, "WorkOrder is not in a permanently failed state.")]
    public async Task<ActionResult<FailedWorkOrderModel>> DismissFailedWorkOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        return Ok(await workOrderHandler.AdminDismissWorkOrderAsync(id, cancellationToken));
    }

    /// <summary>Runs one backfill pass; call again while Remaining drops.</summary>
    /// <example><code>POST /api/v1.0/workorders/analysis/backfill?limit=50</code></example>
    [HttpPost("analysis/backfill")]
    [SwaggerOperation(Summary = "Backfill work order analysis", Description = "Generates the missing titles and visibility assessments of submitted work orders, newest first, up to the limit (1–200). Categories are not changed.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Backfill result.", typeof(WorkOrderAnalysisBackfillModel))]
    public async Task<ActionResult<WorkOrderAnalysisBackfillModel>> BackfillAnalysisAsync([FromQuery] int limit = 50, CancellationToken cancellationToken = default)
    {
        return Ok(await workOrderProcessor.BackfillAnalysisAsync(Math.Clamp(limit, 1, 200), cancellationToken));
    }

    /// <summary>Clears visibility assessments so the backfill redoes them, e.g. after a prompt change.</summary>
    /// <example><code>POST /api/v1.0/workorders/analysis/visibility/reset?days=7</code></example>
    [HttpPost("analysis/visibility/reset")]
    [SwaggerOperation(Summary = "Reset fault report visibility", Description = "Clears the visibility assessment of fault reports submitted in the last days (1 up to PublicMaxAgeDays, default 30). They are not listed on their building until the backfill has assessed them again.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Number of reset fault reports and the days used.", typeof(WorkOrderVisibilityResetModel))]
    public async Task<ActionResult<WorkOrderVisibilityResetModel>> ResetVisibilityAsync([FromQuery] int days = 30, CancellationToken cancellationToken = default)
    {
        return Ok(await workOrderProcessor.ResetVisibilityAsync(days, cancellationToken));
    }
}
