namespace Umea.se.EstateService.Shared.Data.Entities;

/// <summary>
/// One LLM pass over a work order description: a short display title for the portal, ranked
/// category suggestions and a public visibility assessment. Each part is null (or empty) when it
/// was not asked for or the model returned nothing usable.
/// </summary>
public sealed class WorkOrderAnalysisResult
{
    public string? Title { get; init; }
    public List<WorkOrderCategorySuggestion> Categories { get; init; } = [];

    /// <summary>Whether other portal users who can see the building may see the order. Null when not assessed.</summary>
    public bool? IsPublic { get; init; }

    /// <summary>Neutral title without personal or security details, shown to other portal users who can see the building.</summary>
    public string? PublicTitle { get; init; }
    public string? VisibilityReason { get; init; }
}
