namespace Umea.se.EstateService.Shared.Infrastructure.ConfigurationModels;

/// <summary>
/// Connection to the AI model. What the AI works out is set in WorkOrder:Analysis.
/// </summary>
public class OpenAIConfiguration
{
    public string Endpoint { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
}
