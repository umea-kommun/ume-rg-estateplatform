using Umea.se.EstateService.Shared.Models;

namespace Umea.se.EstateService.Shared.Infrastructure.ConfigurationModels;

public class WorkOrderConfiguration
{
    /// <summary>
    /// File storage location. Can be:
    /// <list type="bullet">
    ///   <item>A local path (e.g. "./workorder-files") — uses local filesystem</item>
    ///   <item>A blob service URL (e.g. "https://account.blob.core.windows.net") — uses Azure Blob Storage with DefaultAzureCredential</item>
    ///   <item>A connection string (e.g. "UseDevelopmentStorage=true") — uses Azure Blob Storage with connection string</item>
    /// </list>
    /// </summary>
    public string FileStorage { get; set; } = "./workorder-files";

    /// <summary>Blob container name. Only used when FileStorage points to blob storage.</summary>
    public string FileStorageContainer { get; set; } = "workorder-files";

    public int ProcessingIntervalSeconds { get; set; } = 30;
    public int MaxRetries { get; set; } = 5;
    public int RetryBaseDelaySeconds { get; set; } = 60;
    /// <summary>Minimum seconds between status reads of the same order. Floored at 60.</summary>
    public int StatusRefreshCooldownSeconds { get; set; } = 300;
    public List<string> CompletedStatusCategories { get; set; } = ["COMPLETED"];

    /// <summary>Days a completed order keeps being read, to pick up a late performed description.</summary>
    public int CompletedRefreshDays { get; set; } = 3;
    public int ProcessingTimeoutMinutes { get; set; } = 10;

    /// <summary>
    /// Enables user-triggered status refreshes. Submitted orders are never polled in the background.
    /// </summary>
    public bool StatusSyncEnabled { get; set; } = true;

    public WorkOrderAnalysisConfiguration Analysis { get; set; } = new();

    public int? DocumentActionTypeId { get; set; }
    public int? DocumentActionTypeStatusId { get; set; }

    /// <summary>
    /// Minimum analyzer confidence required to use a suggested category. Below this threshold
    /// the analyzer's pick is ignored — we either fall back to
    /// <see cref="DefaultCategoryIdByType"/> (when the type requires a category) or omit the
    /// category entirely.
    /// </summary>
    public double CategoryClassifierMinimumConfidence { get; set; } = 0.75;

    /// <summary>
    /// Default Pythagoras category id per work order type id. Used when the analyzer cannot
    /// supply a confident suggestion, for types where CATEGORIZATION_CATEGORY is MANDATORY_WHEN_CREATED.
    /// </summary>
    public Dictionary<int, int> DefaultCategoryIdByType { get; set; } = [];

    /// <summary>
    /// Default Pythagoras operating group id per work order type id. Used for types where
    /// OPGROUPASSIGNEES_GROUP is MANDATORY_WHEN_CREATED.
    /// </summary>
    public Dictionary<int, int> DefaultOperatingGroupIdByType { get; set; } = [];

    /// <summary>
    /// AAD group membership required to see and submit a work order type. Maps a public-facing
    /// <see cref="WorkOrderType"/> to the object id (GUID) of the AAD group whose members may use
    /// that type (e.g. SpaceRequirement / "Förändrade lokalbehov"). Types absent from the map, or
    /// mapped to a blank value, are unrestricted. Matched case-insensitively against the user's
    /// "groups" claim; a user with no matching group is denied (fail-closed).
    /// </summary>
    public Dictionary<WorkOrderType, string> RequiredGroupByType { get; set; } = [];

    /// <summary>
    /// Category ids never shown to other portal users who can see the building, whatever the analyzer decided.
    /// Read when listing, so a change also applies to orders already assessed.
    /// </summary>
    public List<int> PublicHiddenCategoryIds { get; set; } = [];

    /// <summary>
    /// Business type ids of buildings whose orders are never shown to others, whatever the
    /// analyzer decided. Read when listing, so a change also applies to orders already assessed.
    /// </summary>
    public List<int> PublicHiddenBusinessTypeIds { get; set; } = [];

    /// <summary>
    /// Days a public order is listed on its building. Statuses are only refreshed when someone views
    /// the order, so this bounds how long a finished order can linger as open when reads fail.
    /// </summary>
    public int PublicMaxAgeDays { get; set; } = 30;

    public WorkOrderFileValidationConfig FileValidation { get; set; } = new();

    public FileStorageType ResolvedStorageType => FileStorage switch
    {
        var s when s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) => FileStorageType.BlobUrl,
        var s when s.Contains("AccountName=", StringComparison.OrdinalIgnoreCase)
               || s.Contains("UseDevelopmentStorage=", StringComparison.OrdinalIgnoreCase) => FileStorageType.BlobConnectionString,
        _ => FileStorageType.LocalFileSystem
    };
}

public class WorkOrderFileValidationConfig
{
    public int MaxFileCount { get; set; } = 10;
    public long MaxFileSizeBytes { get; set; } = 20 * 1024 * 1024; // 20 MB

    public List<string> AllowedContentTypes { get; set; } = [];
}

public enum FileStorageType
{
    LocalFileSystem,
    BlobUrl,
    BlobConnectionString
}

/// <summary>
/// What the AI works out from a work order description, each part on its own. With all off no AI
/// call is made. Producing is separate from showing, except for <see cref="Title"/>.
/// </summary>
public class WorkOrderAnalysisConfiguration
{
    /// <summary>Short display title. Shown to the reporter as soon as it is generated.</summary>
    public bool Title { get; set; }

    /// <summary>Category suggestion sent to Pythagoras when confident enough.</summary>
    public bool Categorization { get; set; }

    /// <summary>
    /// Whether a fault report may be shown to other portal users who can see the building, with a neutral title.
    /// Listing them is gated by the BuildingWorkOrders feature flag.
    /// </summary>
    public bool Visibility { get; set; }
}
