using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Umea.se.EstateService.DataStore;
using Umea.se.EstateService.DataStore.SqlServer;
using Umea.se.EstateService.Logic.Handlers.WorkOrder;
using Umea.se.EstateService.ServiceAccess.Pythagoras.Api;
using Umea.se.EstateService.ServiceAccess.Pythagoras.Dto;
using Umea.se.EstateService.ServiceAccess.Pythagoras.Enums;
using Umea.se.EstateService.Shared.Data;
using Umea.se.EstateService.Shared.Data.Entities;
using Umea.se.EstateService.Shared.Data.Enums;
using Umea.se.EstateService.Shared.Infrastructure;
using Umea.se.EstateService.Shared.Models;
using Umea.se.EstateService.Test.TestHelpers;

namespace Umea.se.EstateService.Test.Handlers;

/// <summary>
/// Unit tests for WorkOrderProcessor focused on the outgoing Pythagoras create payload.
/// These exist because Pythagoras rejects creates when its per-type WorkOrderFieldSetting
/// declares a field MANDATORY_WHEN_CREATED and the payload omits it. The processor is
/// responsible for filling those fields from analyzer output or configured defaults.
/// </summary>
public class WorkOrderProcessorTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly EstateDbContext _dbContext;
    private readonly IWorkOrderRepository _repository;
    private readonly FakePythagorasClient _fakeClient;
    private readonly StubWorkOrderAnalyzer _analyzer;
    private readonly StubFileStorage _fileStorage;
    private readonly WorkOrderProcessor _processor;

    public WorkOrderProcessorTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        DbContextOptions<EstateDbContext> options = new DbContextOptionsBuilder<EstateDbContext>()
            .UseSqlite(_connection)
            .Options;

        using (EstateDbContext context = new(options))
        {
            context.Database.EnsureCreated();
        }

        _dbContext = new EstateDbContext(options);
        _repository = new WorkOrderRepository(_dbContext);

        _fakeClient = new FakePythagorasClient();
        _fakeClient.SetCreateWorkOrderResult(new WorkOrderDto { Id = 555 });

        _analyzer = new StubWorkOrderAnalyzer();
        _fileStorage = new StubFileStorage();
        _processor = new WorkOrderProcessor(
            _repository,
            _fakeClient,
            _analyzer,
            _fileStorage,
            CreateConfig(),
            NullLogger<WorkOrderProcessor>.Instance);
    }

    [Fact]
    public async Task BuildingService_NoAnalyzerMatch_UsesConfiguredDefaultCategoryId()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetSuggestions([]); // analyzer gives no category

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.CategoryId.ShouldBe(82); // DefaultCategoryIdByType[2] from config
        payload.OperatingGroupId.ShouldBeNull(); // not required for BuildingService
    }

    [Fact]
    public async Task BuildingService_FallbackCategory_IsNotPersistedOnEntity()
    {
        // Invariant: the configured fallback goes into the outgoing Pythagoras payload only.
        // workOrder.CategoryId must remain null so stored data reflects the analyzer's
        // actual decision (here: no suggestion), not a fabricated one.
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetSuggestions([]);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem().CategoryId.ShouldBe(82);
        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.CategoryId.ShouldBeNull();
    }

    [Fact]
    public async Task BuildingService_LowConfidenceAnalyzerHit_IsNotPersistedOnEntity()
    {
        // Invariant: below-threshold analyzer picks are ignored end-to-end — neither
        // written to the entity nor sent to Pythagoras as a analyzer decision.
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetSuggestions([new WorkOrderCategorySuggestion { CategoryId = 84, CategoryName = "Miljötillsyn", Confidence = 0.2 }]);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.CategoryId.ShouldBeNull();
    }

    [Fact]
    public async Task BuildingService_HighConfidenceAnalyzerHit_IsPersistedOnEntity()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetSuggestions([new WorkOrderCategorySuggestion { CategoryId = 83, CategoryName = "Utemiljö", Confidence = 0.9 }]);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.CategoryId.ShouldBe(83);
    }

    [Fact]
    public async Task BuildingService_AnalyzerHit_UsesAnalyzerCategory()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetSuggestions([new WorkOrderCategorySuggestion { CategoryId = 83, CategoryName = "Utemiljö", Confidence = 0.9 }]);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.CategoryId.ShouldBe(83);
    }

    [Fact]
    public async Task BuildingService_LowConfidenceAnalyzerHit_FallsBackToConfiguredDefault()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetSuggestions([new WorkOrderCategorySuggestion { CategoryId = 84, CategoryName = "Miljötillsyn", Confidence = 0.2 }]);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        // 0.2 is below the 0.75 default threshold — the analyzer pick is ignored in favor of the configured default.
        payload.CategoryId.ShouldBe(82);
    }

    [Fact]
    public async Task BuildingService_LoweredThreshold_AcceptsLowConfidenceAnalyzerHit()
    {
        ApplicationConfig config = CreateConfig(analyzerThreshold: 0.1);
        WorkOrderProcessor processor = new(
            _repository, _fakeClient, _analyzer, _fileStorage,
            config, NullLogger<WorkOrderProcessor>.Instance);

        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetSuggestions([new WorkOrderCategorySuggestion { CategoryId = 84, CategoryName = "Miljötillsyn", Confidence = 0.2 }]);

        await processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.CategoryId.ShouldBe(84);
    }

    [Fact]
    public async Task ErrorReport_DoesNotSupplyOperatingGroupId()
    {
        // Pythagoras assigns the driftgrupp itself for fault reports; supplying one would
        // override its routing and force every report into Byggservice.
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.OperatingGroupId.ShouldBeNull();
        payload.UseAssignmentSuggestion.ShouldBe(true);
    }

    [Fact]
    public async Task FacilityService_SuppliesConfiguredOperatingGroupId()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.FacilityService);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.OperatingGroupId.ShouldBe(21);
        payload.UseAssignmentSuggestion.ShouldBeNull();
    }

    [Fact]
    public async Task TownHallService_SuppliesConfiguredOperatingGroupId()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.TownHallService);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.OperatingGroupId.ShouldBe(22);
    }

    [Fact]
    public async Task CreateWorkOrder_LeavesNotifierUsernameNullToPreserveReporter()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.NotifierUsername.ShouldBeNull();
        payload.NotifierEmail.ShouldBe("test@example.com");
    }

    [Fact]
    public async Task SpaceRequirement_NoAnalyzerMatch_UsesConfiguredCategoryAndAssignmentSuggestion()
    {
        // Förändrade lokalbehov: category is MANDATORY_WHEN_CREATED (fall back to configured
        // default when the analyzer has no confident pick), but the driftgrupp is assigned by
        // Pythagoras via its own routing — like ErrorReport — so we don't supply one.
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.SpaceRequirement);
        _analyzer.SetSuggestions([]);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.CategoryId.ShouldBe(89); // DefaultCategoryIdByType[3]
        payload.OperatingGroupId.ShouldBeNull();
        payload.UseAssignmentSuggestion.ShouldBe(true);
        // No room on the seeded order -> bound to the building.
        payload.BoundObjectType.ShouldBe(WorkOrderBoundObjectType.BUILDING);
    }

    [Fact]
    public async Task SpaceRequirement_WithoutBuildingOrRoom_SendsNoBoundObject()
    {
        // Förändrade lokalbehov can be submitted with no building/room. Pythagoras accepts a
        // type-3 work order with no bound object, so the payload must omit both BoundObjectType
        // and BoundObjectIds while still supplying category + description.
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.SpaceRequirement, categoryId: 91, buildingId: null);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.BoundObjectType.ShouldBeNull();
        payload.BoundObjectIds.ShouldBeNull();
        payload.CategoryId.ShouldBe(91);
        payload.Description.ShouldBe("Test");
    }

    [Fact]
    public async Task SpaceRequirement_UserChosenCategory_IsKeptOverAnalyzerSuggestion()
    {
        // When the user picked a category up front it is persisted on the entity. The processor
        // must honor it and never fall back to the configured default or to the analyzer, even
        // if the analyzer would have produced a confident (different) suggestion.
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.SpaceRequirement, categoryId: 91);
        _analyzer.SetSuggestions([new WorkOrderCategorySuggestion { CategoryId = 89, CategoryName = "Generella utredningar", Confidence = 1.0 }]);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.CategoryId.ShouldBe(91); // user pick — not the analyzer (89) nor the default
        payload.OperatingGroupId.ShouldBeNull();
        payload.UseAssignmentSuggestion.ShouldBe(true);

        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.CategoryId.ShouldBe(91);
    }

    [Fact]
    public async Task AnalyzedTitle_IsPersistedOnEntity()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetTitle("Trasig dörr på plan 2");

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.Title.ShouldBe("Trasig dörr på plan 2");
    }

    [Fact]
    public async Task AnalyzedTitle_LongerThanColumn_IsTruncated()
    {
        // The model is not bound by the "max 80 tecken" instruction; the column is nvarchar(200).
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetTitle(new string('a', 260));

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.Title!.Length.ShouldBe(200);
    }

    [Fact]
    public async Task UserChosenCategory_StillGetsAnalyzedTitle()
    {
        // Regression guard: title generation must not be skipped just because the user picked
        // a category — the portal shows the title for every order.
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.SpaceRequirement, categoryId: 91);
        _analyzer.SetTitle("Behov av fler kontorsplatser");

        await _processor.ProcessPendingAsync(CancellationToken.None);

        _analyzer.CallCount.ShouldBe(1);
        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.Title.ShouldBe("Behov av fler kontorsplatser");
    }

    [Fact]
    public async Task AllAnalysisAlreadyStored_AsksForNothing()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(
            PythagorasWorkOrderType.SpaceRequirement, categoryId: 91, title: "Redan satt", isPublic: false);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        _analyzer.LastIncludeTitle.ShouldBe(false);
        _analyzer.LastIncludeCategories.ShouldBe(false);
        _analyzer.LastIncludeVisibility.ShouldBe(false);
        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.Title.ShouldBe("Redan satt");
    }

    [Fact]
    public async Task AnalysisFailure_StillSubmitsWithoutTitleOrCategory()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetFailure(new InvalidOperationException("model unavailable"));

        await _processor.ProcessPendingAsync(CancellationToken.None);

        _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem().CategoryId.ShouldBe(82); // configured default
        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.Title.ShouldBeNull();
        reloaded.CategoryId.ShouldBeNull();
        reloaded.IsPublic.ShouldBeNull();
        reloaded.SyncStatus.ShouldBe(WorkOrderSyncStatus.Submitted);
    }

    [Fact]
    public async Task AnalyzedVisibility_Public_IsPersistedWithPublicTitle()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);
        _analyzer.SetVisibility(true, "Trasig belysning i korridor", "Ofarligt fel");

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.IsPublic.ShouldBe(true);
        reloaded.PublicTitle.ShouldBe("Trasig belysning i korridor");
        reloaded.VisibilityReason.ShouldBe("Ofarligt fel");
    }

    [Fact]
    public async Task AnalyzedVisibility_Hidden_IsPersistedWithoutPublicTitle()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);
        _analyzer.SetVisibility(false, null, "Rör lås");

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.IsPublic.ShouldBe(false);
        reloaded.PublicTitle.ShouldBeNull();
        reloaded.VisibilityReason.ShouldBe("Rör lås");
    }

    [Fact]
    public async Task BuildingService_NoAnalyzerHitNoDefault_MarksWorkOrderFailed()
    {
        // Rebuild processor with config missing the BuildingService default
        ApplicationConfig bareConfig = CreateConfig(includeBuildingServiceDefault: false);
        WorkOrderProcessor processor = new(
            _repository, _fakeClient, _analyzer, _fileStorage,
            bareConfig, NullLogger<WorkOrderProcessor>.Instance);

        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.BuildingService);
        _analyzer.SetSuggestions([]);

        await processor.ProcessPendingAsync(CancellationToken.None);

        _fakeClient.CreateWorkOrderPayloads.ShouldBeEmpty();

        WorkOrderEntity? reloaded = await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail);
        reloaded.ShouldNotBeNull();
        reloaded.SyncStatus.ShouldBe(WorkOrderSyncStatus.Failed);
        reloaded.ErrorMessage.ShouldNotBeNull();
        reloaded.ErrorMessage.ShouldContain("DefaultCategoryIdByType");
    }

    [Fact]
    public async Task ProcessPending_StoresWorkOrderNumberFromCreateResponse()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);
        _fakeClient.SetCreateWorkOrderResult(new WorkOrderDto { Id = 555, Name = "UK-2026-2121" });

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity? reloaded = await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail);
        reloaded.ShouldNotBeNull();
        reloaded.PythagorasWorkOrderId.ShouldBe(555);
        reloaded.PythagorasWorkOrderName.ShouldBe("UK-2026-2121");
    }

    [Fact]
    public async Task ProcessPending_StatusSyncEnabled_DoesNotReadStatusForSubmittedOrders()
    {
        await SeedSubmittedAsync();

        await CreateProcessor(statusSyncEnabled: true).ProcessPendingAsync(CancellationToken.None);

        _fakeClient.WorkOrderRequests.ShouldBeEmpty();
    }

    [Fact]
    public async Task ProcessPending_StatusSyncDisabled_DoesNotReadStatusForSubmittedOrders()
    {
        WorkOrderEntity workOrder = await SeedSubmittedAsync();
        DateTimeOffset originalNextSync = workOrder.NextSyncAt!.Value;

        await CreateProcessor(statusSyncEnabled: false).ProcessPendingAsync(CancellationToken.None);

        _fakeClient.WorkOrderRequests.ShouldNotContain(r => r.Method == "GetWorkOrdersByIds");

        WorkOrderEntity? reloaded = await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail);
        reloaded.ShouldNotBeNull();
        reloaded.NextSyncAt!.Value.ShouldBe(originalNextSync, TimeSpan.FromSeconds(1));
        reloaded.PythagorasStatusName.ShouldBeNull();
    }

    [Fact]
    public async Task ProcessPending_StatusSyncDisabled_StillSubmitsPendingOrders()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);

        await CreateProcessor(statusSyncEnabled: false).ProcessPendingAsync(CancellationToken.None);

        _fakeClient.CreateWorkOrderPayloads.ShouldNotBeEmpty();

        WorkOrderEntity? reloaded = await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail);
        reloaded.ShouldNotBeNull();
        reloaded.SyncStatus.ShouldBe(WorkOrderSyncStatus.Submitted);
    }

    [Fact]
    public async Task ExistingRoom_BindsToWorkspace()
    {
        await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport, roomId: 5194);
        _fakeClient.SetGetAsyncResult(new Workspace { Id = 5194 });

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.BoundObjectType.ShouldBe(WorkOrderBoundObjectType.WORKSPACE);
        payload.BoundObjectIds.ShouldBe([5194]);
        payload.Description.ShouldBe("Test");
        _fakeClient.GetRequestsFor<Workspace>().ShouldHaveSingleItem().QueryString.ShouldNotBeNull().ShouldContain("5194");
    }

    [Fact]
    public async Task NoRoom_BindsToBuildingWithoutLookup()
    {
        await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.BoundObjectType.ShouldBe(WorkOrderBoundObjectType.BUILDING);
        payload.BoundObjectIds.ShouldBe([1933]);
        _fakeClient.GetRequestsFor<Workspace>().ShouldBeEmpty();
    }

    [Fact]
    public async Task MissingRoom_FallsBackToBuildingWithRoomNote()
    {
        await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport, roomId: 5194);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        CreatePythagorasWorkOrderRequest payload = _fakeClient.CreateWorkOrderPayloads.ShouldHaveSingleItem();
        payload.BoundObjectType.ShouldBe(WorkOrderBoundObjectType.BUILDING);
        payload.BoundObjectIds.ShouldBe([1933]);
        payload.Description.ShouldBe("Test\n\nRum: 1-1012 Ateljé (rummet finns inte längre i Pythagoras)");
    }

    [Fact]
    public async Task MissingRoom_FallbackIsNotPersistedOnEntity()
    {
        // The note and the building binding go into the payload only; the stored order keeps
        // what the user actually chose.
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport, roomId: 5194);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.SyncStatus.ShouldBe(WorkOrderSyncStatus.Submitted);
        reloaded.RoomId.ShouldBe(5194);
        reloaded.Description.ShouldBe("Test");
    }

    [Fact]
    public async Task RoomLookupFails_RetriesNormallyWithoutCreating()
    {
        // A failed lookup is not proof the room is gone, so it must not trigger the fallback.
        _fakeClient.ThrowOnGetAsync<Workspace>(new HttpRequestException("Pythagoras unavailable"));
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport, roomId: 5194);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        _fakeClient.CreateWorkOrderPayloads.ShouldBeEmpty();
        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail))!;
        reloaded.SyncStatus.ShouldBe(WorkOrderSyncStatus.Failed);
        reloaded.RetryCount.ShouldBe(1);
        reloaded.NextSyncAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task UploadFiles_DuplicateClientNames_UploadsUniquePositionalNames()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);
        AddFile(workOrder, "image.jpg");
        AddFile(workOrder, "image.JPG");
        await _repository.UpdateAsync(workOrder);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        UploadedFileNames().ShouldBe(["555-1.jpg", "555-2.jpg"]);
    }

    [Fact]
    public async Task UploadFiles_FirstAlreadyUploaded_KeepsNumberingOnRetry()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);
        AddFile(workOrder, "image.jpg", uploaded: true);
        AddFile(workOrder, "image.jpg");
        workOrder.PythagorasWorkOrderId = 555;
        await _repository.UpdateAsync(workOrder);

        await _processor.ProcessPendingAsync(CancellationToken.None);

        UploadedFileNames().ShouldBe(["555-2.jpg"]);
    }

    [Fact]
    public async Task UploadFiles_DuplicateFileNameRejected_MarksFileUploadedAndSubmits()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);
        AddFile(workOrder, "image.jpg");
        workOrder.PythagorasWorkOrderId = 555;
        await _repository.UpdateAsync(workOrder);
        _fakeClient.ThrowOnUploadWorkOrderDocument(new PythagorasApiException(
            "upload failed", HttpStatusCode.BadRequest, "{\"reason\":\"ILLEGAL_UPLOAD_SAME_FILE_NAME\"}"));

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity? reloaded = await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail);
        reloaded.ShouldNotBeNull();
        reloaded.SyncStatus.ShouldBe(WorkOrderSyncStatus.Submitted);
    }

    [Fact]
    public async Task UploadFiles_OtherBadRequest_StillFailsWorkOrder()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);
        AddFile(workOrder, "image.jpg");
        workOrder.PythagorasWorkOrderId = 555;
        await _repository.UpdateAsync(workOrder);
        _fakeClient.ThrowOnUploadWorkOrderDocument(new PythagorasApiException(
            "upload failed", HttpStatusCode.BadRequest, "{\"reason\":\"SOMETHING_ELSE\"}"));

        await _processor.ProcessPendingAsync(CancellationToken.None);

        WorkOrderEntity? reloaded = await _repository.GetByUidAsync(workOrder.Uid, workOrder.CreatedByEmail);
        reloaded.ShouldNotBeNull();
        reloaded.SyncStatus.ShouldBe(WorkOrderSyncStatus.Failed);
    }

    private static void AddFile(WorkOrderEntity workOrder, string fileName, bool uploaded = false) =>
        workOrder.Files.Add(new WorkOrderFileEntity
        {
            FileName = fileName,
            ContentType = "image/jpeg",
            FileSize = 3,
            StoragePath = $"{workOrder.Uid}/{Guid.NewGuid():N}.jpg",
            Uploaded = uploaded,
            CreatedAt = DateTimeOffset.UtcNow,
        });

    private List<string> UploadedFileNames() =>
    [
        .. _fakeClient.WorkOrderRequests
            .Where(r => r.Method == "UploadDocument")
            .Select(r => r.Parameters!.Split('&')[0]["fileName=".Length..])
    ];

    private WorkOrderProcessor CreateProcessor(bool statusSyncEnabled) => new(
        _repository, _fakeClient, _analyzer, _fileStorage,
        CreateConfig(statusSyncEnabled: statusSyncEnabled),
        NullLogger<WorkOrderProcessor>.Instance);

    [Fact]
    public async Task Backfill_FillsTitleAndVisibility_AndLeavesCategoryAndStatusAlone()
    {
        WorkOrderEntity order = await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport, categoryId: 82);
        _analyzer.SetTitle("Trasig belysning");
        _analyzer.SetSuggestions([new WorkOrderCategorySuggestion { CategoryId = 83, CategoryName = "Utemiljö", Confidence = 0.9 }]);
        _analyzer.SetVisibility(true, "Trasig belysning i korridor", "Ofarligt fel");

        WorkOrderAnalysisBackfillModel result = await _processor.BackfillAnalysisAsync(50, CancellationToken.None);

        result.Analyzed.ShouldBe(1);
        result.Titled.ShouldBe(1);
        result.Assessed.ShouldBe(1);
        result.Remaining.ShouldBe(0);
        result.Error.ShouldBeNull();
        _analyzer.LastIncludeCategories.ShouldBe(false);
        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(order.Uid, order.CreatedByEmail))!;
        reloaded.Title.ShouldBe("Trasig belysning");
        reloaded.IsPublic.ShouldBe(true);
        reloaded.PublicTitle.ShouldBe("Trasig belysning i korridor");
        reloaded.VisibilityReason.ShouldBe("Ofarligt fel");
        reloaded.CategoryId.ShouldBe(82);
        reloaded.PythagorasStatusName.ShouldBe("Registrerad");
        reloaded.SyncStatus.ShouldBe(WorkOrderSyncStatus.Submitted);
    }

    [Fact]
    public async Task Backfill_KeepsExistingValues_AndOnlyAssessesRecentFaultReports()
    {
        WorkOrderEntity titled = await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport, title: "Redan satt");
        WorkOrderEntity order = await SeedForBackfillAsync(PythagorasWorkOrderType.BuildingService);
        WorkOrderEntity oldTitled = await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport, title: "Gammal", submittedDaysAgo: 40);
        _analyzer.SetTitle("Ny titel");
        _analyzer.SetVisibility(false, null, "Rör lås");

        WorkOrderAnalysisBackfillModel result = await _processor.BackfillAnalysisAsync(50, CancellationToken.None);

        result.Analyzed.ShouldBe(2);
        WorkOrderEntity reloadedTitled = (await _repository.GetByUidAsync(titled.Uid, titled.CreatedByEmail))!;
        reloadedTitled.Title.ShouldBe("Redan satt");
        reloadedTitled.IsPublic.ShouldBe(false);
        // The stub answers visibility for any type; the processor stores what the analyzer returns.
        (await _repository.GetByUidAsync(order.Uid, order.CreatedByEmail))!.Title.ShouldBe("Ny titel");
        (await _repository.GetByUidAsync(oldTitled.Uid, oldTitled.CreatedByEmail))!.IsPublic.ShouldBeNull();
    }

    [Fact]
    public async Task Backfill_StopsAfterRepeatedFailures_AndKeepsTheOrders()
    {
        for (int i = 0; i < 4; i++)
        {
            await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport);
        }
        _analyzer.SetFailure(new InvalidOperationException("HTTP 401 (PermissionDenied)"));

        WorkOrderAnalysisBackfillModel result = await _processor.BackfillAnalysisAsync(50, CancellationToken.None);

        _analyzer.CallCount.ShouldBe(3);
        result.Analyzed.ShouldBe(0);
        result.Remaining.ShouldBe(4);
        result.Error.ShouldBe("HTTP 401 (PermissionDenied)");
    }

    [Fact]
    public async Task Backfill_SkipsAnOrderTheAiFailsOn_AndKeepsItPrivate()
    {
        WorkOrderEntity failing = await SeedForBackfillAsync(
            PythagorasWorkOrderType.ErrorReport, description: "Hot mot personal i entrén\nMer text");
        await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport, submittedDaysAgo: 2);
        _analyzer.SetFailureFor("Hot mot personal i entrén\nMer text", new InvalidOperationException("content_filter"));
        _analyzer.SetTitle("Trasig lampa");
        _analyzer.SetVisibility(true, "Trasig lampa", "Ofarligt fel");

        WorkOrderAnalysisBackfillModel result = await _processor.BackfillAnalysisAsync(50, CancellationToken.None);

        result.Analyzed.ShouldBe(1);
        result.Remaining.ShouldBe(0);
        result.Error.ShouldBe("content_filter");
        WorkOrderEntity reloaded = (await _repository.GetByUidAsync(failing.Uid, failing.CreatedByEmail))!;
        reloaded.Title.ShouldBe("Hot mot personal i entrén");
        reloaded.IsPublic.ShouldBe(false);
        reloaded.PublicTitle.ShouldBeNull();
        reloaded.VisibilityReason.ShouldBe("Kunde inte bedömas av AI.");
    }

    [Fact]
    public async Task Backfill_KeepsFailuresAfterTheLastSuccess_ForTheNextPass()
    {
        await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport, submittedDaysAgo: 2);
        WorkOrderEntity failing = await SeedForBackfillAsync(
            PythagorasWorkOrderType.ErrorReport, description: "Oklart", submittedDaysAgo: 3);
        _analyzer.SetFailureFor("Oklart", new InvalidOperationException("HTTP 503"));
        _analyzer.SetTitle("Titel");
        _analyzer.SetVisibility(false, null, "Rör lås");

        WorkOrderAnalysisBackfillModel result = await _processor.BackfillAnalysisAsync(50, CancellationToken.None);

        result.Remaining.ShouldBe(1);
        (await _repository.GetByUidAsync(failing.Uid, failing.CreatedByEmail))!.IsPublic.ShouldBeNull();
    }

    [Fact]
    public async Task Backfill_UsesTheDescriptionAsTitle_WhenTheAiGivesNone()
    {
        WorkOrderEntity order = await SeedForBackfillAsync(
            PythagorasWorkOrderType.BuildingService, description: "Flytta möbler i rum 101");
        _analyzer.SetTitle(null);

        WorkOrderAnalysisBackfillModel result = await _processor.BackfillAnalysisAsync(50, CancellationToken.None);

        result.Remaining.ShouldBe(0);
        (await _repository.GetByUidAsync(order.Uid, order.CreatedByEmail))!.Title.ShouldBe("Flytta möbler i rum 101");
    }

    [Fact]
    public async Task Backfill_WithTitlesOff_OnlyCountsMissingVisibility_AndDrains()
    {
        // Untitled orders must not hold the backlog when titles are not produced.
        await SeedForBackfillAsync(PythagorasWorkOrderType.BuildingService);
        WorkOrderEntity assessed = await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport);
        await _repository.FillMissingAnalysisAsync(assessed.Id, null, false, null, null);
        for (int i = 0; i < 3; i++)
        {
            await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport, submittedDaysAgo: 2);
        }
        _analyzer.SetBackfillScope(titles: false, visibility: true);
        _analyzer.SetVisibility(false, null, "Rör lås");

        WorkOrderAnalysisBackfillModel first = await _processor.BackfillAnalysisAsync(2, CancellationToken.None);
        WorkOrderAnalysisBackfillModel second = await _processor.BackfillAnalysisAsync(2, CancellationToken.None);

        first.Assessed.ShouldBe(2);
        first.Remaining.ShouldBe(1);
        second.Assessed.ShouldBe(1);
        second.Remaining.ShouldBe(0);
        _analyzer.CallCount.ShouldBe(3);
    }

    [Fact]
    public async Task Backfill_WithNothingProduced_HasNothingToDo()
    {
        await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport);
        _analyzer.SetBackfillScope(titles: false, visibility: false);

        WorkOrderAnalysisBackfillModel result = await _processor.BackfillAnalysisAsync(50, CancellationToken.None);

        _analyzer.CallCount.ShouldBe(0);
        result.Remaining.ShouldBe(0);
    }

    [Fact]
    public async Task Backfill_TakesAtMostTheLimit()
    {
        for (int i = 0; i < 3; i++)
        {
            await SeedForBackfillAsync(PythagorasWorkOrderType.BuildingService);
        }
        _analyzer.SetTitle("Titel");

        WorkOrderAnalysisBackfillModel result = await _processor.BackfillAnalysisAsync(2, CancellationToken.None);

        result.Analyzed.ShouldBe(2);
        result.Remaining.ShouldBe(1);
    }

    [Fact]
    public async Task ResetVisibility_ClearsOnlyAssessedFaultReportsWithinTheDays()
    {
        WorkOrderEntity recent = await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport, title: "Ny", submittedDaysAgo: 2);
        WorkOrderEntity older = await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport, title: "Äldre", submittedDaysAgo: 10);
        WorkOrderEntity outsideWindow = await SeedForBackfillAsync(PythagorasWorkOrderType.ErrorReport, submittedDaysAgo: 40);
        WorkOrderEntity order = await SeedForBackfillAsync(PythagorasWorkOrderType.BuildingService);
        foreach (WorkOrderEntity e in new[] { recent, older, outsideWindow, order })
        {
            await _repository.FillMissingAnalysisAsync(e.Id, null, true, "Publik titel", "Skäl");
        }

        WorkOrderVisibilityResetModel lastWeek = await _processor.ResetVisibilityAsync(7, CancellationToken.None);
        WorkOrderVisibilityResetModel tooMany = await _processor.ResetVisibilityAsync(365, CancellationToken.None);

        (lastWeek.Reset, lastWeek.Days).ShouldBe((1, 7));
        (tooMany.Reset, tooMany.Days).ShouldBe((1, 30));
        WorkOrderEntity reloadedRecent = (await _repository.GetByUidAsync(recent.Uid, recent.CreatedByEmail))!;
        reloadedRecent.IsPublic.ShouldBeNull();
        reloadedRecent.PublicTitle.ShouldBeNull();
        reloadedRecent.VisibilityReason.ShouldBeNull();
        reloadedRecent.Title.ShouldBe("Ny");
        (await _repository.GetByUidAsync(older.Uid, older.CreatedByEmail))!.IsPublic.ShouldBeNull();
        (await _repository.GetByUidAsync(outsideWindow.Uid, outsideWindow.CreatedByEmail))!.IsPublic.ShouldBe(true);
        (await _repository.GetByUidAsync(order.Uid, order.CreatedByEmail))!.IsPublic.ShouldBe(true);
    }

    private async Task<WorkOrderEntity> SeedForBackfillAsync(
        PythagorasWorkOrderType type, string? title = null, int? categoryId = null, int submittedDaysAgo = 1, string description = "Test")
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(type, categoryId: categoryId, title: title);
        workOrder.Description = description;
        workOrder.SyncStatus = WorkOrderSyncStatus.Submitted;
        workOrder.PythagorasWorkOrderId = 555;
        workOrder.PythagorasStatusName = "Registrerad";
        workOrder.SubmittedAt = DateTimeOffset.UtcNow.AddDays(-submittedDaysAgo);
        workOrder.NextSyncAt = null;
        await _repository.UpdateAsync(workOrder);
        // The backfill writes with ExecuteUpdate, which bypasses tracked entities.
        _dbContext.ChangeTracker.Clear();
        return workOrder;
    }

    private async Task<WorkOrderEntity> SeedSubmittedAsync()
    {
        WorkOrderEntity workOrder = await SeedPendingAsync(PythagorasWorkOrderType.ErrorReport);
        workOrder.SyncStatus = WorkOrderSyncStatus.Submitted;
        workOrder.PythagorasWorkOrderId = 555;
        workOrder.SubmittedAt = DateTimeOffset.UtcNow;
        workOrder.NextSyncAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        await _repository.UpdateAsync(workOrder);
        return workOrder;
    }

    private async Task<WorkOrderEntity> SeedPendingAsync(
        PythagorasWorkOrderType type, int? categoryId = null, int? buildingId = 1933, int? roomId = null, string? title = null, bool? isPublic = null)
    {
        WorkOrderEntity workOrder = new()
        {
            Uid = Guid.NewGuid(),
            BuildingId = buildingId,
            BuildingName = buildingId.HasValue ? "Test Building" : null,
            RoomId = roomId,
            RoomName = roomId.HasValue ? "1-1012 Ateljé" : null,
            Description = "Test",
            Title = title,
            IsPublic = isPublic,
            WorkOrderTypeId = (int)type,
            CategoryId = categoryId,
            SyncStatus = WorkOrderSyncStatus.Pending,
            CreatedByEmail = "test@example.com",
            NotifierEmail = "test@example.com",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            NextSyncAt = DateTimeOffset.UtcNow.AddSeconds(-1),
        };
        await _repository.AddAsync(workOrder);
        return workOrder;
    }

    private static ApplicationConfig CreateConfig(bool includeBuildingServiceDefault = true, double? analyzerThreshold = null, bool statusSyncEnabled = true)
    {
        Dictionary<string, string?> data = new()
        {
            ["ASPNETCORE_ENVIRONMENT"] = "Test",
            ["WorkOrder:StatusSyncEnabled"] = statusSyncEnabled ? "true" : "false",
            ["WorkOrder:FileStorage"] = "./wo-proc-tests",
            ["WorkOrder:MaxRetries"] = "3",
            ["WorkOrder:RetryBaseDelaySeconds"] = "0",
            ["WorkOrder:ProcessingTimeoutMinutes"] = "10",
            ["WorkOrder:DefaultOperatingGroupIdByType:1"] = "16",
            ["WorkOrder:DefaultOperatingGroupIdByType:8"] = "21",
            ["WorkOrder:DefaultOperatingGroupIdByType:9"] = "22",
            ["WorkOrder:DefaultCategoryIdByType:3"] = "89",
            ["Pythagoras:ApiKey"] = "test",
            ["Pythagoras:BaseUrl"] = "https://localhost/",
            ["Authentication:TokenServiceUrl"] = "https://localhost/",
            ["Authentication:Audience"] = "test",
        };

        if (includeBuildingServiceDefault)
        {
            data["WorkOrder:DefaultCategoryIdByType:2"] = "82";
        }

        if (analyzerThreshold.HasValue)
        {
            data["WorkOrder:CategoryClassifierMinimumConfidence"] = analyzerThreshold.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(data)
            .Build();
        return new ApplicationConfig(configuration);
    }

    public void Dispose()
    {
        _dbContext.Dispose();
        _connection.Dispose();
        GC.SuppressFinalize(this);
    }

    private sealed class StubWorkOrderAnalyzer : IWorkOrderAnalyzer
    {
        private List<WorkOrderCategorySuggestion> _suggestions = [];
        private string? _title;
        private bool? _isPublic;
        private string? _publicTitle;
        private string? _visibilityReason;
        private Exception? _failure;
        private readonly Dictionary<string, Exception> _failuresByDescription = [];
        private (bool Titles, bool Visibility) _backfillScope = (true, true);

        public int CallCount { get; private set; }

        public void SetSuggestions(IReadOnlyList<WorkOrderCategorySuggestion> suggestions)
            => _suggestions = [.. suggestions];

        public void SetTitle(string? title) => _title = title;

        public void SetVisibility(bool? isPublic, string? publicTitle, string? reason)
            => (_isPublic, _publicTitle, _visibilityReason) = (isPublic, publicTitle, reason);

        public void SetFailure(Exception failure) => _failure = failure;

        public void SetFailureFor(string description, Exception failure) => _failuresByDescription[description] = failure;

        public void SetBackfillScope(bool titles, bool visibility) => _backfillScope = (titles, visibility);

        public bool? LastIncludeTitle { get; private set; }
        public bool? LastIncludeCategories { get; private set; }
        public bool? LastIncludeVisibility { get; private set; }

        public (bool Titles, bool Visibility) GetBackfillScope() => _backfillScope;

        public Task<WorkOrderAnalysisResult> AnalyzeAsync(
            string description,
            int workOrderTypeId,
            bool includeTitle = true,
            bool includeCategories = true,
            bool includeVisibility = true,
            CancellationToken ct = default)
        {
            CallCount++;
            LastIncludeTitle = includeTitle;
            LastIncludeCategories = includeCategories;
            LastIncludeVisibility = includeVisibility;
            Exception? failure = _failure ?? _failuresByDescription.GetValueOrDefault(description);
            return failure is not null
                ? Task.FromException<WorkOrderAnalysisResult>(failure)
                : Task.FromResult(new WorkOrderAnalysisResult
                {
                    Title = _title,
                    Categories = _suggestions,
                    IsPublic = _isPublic,
                    PublicTitle = _publicTitle,
                    VisibilityReason = _visibilityReason
                });
        }
    }

    private sealed class StubFileStorage : IWorkOrderFileStorage
    {
        public Task SaveAsync(string relativePath, Stream content, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<byte[]> ReadAllBytesAsync(string relativePath, CancellationToken cancellationToken = default) => Task.FromResult(Array.Empty<byte>());
        public Task<Stream> OpenReadAsync(string relativePath, CancellationToken cancellationToken = default) => Task.FromResult<Stream>(new MemoryStream());
        public Task<bool> ExistsAsync(string relativePath, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task DeleteWorkOrderFilesAsync(Guid workOrderUid, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

}
