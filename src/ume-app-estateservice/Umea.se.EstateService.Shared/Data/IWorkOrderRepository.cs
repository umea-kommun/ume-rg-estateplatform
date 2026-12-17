using Umea.se.EstateService.Shared.Data.Entities;

namespace Umea.se.EstateService.Shared.Data;

public interface IWorkOrderRepository
{
    Task AddAsync(WorkOrderEntity workOrder, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WorkOrderEntity>> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task<string?> GetLatestNotifierPhoneAsync(string email, CancellationToken cancellationToken = default);
    Task<WorkOrderEntity?> GetByUidAsync(Guid uid, string email, CancellationToken cancellationToken = default);
    /// <summary>Submitted orders on a building assessed as public, newest first.</summary>
    Task<IReadOnlyList<WorkOrderEntity>> GetPublicByBuildingAsync(int buildingId, DateTimeOffset submittedAfter, CancellationToken cancellationToken = default);
    Task<WorkOrderEntity?> GetByUidAsync(Guid uid, CancellationToken cancellationToken = default);
    Task<int> GetFailedCountAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WorkOrderEntity>> GetFailedWorkOrdersAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WorkOrderEntity>> GetDueForProcessingAsync(DateTimeOffset asOf, CancellationToken cancellationToken = default);
    Task<bool> TryClaimForProcessingAsync(int id, DateTimeOffset processingTimeout, CancellationToken cancellationToken = default);
    Task UpdateAsync(WorkOrderEntity workOrder, CancellationToken cancellationToken = default);
    /// <summary>
    /// Submitted orders with no title (when <paramref name="titles"/>), or recent fault reports with no
    /// visibility assessment (when <paramref name="visibility"/>), newest first.
    /// </summary>
    Task<IReadOnlyList<WorkOrderEntity>> GetMissingAnalysisAsync(bool titles, bool visibility, int faultReportTypeId, DateTimeOffset visibilityAfter, int limit, CancellationToken cancellationToken = default);
    Task<int> CountMissingAnalysisAsync(bool titles, bool visibility, int faultReportTypeId, DateTimeOffset visibilityAfter, CancellationToken cancellationToken = default);
    /// <summary>Clears the visibility assessment of submitted orders of the type, so the backfill assesses them again.</summary>
    Task<int> ResetVisibilityAsync(int workOrderTypeId, DateTimeOffset submittedAfter, CancellationToken cancellationToken = default);
    /// <summary>Sets the title and visibility columns that are still null, leaving every other column alone.</summary>
    Task FillMissingAnalysisAsync(int id, string? title, bool? isPublic, string? publicTitle, string? visibilityReason, CancellationToken cancellationToken = default);
    /// <summary>Stamps StatusCheckedAt on due orders and returns the ids it stamped.</summary>
    Task<IReadOnlyList<int>> ClaimForStatusRefreshAsync(IReadOnlyList<int> ids, DateTimeOffset staleBefore, DateTimeOffset now, CancellationToken cancellationToken = default);
    /// <summary>Puts back the previous StatusCheckedAt if the order still holds the given claim.</summary>
    Task ReleaseStatusClaimAsync(int id, DateTimeOffset claimedAt, DateTimeOffset? previous, CancellationToken cancellationToken = default);
    /// <summary>Saves the status columns only, for a whole batch.</summary>
    Task SaveStatusesAsync(IReadOnlyList<WorkOrderEntity> workOrders, CancellationToken cancellationToken = default);
}
