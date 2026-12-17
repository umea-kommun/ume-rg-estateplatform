using Microsoft.Extensions.Logging;
using Umea.se.EstateService.ServiceAccess.Pythagoras.Api;
using Umea.se.EstateService.ServiceAccess.Pythagoras.Dto;
using Umea.se.EstateService.ServiceAccess.Pythagoras.Enums;
using Umea.se.EstateService.Shared.Data;
using Umea.se.EstateService.Shared.Data.Entities;
using Umea.se.EstateService.Shared.Data.Enums;
using Umea.se.EstateService.Shared.Infrastructure;
using Umea.se.EstateService.Shared.Infrastructure.ConfigurationModels;
using Umea.se.EstateService.Shared.Models;

namespace Umea.se.EstateService.Logic.Handlers.WorkOrder;

public class WorkOrderProcessor(
    IWorkOrderRepository workOrderRepository,
    IPythagorasClient pythagorasClient,
    IWorkOrderAnalyzer workOrderAnalyzer,
    IWorkOrderFileStorage fileStorage,
    ApplicationConfig appConfig,
    ILogger<WorkOrderProcessor> logger)
{
    private readonly WorkOrderConfiguration _config = appConfig.WorkOrderProcessing;

    /// <summary>Matches the Title and PublicTitle column lengths configured in EstateDbContext.</summary>
    private const int MaxTitleLength = 200;

    /// <summary>Matches the VisibilityReason column length configured in EstateDbContext.</summary>
    private const int MaxVisibilityReasonLength = 500;

    private const int FallbackTitleLength = 80;
    private const int MaxConsecutiveBackfillFailures = 3;
    private const string UnanalyzableReason = "Kunde inte bedömas av AI.";

    public async Task ProcessPendingAsync(CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<WorkOrderEntity> workOrders = await workOrderRepository
                .GetDueForProcessingAsync(DateTimeOffset.UtcNow, cancellationToken);

            if (workOrders.Count == 0)
            {
                return;
            }

            logger.LogInformation("Processing {Count} workOrders.", workOrders.Count);

            // Submit pending/failed/stale-processing orders individually
            foreach (WorkOrderEntity workOrder in workOrders)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                await SubmitWorkOrderAsync(workOrder, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error in workOrder processing loop.");
        }
    }

    private async Task SubmitWorkOrderAsync(WorkOrderEntity workOrder, CancellationToken cancellationToken)
    {
        try
        {
            if (!await TryClaimAsync(workOrder, cancellationToken))
            {
                return;
            }

            if (workOrder.PythagorasWorkOrderId is null)
            {
                await AnalyzeBestEffortAsync(workOrder, cancellationToken);
                await CreateInPythagorasAsync(workOrder, cancellationToken);
            }

            await UploadRemainingFilesAsync(workOrder, cancellationToken);
            await MarkSubmittedAsync(workOrder, cancellationToken);
            await CleanupFilesAsync(workOrder);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Reset status so the order is retried on next startup
            workOrder.SyncStatus = WorkOrderSyncStatus.Pending;
            workOrder.UpdatedAt = DateTimeOffset.UtcNow;
            await workOrderRepository.UpdateAsync(workOrder, CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to submit workOrder {WorkOrderUid}. Attempt {Attempt}.", workOrder.Uid, workOrder.RetryCount + 1);

            workOrder.RetryCount++;
            workOrder.ErrorMessage = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
            workOrder.UpdatedAt = DateTimeOffset.UtcNow;

            if (workOrder.RetryCount >= _config.MaxRetries)
            {
                workOrder.SyncStatus = WorkOrderSyncStatus.Failed;
                workOrder.NextSyncAt = null;
                logger.LogError("WorkOrder {WorkOrderUid} permanently failed after {MaxRetries} retries.", workOrder.Uid, _config.MaxRetries);
            }
            else
            {
                workOrder.SyncStatus = WorkOrderSyncStatus.Failed;
                double delaySeconds = _config.RetryBaseDelaySeconds * Math.Pow(2, workOrder.RetryCount - 1);
                workOrder.NextSyncAt = DateTimeOffset.UtcNow.AddSeconds(delaySeconds);
                logger.LogInformation("WorkOrder {WorkOrderUid} scheduled for retry at {NextSync}.", workOrder.Uid, workOrder.NextSyncAt);
            }

            await workOrderRepository.UpdateAsync(workOrder, cancellationToken);
        }
    }

    private async Task<bool> TryClaimAsync(WorkOrderEntity workOrder, CancellationToken ct)
    {
        DateTimeOffset processingTimeout = DateTimeOffset.UtcNow.AddMinutes(-_config.ProcessingTimeoutMinutes);
        if (!await workOrderRepository.TryClaimForProcessingAsync(workOrder.Id, processingTimeout, ct))
        {
            logger.LogDebug("Work order {WorkOrderUid} already claimed by another instance, skipping.", workOrder.Uid);
            return false;
        }
        workOrder.SyncStatus = WorkOrderSyncStatus.Processing;
        workOrder.UpdatedAt = DateTimeOffset.UtcNow;
        return true;
    }

    /// <summary>
    /// Asks the analyzer for a display title, a category and a visibility assessment. All are best
    /// effort: a failed or disabled analysis leaves the work order as it is and submission continues.
    /// </summary>
    private async Task AnalyzeBestEffortAsync(WorkOrderEntity workOrder, CancellationToken ct)
    {
        try
        {
            // Parts stored on an earlier attempt, or a category the user picked, are not asked for again.
            WorkOrderAnalysisResult result = await workOrderAnalyzer.AnalyzeAsync(
                workOrder.Description,
                workOrder.WorkOrderTypeId,
                includeTitle: workOrder.Title is null,
                includeCategories: workOrder.CategoryId is null,
                includeVisibility: workOrder.IsPublic is null,
                ct);

            bool changed = false;

            if (workOrder.Title is null && result.Title is not null)
            {
                workOrder.Title = Truncate(result.Title, MaxTitleLength);
                changed = true;
                logger.LogInformation("Work order {WorkOrderUid} title generated.", workOrder.Uid);
            }

            // A category the user picked themselves is never overwritten.
            if (workOrder.CategoryId is null && result.Categories.Count > 0)
            {
                WorkOrderCategorySuggestion top = result.Categories[0];
                double threshold = _config.CategoryClassifierMinimumConfidence;

                if (top.Confidence >= threshold)
                {
                    workOrder.CategoryId = top.CategoryId;
                    changed = true;
                    logger.LogInformation(
                        "Work order {WorkOrderUid} classified as category {CategoryId} ({CategoryName}) with confidence {Confidence:F2}.",
                        workOrder.Uid, top.CategoryId, top.CategoryName, top.Confidence);
                }
                else
                {
                    logger.LogInformation(
                        "Work order {WorkOrderUid} best category match {CategoryName} had confidence {Confidence:F2} below threshold {Threshold:F2}; will fall back to configured default if required.",
                        workOrder.Uid, top.CategoryName, top.Confidence, threshold);
                }
            }

            if (workOrder.IsPublic is null && result.IsPublic is not null)
            {
                workOrder.IsPublic = result.IsPublic;
                workOrder.PublicTitle = Truncate(result.PublicTitle, MaxTitleLength);
                workOrder.VisibilityReason = Truncate(result.VisibilityReason, MaxVisibilityReasonLength);
                changed = true;
                logger.LogInformation(
                    "Work order {WorkOrderUid} assessed as {Visibility}.",
                    workOrder.Uid, workOrder.IsPublic == true ? "public" : "hidden");
            }

            if (changed)
            {
                await workOrderRepository.UpdateAsync(workOrder, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Analysis failed for work order {WorkOrderUid}. Submitting without title, category or visibility.", workOrder.Uid);
        }
    }

    /// <summary>
    /// Clears the visibility assessment of fault reports submitted in the last <paramref name="days"/>,
    /// at most the listing window, so the next backfill assesses them with the current prompt.
    /// Until then they are not listed.
    /// </summary>
    public async Task<WorkOrderVisibilityResetModel> ResetVisibilityAsync(int days, CancellationToken ct)
    {
        int clampedDays = Math.Clamp(days, 1, _config.PublicMaxAgeDays);
        int reset = await workOrderRepository.ResetVisibilityAsync(
            (int)PythagorasWorkOrderType.ErrorReport, DateTimeOffset.UtcNow.AddDays(-clampedDays), ct);
        logger.LogInformation("Visibility reset for {Count} fault reports from the last {Days} days.", reset, clampedDays);
        return new WorkOrderVisibilityResetModel { Reset = reset, Days = clampedDays };
    }

    /// <summary>
    /// Fills in the title and visibility of submitted orders that missed the analysis, e.g. while
    /// the AI was unreachable. Categories are left alone since they were already sent to Pythagoras.
    /// An order whose analysis fails is skipped, and the pass stops after a few failures in a row,
    /// as the AI is then most likely unreachable. An order that failed while a later one succeeded, or
    /// that got no title, gets a fallback title and stays private, so it leaves the backlog.
    /// Only parts the analyzer currently produces count as missing, so a disabled part never
    /// keeps orders in the backlog.
    /// </summary>
    public async Task<WorkOrderAnalysisBackfillModel> BackfillAnalysisAsync(int limit, CancellationToken ct)
    {
        (bool titles, bool visibility) = workOrderAnalyzer.GetBackfillScope();
        int faultReportTypeId = (int)PythagorasWorkOrderType.ErrorReport;
        DateTimeOffset visibilityAfter = DateTimeOffset.UtcNow.AddDays(-_config.PublicMaxAgeDays);
        IReadOnlyList<WorkOrderEntity> orders = await workOrderRepository.GetMissingAnalysisAsync(
            titles, visibility, faultReportTypeId, visibilityAfter, limit, ct);

        int analyzed = 0;
        int titled = 0;
        int assessed = 0;
        int failedCount = 0;
        string? error = null;
        List<WorkOrderEntity> pendingFailures = [];
        List<WorkOrderEntity> unanalyzable = [];
        foreach (WorkOrderEntity order in orders)
        {
            WorkOrderAnalysisResult result;
            try
            {
                result = await workOrderAnalyzer.AnalyzeAsync(
                    order.Description,
                    order.WorkOrderTypeId,
                    includeTitle: order.Title is null,
                    includeCategories: false,
                    includeVisibility: order.IsPublic is null,
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Backfill analysis failed for work order {WorkOrderUid}.", order.Uid);
                error = ex.Message;
                failedCount++;
                pendingFailures.Add(order);
                if (pendingFailures.Count >= MaxConsecutiveBackfillFailures)
                {
                    logger.LogWarning("Stopping the analysis backfill after {Count} failures in a row.", pendingFailures.Count);
                    break;
                }
                continue;
            }

            // A success after failures means the AI is up, so those orders failed on their own content.
            unanalyzable.AddRange(pendingFailures);
            pendingFailures.Clear();
            analyzed++;
            string? title = titles && order.Title is null
                ? Truncate(result.Title, MaxTitleLength) ?? FallbackTitle(order.Description)
                : null;
            bool? isPublic = order.IsPublic is null ? result.IsPublic : null;
            await workOrderRepository.FillMissingAnalysisAsync(
                order.Id,
                title,
                isPublic,
                isPublic is null ? null : Truncate(result.PublicTitle, MaxTitleLength),
                isPublic is null ? null : Truncate(result.VisibilityReason, MaxVisibilityReasonLength),
                ct);

            titled += title is null ? 0 : 1;
            assessed += isPublic is null ? 0 : 1;
        }

        foreach (WorkOrderEntity order in unanalyzable)
        {
            bool assess = visibility && order.IsPublic is null && order.WorkOrderTypeId == faultReportTypeId;
            await workOrderRepository.FillMissingAnalysisAsync(
                order.Id,
                titles && order.Title is null ? FallbackTitle(order.Description) : null,
                assess ? false : null,
                null,
                assess ? UnanalyzableReason : null,
                ct);
        }

        int remaining = await workOrderRepository.CountMissingAnalysisAsync(
            titles, visibility, faultReportTypeId, visibilityAfter, ct);
        logger.LogInformation(
            "Analysis backfill: {Analyzed} analyzed, {Titled} titled, {Assessed} assessed, {Failed} failed, {Remaining} remaining.",
            analyzed, titled, assessed, failedCount, remaining);

        return new WorkOrderAnalysisBackfillModel
        {
            Analyzed = analyzed,
            Titled = titled,
            Assessed = assessed,
            Remaining = remaining,
            Error = error
        };
    }

    private static string? Truncate(string? value, int maxLength) =>
        value is not null && value.Length > maxLength ? value[..maxLength] : value;

    private static string FallbackTitle(string description)
    {
        string firstLine = description.Trim().Split('\n')[0].Trim();
        return firstLine.Length > FallbackTitleLength ? firstLine[..FallbackTitleLength].TrimEnd() + "…" : firstLine;
    }

    private async Task CreateInPythagorasAsync(WorkOrderEntity workOrder, CancellationToken ct)
    {
        PythagorasWorkOrderType type = (PythagorasWorkOrderType)workOrder.WorkOrderTypeId;

        // Start with the analyzer's persisted decision. If it's null and the type requires a
        // category, use the configured fallback for the *payload only* — deliberately not
        // writing it back to workOrder.CategoryId, so stored data stays a faithful record of
        // what the analyzer decided (or didn't).
        int? classifiedCategoryId = workOrder.CategoryId;
        int? payloadCategoryId = classifiedCategoryId;

        if (PythagorasWorkOrderCreateRequirements.RequiresCategory(type) && payloadCategoryId is null)
        {
            if (!_config.DefaultCategoryIdByType.TryGetValue(workOrder.WorkOrderTypeId, out int defaultCategory))
            {
                throw new InvalidOperationException(
                    $"Pythagoras requires a category for work order type {type} ({workOrder.WorkOrderTypeId}), but the analyzer produced no confident suggestion and no DefaultCategoryIdByType[{workOrder.WorkOrderTypeId}] is configured.");
            }
            payloadCategoryId = defaultCategory;
            logger.LogInformation(
                "Work order {WorkOrderUid} using configured fallback category {CategoryId} for type {Type} (analyzer gave no confident suggestion). Not persisted to workOrder.CategoryId.",
                workOrder.Uid, defaultCategory, type);
        }

        int? operatingGroupId = null;
        if (PythagorasWorkOrderCreateRequirements.RequiresOperatingGroup(type))
        {
            if (!_config.DefaultOperatingGroupIdByType.TryGetValue(workOrder.WorkOrderTypeId, out int defaultGroup))
            {
                throw new InvalidOperationException(
                    $"Pythagoras requires an operating group for work order type {type} ({workOrder.WorkOrderTypeId}), but no DefaultOperatingGroupIdByType[{workOrder.WorkOrderTypeId}] is configured.");
            }
            operatingGroupId = defaultGroup;
        }

        // Pythagoras deletes and recreates all floors and rooms when a drawing is re-imported, so our
        // daily snapshot can hold room ids that are gone. Building ids survive, so fall back to the building.
        bool roomMissing = workOrder.RoomId is int roomId && !await RoomExistsAsync(roomId, ct);
        if (roomMissing)
        {
            logger.LogWarning(
                "Room {RoomId} for workOrder {WorkOrderUid} no longer exists in Pythagoras. Falling back to building {BuildingId}.",
                workOrder.RoomId, workOrder.Uid, workOrder.BuildingId);
        }

        // Bind to the room (WORKSPACE) if present, else the building (BUILDING). SpaceRequirement
        // orders may have neither — Pythagoras accepts type-3 work orders with no bound object,
        // so we leave both unset and let category + description satisfy the mandatory fields.
        int? boundRoomId = roomMissing ? null : workOrder.RoomId;
        int? boundObjectId = boundRoomId ?? workOrder.BuildingId;
        WorkOrderBoundObjectType? boundObjectType = boundRoomId.HasValue
            ? WorkOrderBoundObjectType.WORKSPACE
            : workOrder.BuildingId.HasValue
                ? WorkOrderBoundObjectType.BUILDING
                : null;

        CreatePythagorasWorkOrderRequest createRequest = new()
        {
            Description = roomMissing
                ? $"{workOrder.Description}\n\nRum: {workOrder.RoomName ?? workOrder.RoomId.ToString()} (rummet finns inte längre i Pythagoras)"
                : workOrder.Description,
            BoundObjectType = boundObjectType,
            BoundObjectIds = boundObjectId.HasValue ? [boundObjectId.Value] : null,
            NotifierEmail = workOrder.NotifierEmail ?? workOrder.CreatedByEmail,
            NotifierName = workOrder.NotifierName,
            NotifierTelephone = workOrder.NotifierPhone,
            // When NotifierUsername resolves to a Pythagoras account, Pythagoras overwrites
            // NotifierName/Email from that account and discards ours. So to keep the real reporter's
            // email/name we leave it null, which stores them as a free-text notifier contact instead.
            NotifierUsername = null,
            CategoryId = payloadCategoryId,
            OperatingGroupId = operatingGroupId,
            // When we don't supply an operating group (e.g. ErrorReport), let Pythagoras
            // assign the driftgrupp via its own assignment rules, like Pythagoras Web does.
            UseAssignmentSuggestion = operatingGroupId is null ? true : null,
        };

        WorkOrderDto? created = await pythagorasClient.CreateWorkOrderAsync(
            type, PythagorasWorkOrderOrigin.PYTHAGORAS_WEB, createRequest, ct) ?? throw new InvalidOperationException("Pythagoras returned null when creating workOrder.");
        workOrder.PythagorasWorkOrderId = created.Id;
        workOrder.PythagorasWorkOrderName = created.Name;

        await workOrderRepository.UpdateAsync(workOrder, ct);
    }

    private async Task<bool> RoomExistsAsync(int roomId, CancellationToken ct)
    {
        IReadOnlyList<Workspace> rooms = await pythagorasClient.GetWorkspacesAsync(
            new PythagorasQuery<Workspace>().WithIds(roomId), ct);
        return rooms.Count > 0;
    }

    private async Task UploadRemainingFilesAsync(WorkOrderEntity workOrder, CancellationToken ct)
    {
        int workOrderId = workOrder.PythagorasWorkOrderId!.Value;

        int? parentId = await DiscoverWorkOrderFolderAsync(workOrderId, ct);
        int? actionTypeId = _config.DocumentActionTypeId;
        int? actionTypeStatusId = _config.DocumentActionTypeStatusId;

        // Pythagoras rejects duplicate names within a work order. Numbering over all files,
        // not just the remaining ones, keeps each name stable across retries.
        List<WorkOrderFileEntity> files = [.. workOrder.Files.OrderBy(f => f.Id)];
        for (int i = 0; i < files.Count; i++)
        {
            WorkOrderFileEntity file = files[i];
            if (file.Uploaded)
            {
                continue;
            }

            if (!await fileStorage.ExistsAsync(file.StoragePath, ct))
            {
                throw new FileNotFoundException($"Required file missing from storage: {file.StoragePath}");
            }

            string uploadFileName = $"{workOrderId}-{i + 1}{Path.GetExtension(file.FileName).ToLowerInvariant()}";

            await using Stream stream = await fileStorage.OpenReadAsync(file.StoragePath, ct);
            try
            {
                await pythagorasClient.UploadWorkOrderDocumentAsync(
                    workOrderId, stream, uploadFileName, file.FileSize,
                    parentId, actionTypeId, actionTypeStatusId, ct);
            }
            catch (PythagorasApiException ex) when (IsDuplicateFileName(ex))
            {
                logger.LogWarning(
                    "File {FileName} already exists on work order {WorkOrderId}; treating the earlier upload as successful.",
                    uploadFileName, workOrderId);
            }

            file.Uploaded = true;
            await workOrderRepository.UpdateAsync(workOrder, ct);
        }
    }

    // A lost response (e.g. client timeout) can leave the file stored while we still see a failure.
    private static bool IsDuplicateFileName(PythagorasApiException ex) =>
        ex.StatusCode == System.Net.HttpStatusCode.BadRequest
        && ex.ResponseBody?.Contains("ILLEGAL_UPLOAD_SAME_FILE_NAME", StringComparison.Ordinal) == true;

    private async Task<int?> DiscoverWorkOrderFolderAsync(int workOrderId, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<FileDocumentDirectory> folders = await pythagorasClient
                .GetWorkOrderDocumentFoldersAsync(workOrderId, ct: ct);
            return folders.Count > 0 ? folders[0].Id : null;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not discover document folder for work order {WorkOrderId}. Using root.", workOrderId);
            return null;
        }
    }

    private async Task MarkSubmittedAsync(WorkOrderEntity workOrder, CancellationToken ct)
    {
        workOrder.SyncStatus = WorkOrderSyncStatus.Submitted;
        workOrder.SubmittedAt = DateTimeOffset.UtcNow;
        workOrder.ErrorMessage = null;
        workOrder.NextSyncAt = null;
        workOrder.UpdatedAt = DateTimeOffset.UtcNow;
        await workOrderRepository.UpdateAsync(workOrder, ct);

        logger.LogInformation("WorkOrder {WorkOrderUid} submitted to Pythagoras as workOrder {PythagorasId}.",
            workOrder.Uid, workOrder.PythagorasWorkOrderId);
    }

    private async Task CleanupFilesAsync(WorkOrderEntity workOrder)
    {
        try
        {
            await fileStorage.DeleteWorkOrderFilesAsync(workOrder.Uid);
            logger.LogDebug("Cleaned up files for workOrder {WorkOrderUid}.", workOrder.Uid);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to cleanup files for workOrder {WorkOrderUid}.", workOrder.Uid);
        }
    }
}
