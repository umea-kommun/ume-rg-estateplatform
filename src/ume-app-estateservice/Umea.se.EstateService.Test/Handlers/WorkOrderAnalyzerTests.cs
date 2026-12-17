using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Umea.se.EstateService.Logic.Data;
using Umea.se.EstateService.Logic.Handlers.WorkOrder;
using Umea.se.EstateService.ServiceAccess.Pythagoras.Enums;
using Umea.se.EstateService.Shared.Data.Entities;
using Umea.se.EstateService.Shared.Infrastructure;
using Umea.se.EstateService.Test.TestHelpers;

namespace Umea.se.EstateService.Test.Handlers;

public class WorkOrderAnalyzerTests
{
    private const int FaultReport = (int)PythagorasWorkOrderType.ErrorReport;
    private const int BuildingService = (int)PythagorasWorkOrderType.BuildingService;

    [Fact]
    public async Task NothingEnabled_MakesNoCall()
    {
        FakeChatClient chat = new("{}");

        WorkOrderAnalysisResult result = await CreateAnalyzer(chat).AnalyzeAsync("Trasig lampa", FaultReport);

        chat.CallCount.ShouldBe(0);
        result.Title.ShouldBeNull();
        result.IsPublic.ShouldBeNull();
    }

    [Fact]
    public async Task VisibilityOnly_AsksOnlyForVisibility()
    {
        FakeChatClient chat = new("""{"IsPublic": true, "PublicTitle": "Trasig lampa i korridor", "VisibilityReason": "Ofarligt"}""");

        WorkOrderAnalysisResult result = await CreateAnalyzer(chat, "Visibility").AnalyzeAsync("Trasig lampa", FaultReport);

        chat.SystemPrompt.ShouldContain("IsPublic");
        chat.SystemPrompt.ShouldNotContain("\"Title\"");
        chat.SystemPrompt.ShouldNotContain("Categories");
        result.IsPublic.ShouldBe(true);
        result.PublicTitle.ShouldBe("Trasig lampa i korridor");
        result.VisibilityReason.ShouldBe("Ofarligt");
        result.Title.ShouldBeNull();
    }

    [Fact]
    public async Task VisibilityIsOnlyAssessedForFaultReports()
    {
        FakeChatClient chat = new("{}");

        WorkOrderAnalysisResult result = await CreateAnalyzer(chat, "Visibility").AnalyzeAsync("Flytta möbler", BuildingService);

        chat.CallCount.ShouldBe(0);
        result.IsPublic.ShouldBeNull();
    }

    [Fact]
    public async Task NothingIncludedThatApplies_MakesNoCall()
    {
        // A retried non-fault order with its title and category stored has nothing left to ask for.
        FakeChatClient chat = new("{}");

        WorkOrderAnalysisResult result = await CreateAnalyzer(chat, "Title", "Categorization", "Visibility")
            .AnalyzeAsync("Flytta möbler", BuildingService, includeTitle: false, includeCategories: false);

        chat.CallCount.ShouldBe(0);
        result.Title.ShouldBeNull();
    }

    [Fact]
    public void BackfillScope_FollowsTheConfig()
    {
        (bool titles, bool visibility) = CreateAnalyzer(new FakeChatClient("{}"), "Visibility").GetBackfillScope();

        titles.ShouldBeFalse();
        visibility.ShouldBeTrue();
    }

    [Fact]
    public async Task PublicWithoutAPublicTitle_IsHidden()
    {
        FakeChatClient chat = new("""{"IsPublic": true, "PublicTitle": " "}""");

        WorkOrderAnalysisResult result = await CreateAnalyzer(chat, "Visibility").AnalyzeAsync("Trasig lampa", FaultReport);

        result.IsPublic.ShouldBe(false);
        result.PublicTitle.ShouldBeNull();
    }

    [Fact]
    public async Task IncludeCategoriesFalse_SkipsCategoriesEvenWhenEnabled()
    {
        FakeChatClient chat = new("""{"Title": "Trasig lampa"}""");

        WorkOrderAnalysisResult result = await CreateAnalyzer(chat, "Title", "Categorization")
            .AnalyzeAsync("Trasig lampa", FaultReport, includeCategories: false);

        chat.SystemPrompt.ShouldNotContain("Categories");
        chat.UserMessage.ShouldNotContain("kategorier");
        result.Title.ShouldBe("Trasig lampa");
    }

    [Fact]
    public async Task Categories_KeepsOnlyOfferedLeaves()
    {
        FakeChatClient chat = new("""{"Categories": [{"CategoryId": 999, "Confidence": 0.95}, {"CategoryId": 11, "Confidence": 0.8}, {"CategoryId": 10, "Confidence": 0.7}]}""");

        WorkOrderAnalysisResult result = await CreateAnalyzer(chat, Leaves(), "Categorization").AnalyzeAsync("Trasig lampa", FaultReport);

        result.Categories.Select(c => c.CategoryId).ShouldBe([11]);
    }

    [Fact]
    public async Task NullCategories_KeepsTheOtherParts()
    {
        FakeChatClient chat = new("""{"Title": "Trasig lampa", "Categories": null, "IsPublic": true, "PublicTitle": "Trasig lampa"}""");

        WorkOrderAnalysisResult result = await CreateAnalyzer(chat, Leaves(), "Title", "Categorization", "Visibility")
            .AnalyzeAsync("Trasig lampa", FaultReport);

        result.Categories.ShouldBeEmpty();
        result.Title.ShouldBe("Trasig lampa");
        result.IsPublic.ShouldBe(true);
    }

    [Fact]
    public async Task CategoriesOnly_WithNoLeavesForTheType_MakesNoCall()
    {
        FakeChatClient chat = new("{}");

        WorkOrderAnalysisResult result = await CreateAnalyzer(chat, "Categorization").AnalyzeAsync("Flytta möbler", BuildingService);

        chat.CallCount.ShouldBe(0);
        result.Categories.ShouldBeEmpty();
    }

    private static WorkOrderCategoryNode[] Leaves() =>
    [
        new() { Id = 10, Name = "El" },
        new() { Id = 11, Name = "Belysning", ParentId = 10 },
    ];

    private static WorkOrderAnalyzer CreateAnalyzer(FakeChatClient chat, params string[] enabledParts) =>
        CreateAnalyzer(chat, [], enabledParts);

    private static WorkOrderAnalyzer CreateAnalyzer(FakeChatClient chat, WorkOrderCategoryNode[] categories, params string[] enabledParts)
    {
        InMemoryDataStore dataStore = new();
        DataStoreSeeder.Seed(dataStore, workOrderCategories: categories);
        return new(
            new WorkOrderCategoryProvider(dataStore),
            chat,
            Config(enabledParts),
            NullLogger<WorkOrderAnalyzer>.Instance);
    }

    private static ApplicationConfig Config(string[] enabledParts)
    {
        Dictionary<string, string?> data = new[] { "Title", "Categorization", "Visibility" }
            .ToDictionary(part => $"WorkOrder:Analysis:{part}", part => (string?)(enabledParts.Contains(part) ? "true" : "false"));
        data["ASPNETCORE_ENVIRONMENT"] = "Test";
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(data)
            .Build();
        return new ApplicationConfig(configuration);
    }

    private sealed class FakeChatClient(string responseJson) : IChatClient
    {
        private readonly List<ChatMessage> _messages = [];

        public int CallCount { get; private set; }
        public string SystemPrompt => _messages.First(m => m.Role == ChatRole.System).Text;
        public string UserMessage => _messages.First(m => m.Role == ChatRole.User).Text;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            _messages.AddRange(messages);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, responseJson)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
