using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.FeatureManagement.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Umea.se.EstateService.API.Extensions;
using Umea.se.EstateService.API.Requests;
using Umea.se.EstateService.API.Responses;
using Umea.se.EstateService.Logic.Handlers.WorkOrder;
using Umea.se.EstateService.Shared.Infrastructure;
using Umea.se.EstateService.Shared.Models;
using Umea.se.Toolkit.UserFromToken;

namespace Umea.se.EstateService.API.Controllers;

[ApiController]
[Produces("application/json")]
[Route(ApiRoutes.WorkOrders)]
[Authorize]
[FeatureGate("ErrorReport")]
public class WorkOrderController(IWorkOrderHandler workOrderHandler, UserToken userToken, ApplicationConfig appConfig) : ControllerBase
{
    [HttpPost]
    [SwaggerOperation(Summary = "Submit workOrder", Description = "Submit a new workOrder report for a building.")]
    [SwaggerResponse(StatusCodes.Status201Created, "WorkOrder created.", typeof(WorkOrderSubmissionModel))]
    [SwaggerResponse(StatusCodes.Status400BadRequest, "Validation error.")]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<WorkOrderSubmissionModel>> CreateWorkOrderAsync(
        [FromForm] CreateWorkOrderFormRequest form,
        CancellationToken cancellationToken)
    {
        CreateWorkOrderRequest request = new()
        {
            BuildingId = form.BuildingId is > 0 ? form.BuildingId : null,
            WorkOrderType = form.WorkOrderType,
            Location = form.Location,
            RoomId = form.RoomId is > 0 ? form.RoomId : null,
            CategoryId = form.CategoryId is > 0 ? form.CategoryId : null,
            Description = form.Description,
            NotifierEmail = form.NotifierEmail,
            NotifierName = form.NotifierName,
            NotifierPhone = form.NotifierPhone,
            Files = form.Files?.Select(f => new WorkOrderFileUpload
            {
                FileName = f.FileName,
                ContentType = f.ContentType,
                FileSize = f.Length,
                Stream = f.OpenReadStream()
            }).ToList()
        };

        string email = userToken.GetRequiredEmail();

        WorkOrderSubmissionModel result = await workOrderHandler.SubmitWorkOrderAsync(request, email, userToken.Groups, cancellationToken);

        return CreatedAtAction("GetWorkOrder", new { id = result.Id }, result);
    }

    [HttpGet]
    [SwaggerOperation(Summary = "List work orders", Description = "List the current user's work order submissions.")]
    [SwaggerResponse(StatusCodes.Status200OK, "List of work orders.", typeof(IReadOnlyList<WorkOrderListItemModel>))]
    public async Task<ActionResult<IReadOnlyList<WorkOrderListItemModel>>> GetWorkOrdersAsync(CancellationToken cancellationToken)
    {
        string email = userToken.GetRequiredEmail();

        return Ok(await workOrderHandler.GetWorkOrdersAsync(email, cancellationToken));
    }

    /// <summary>Open fault reports on a building that the analyzer judged safe to show to anyone.</summary>
    /// <example><code>GET /api/v1.0/workorders/buildings/1933</code></example>
    [HttpGet("buildings/{buildingId:int}")]
    [FeatureGate("BuildingWorkOrders")]
    [SwaggerOperation(Summary = "List public work orders on a building", Description = "Open fault reports on the building that may be shown to anyone, with a neutral title only.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Public work orders on the building.", typeof(IReadOnlyList<BuildingWorkOrderModel>))]
    public async Task<ActionResult<IReadOnlyList<BuildingWorkOrderModel>>> GetBuildingWorkOrdersAsync(int buildingId, CancellationToken cancellationToken)
    {
        return Ok(await workOrderHandler.GetBuildingWorkOrdersAsync(buildingId, cancellationToken: cancellationToken));
    }

    /// <summary>Refreshes the due statuses of the building's public fault reports, then lists them.</summary>
    /// <example><code>POST /api/v1.0/workorders/buildings/1933/sync</code></example>
    [HttpPost("buildings/{buildingId:int}/sync")]
    [FeatureGate("BuildingWorkOrders")]
    [SwaggerOperation(Summary = "Refresh and list public work orders on a building", Description = "Reads due statuses from Pythagoras, subject to the refresh cooldown, and returns the open public fault reports. A slow or failed read returns the saved statuses.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Public work orders on the building.", typeof(IReadOnlyList<BuildingWorkOrderModel>))]
    public async Task<ActionResult<IReadOnlyList<BuildingWorkOrderModel>>> SyncBuildingWorkOrdersAsync(int buildingId, CancellationToken cancellationToken)
    {
        return Ok(await workOrderHandler.GetBuildingWorkOrdersAsync(buildingId, refresh: true, cancellationToken));
    }

