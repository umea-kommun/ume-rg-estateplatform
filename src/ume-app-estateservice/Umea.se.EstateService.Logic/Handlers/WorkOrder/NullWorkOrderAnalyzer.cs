using Umea.se.EstateService.Shared.Data.Entities;

namespace Umea.se.EstateService.Logic.Handlers.WorkOrder;

public class NullWorkOrderAnalyzer : IWorkOrderAnalyzer
{
    public Task<WorkOrderAnalysisResult> AnalyzeAsync(
        string description,
        int workOrderTypeId,
        bool includeTitle = true,
        bool includeCategories = true,
        bool includeVisibility = true,
        CancellationToken ct = default) =>
        Task.FromResult(new WorkOrderAnalysisResult());

    public (bool Titles, bool Visibility) GetBackfillScope() => (false, false);
}
