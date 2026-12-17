using Umea.se.EstateService.Shared.Data.Entities;

namespace Umea.se.EstateService.Logic.Handlers.WorkOrder;

public interface IWorkOrderAnalyzer
{
    /// <summary>
    /// Asks for the included parts that are also enabled; makes no call when none remain.
    /// Pass false for a part the work order already has.
    /// </summary>
    Task<WorkOrderAnalysisResult> AnalyzeAsync(
        string description,
        int workOrderTypeId,
        bool includeTitle = true,
        bool includeCategories = true,
        bool includeVisibility = true,
        CancellationToken ct = default);

    /// <summary>Whether titles and visibility assessments are currently produced, so missing ones can be backfilled.</summary>
    (bool Titles, bool Visibility) GetBackfillScope();
}