    /// <summary>Refreshes the user's due work orders and returns the list with an outcome.</summary>
    /// <example><code>POST /api/v1.0/workorders/sync</code></example>
    [HttpPost("sync")]
    [SwaggerOperation(Summary = "Refresh work order statuses", Description = "Returns saved orders and a refresh outcome after checking Pythagoras.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Refresh result, including failed or not-due refreshes.", typeof(WorkOrderRefreshModel))]
    public async Task<ActionResult<WorkOrderRefreshModel>> SyncWorkOrdersAsync(CancellationToken cancellationToken)
    {
        return Ok(await workOrderHandler.SyncWorkOrdersAsync(userToken.GetRequiredEmail(), cancellationToken));
    }

    /// <summary>Refreshes one work order under the same rules as the list refresh.</summary>
    [HttpPost("{id:guid}/sync")]
    [SwaggerOperation(Summary = "Sync workOrder", Description = "Refresh the status of a submitted work order from Pythagoras, subject to the refresh cooldown.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Work order details with the refresh outcome.", typeof(WorkOrderDetailModel))]
    [SwaggerResponse(StatusCodes.Status404NotFound, "WorkOrder not found.")]
    public async Task<ActionResult<WorkOrderDetailModel>> SyncWorkOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        string email = userToken.GetRequiredEmail();

        return Ok(await workOrderHandler.SyncWorkOrderAsync(id, email, cancellationToken));
    }

    [HttpPost("{id:guid}/retry")]
    [SwaggerOperation(Summary = "Retry workOrder", Description = "Retry a permanently failed work order by resetting it to pending.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Work order queued for retry.", typeof(WorkOrderDetailModel))]
    [SwaggerResponse(StatusCodes.Status404NotFound, "WorkOrder not found.")]
    [SwaggerResponse(StatusCodes.Status409Conflict, "WorkOrder is not in a permanently failed state.")]
    public async Task<ActionResult<WorkOrderDetailModel>> RetryWorkOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        string email = userToken.GetRequiredEmail();

        return Ok(await workOrderHandler.RetryWorkOrderAsync(id, email, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [SwaggerOperation(Summary = "Get workOrder", Description = "Get a single workOrder submission with full details.")]
    [SwaggerResponse(StatusCodes.Status200OK, "WorkOrder details.", typeof(WorkOrderDetailModel))]
    [SwaggerResponse(StatusCodes.Status404NotFound, "WorkOrder not found.")]
    public async Task<ActionResult<WorkOrderDetailModel>> GetWorkOrderAsync(Guid id, CancellationToken cancellationToken)
    {
        string email = userToken.GetRequiredEmail();

        return Ok(await workOrderHandler.GetWorkOrderAsync(id, email, cancellationToken));
    }

    [HttpGet("defaults")]
    [SwaggerOperation(Summary = "Get work order form defaults", Description = "Returns prefill values for the current user, e.g. the phone number from their most recent submission.")]
    [SwaggerResponse(StatusCodes.Status200OK, "Form prefill defaults.", typeof(WorkOrderDefaultsResponse))]
    public async Task<ActionResult<WorkOrderDefaultsResponse>> GetDefaultsAsync(CancellationToken cancellationToken)
    {
        string email = userToken.GetRequiredEmail();

        string? notifierPhone = await workOrderHandler.GetLatestNotifierPhoneAsync(email, cancellationToken);

        return Ok(new WorkOrderDefaultsResponse { NotifierPhone = notifierPhone });
    }

    [HttpGet("categories")]
    [SwaggerOperation(Summary = "List work order categories", Description = "List the selectable leaf categories for a work order type, for types where the user picks the category (e.g. SpaceRequirement).")]
    [SwaggerResponse(StatusCodes.Status200OK, "Selectable categories.", typeof(IReadOnlyList<WorkOrderCategoryOption>))]
    public ActionResult<IReadOnlyList<WorkOrderCategoryOption>> GetCategories([FromQuery] WorkOrderType workOrderType)
    {
        return Ok(workOrderHandler.GetCategoriesForType(workOrderType, userToken.Groups));
    }

    [HttpGet("config")]
    [AllowAnonymous]
    [SwaggerOperation(Summary = "Get work order config", Description = "Returns file upload validation rules for the client.")]
    [SwaggerResponse(StatusCodes.Status200OK, "File upload configuration.", typeof(WorkOrderConfigResponse))]
    public ActionResult<WorkOrderConfigResponse> GetConfig()
    {
        Shared.Infrastructure.ConfigurationModels.WorkOrderFileValidationConfig fileValidation = appConfig.WorkOrderProcessing.FileValidation;

        return Ok(new WorkOrderConfigResponse
        {
            MaxFileCount = fileValidation.MaxFileCount,
            MaxFileSizeBytes = fileValidation.MaxFileSizeBytes,
            AllowedContentTypes = fileValidation.AllowedContentTypes
        });
    }
}
