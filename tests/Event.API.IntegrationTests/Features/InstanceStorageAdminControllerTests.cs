using Event.Api.IntegrationTests.Helpers;
using Explore.API.Controllers;
using Explore.API.Hateoas;
using System.Security.Claims;
using Explore.Application.Contracts.Identity;
using Explore.Application.Contracts.Operations;
using Explore.Application.Contracts.Services;
using Explore.Application.DTOs.Onboarding;
using Explore.Application.Features.InstanceOnboarding.Requests.Commands;
using Explore.Application.Features.InstanceOnboarding.Requests.Queries;
using Explore.Application.Hateoas;
using Explore.Application.Responses;
using Explore.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;

namespace Event.Api.IntegrationTests.Features;

[ClassDataSource<IdentityQueryTestScope>]
public sealed class InstanceStorageAdminControllerTests(IdentityQueryTestScope identity)
{
    [Test]
    public async Task GetStorageSettings_WhenInstanceAdmin_ReturnsHalResource()
    {
        var instanceStorageQuery = Substitute.For<IQueryHandler<GetInstanceStorageSettingsQuery, InstanceStorageSettingsDto>>();
        var adminContext = Substitute.For<IAdminContext>();
        var assembler = Substitute.For<IResourceAssembler<InstanceStorageSettingsDto, InstanceStorageSettingsDto>>();
        var settings = new InstanceStorageSettingsDto
        {
            Provider = StorageProviders.Local,
            DefaultMaxUploadBytes = 4096,
            DefaultTenantQuotaBytes = 8192
        };
        var halResource = new HalResource<InstanceStorageSettingsDto>(settings);
        adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        instanceStorageQuery.QueryAsync(Arg.Any<GetInstanceStorageSettingsQuery>(), Arg.Any<CancellationToken>())
            .Returns(settings);
        assembler.ToResource(settings, Arg.Any<HttpContext>()).Returns(halResource);
        var controller = CreateController(adminContext, storageSettingsAssembler: assembler, instanceStorageQuery: instanceStorageQuery);

        var result = await controller.GetStorageSettings(CancellationToken.None);

        var ok = result.Result as OkObjectResult;
        await Assert.That(ok).IsNotNull();
        await Assert.That(ok!.Value).IsEqualTo(halResource);
    }

    [Test]
    public async Task TestStorageConnection_WhenInstanceAdmin_ReturnsProviderStatus()
    {
        Guid actor = Guid.CreateVersion7();
        var testStorageHandler = Substitute.For<IQueryHandler<TestInstanceStorageProviderQuery, InstanceStorageProviderStatusDto>>();
        var adminContext = Substitute.For<IAdminContext>();
        adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        testStorageHandler.QueryAsync(
                Arg.Is<TestInstanceStorageProviderQuery>(query => query != null && query.UserId == actor), Arg.Any<CancellationToken>())
            .Returns(new InstanceStorageProviderStatusDto
            {
                Provider = StorageProviders.Local,
                IsAvailable = true,
                SupportsServerSideStreaming = true,
                SupportsBrowserDirectUpload = false
            });
        var controller = CreateController(adminContext, testStorageHandler: testStorageHandler, actor: actor);

        var result = await controller.TestStorageConnection(CancellationToken.None);

        var ok = result.Result as OkObjectResult;
        await Assert.That(ok).IsNotNull();
        var status = ok!.Value as InstanceStorageProviderStatusDto;
        await Assert.That(status).IsNotNull();
        await Assert.That(status!.Provider).IsEqualTo(StorageProviders.Local);
        await Assert.That(status.IsAvailable).IsTrue();
        await Assert.That(status.SupportsServerSideStreaming).IsTrue();
        await Assert.That(status.SupportsBrowserDirectUpload).IsFalse();
    }

    [Test]
    [Arguments(true, StatusCodes.Status401Unauthorized)]
    [Arguments(false, StatusCodes.Status403Forbidden)]
    public async Task TestStorageConnection_RequiresBothIdentityAndInstanceAdministration(bool isAdmin, int expectedStatus)
    {
        var handler = Substitute.For<IQueryHandler<TestInstanceStorageProviderQuery, InstanceStorageProviderStatusDto>>();
        var adminContext = Substitute.For<IAdminContext>();
        adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(isAdmin);
        var controller = CreateController(adminContext, testStorageHandler: handler,
            actor: isAdmin ? null : Guid.CreateVersion7());

        var result = await controller.TestStorageConnection(CancellationToken.None);

        await Assert.That((result.Result as ObjectResult)?.StatusCode).IsEqualTo(expectedStatus);
        await handler.DidNotReceive().QueryAsync(Arg.Any<TestInstanceStorageProviderQuery>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RecalculateStorageUsage_WhenInstanceAdmin_ReturnsUsageSummary()
    {
        Guid actor = Guid.CreateVersion7();
        var recalculateStorageHandler = Substitute.For<ICommandHandler<RecalculateInstanceStorageUsageCommand, InstanceStorageUsageDto>>();
        var adminContext = Substitute.For<IAdminContext>();
        adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(true);
        recalculateStorageHandler.ExecuteAsync(Arg.Any<RecalculateInstanceStorageUsageCommand>(), Arg.Any<CancellationToken>())
            .Returns(new InstanceStorageUsageDto
            {
                UsedBytes = 4096,
                ReservedBytes = 1024,
                ObjectCount = 2
            });
        var controller = CreateController(adminContext, recalculateStorageHandler: recalculateStorageHandler, actor: actor);

        var result = await controller.RecalculateStorageUsage(CancellationToken.None);

        var ok = result.Result as OkObjectResult;
        await Assert.That(ok).IsNotNull();
        var usage = ok!.Value as InstanceStorageUsageDto;
        await Assert.That(usage).IsNotNull();
        await Assert.That(usage!.UsedBytes).IsEqualTo(4096);
        await Assert.That(usage.ReservedBytes).IsEqualTo(1024);
        await Assert.That(usage.ObjectCount).IsEqualTo(2);
        await recalculateStorageHandler.Received(1).ExecuteAsync(
            Arg.Is<RecalculateInstanceStorageUsageCommand>(command => command != null && command.UserId == actor),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RecalculateStorageUsage_WhenNotInstanceAdmin_ReturnsForbidden()
    {
        var recalculateStorageHandler = Substitute.For<ICommandHandler<RecalculateInstanceStorageUsageCommand, InstanceStorageUsageDto>>();
        var adminContext = Substitute.For<IAdminContext>();
        adminContext.IsInstanceAdminAsync(Arg.Any<CancellationToken>()).Returns(false);
        var controller = CreateController(adminContext, recalculateStorageHandler: recalculateStorageHandler);

        var result = await controller.RecalculateStorageUsage(CancellationToken.None);

        var objectResult = result.Result as ObjectResult;
        await Assert.That(objectResult).IsNotNull();
        await Assert.That(objectResult!.StatusCode).IsEqualTo(StatusCodes.Status403Forbidden);
        await recalculateStorageHandler.DidNotReceive().ExecuteAsync(Arg.Any<RecalculateInstanceStorageUsageCommand>(), Arg.Any<CancellationToken>());
    }

    private InstanceStorageSettingsController CreateController(
        IAdminContext adminContext,
        IResourceAssembler<InstanceStorageSettingsDto, InstanceStorageSettingsDto>? storageSettingsAssembler = null,
        IQueryHandler<GetInstanceStorageSettingsQuery, InstanceStorageSettingsDto>? instanceStorageQuery = null,
        ICommandHandler<UpdateInstanceStorageSettingsCommand, BaseCommandResponse<Guid>>? updateStorageHandler = null,
        IQueryHandler<TestInstanceStorageProviderQuery, InstanceStorageProviderStatusDto>? testStorageHandler = null,
        ICommandHandler<RecalculateInstanceStorageUsageCommand, InstanceStorageUsageDto>? recalculateStorageHandler = null,
        Guid? actor = null)
    {
        var setupSecretProvider = Substitute.For<ISetupSecretProvider>();
        setupSecretProvider.IsSetupModeActive.Returns(false);
        return new InstanceStorageSettingsController(
            identity.Query,
            storageSettingsAssembler ?? Substitute.For<IResourceAssembler<InstanceStorageSettingsDto, InstanceStorageSettingsDto>>(),
            instanceStorageQuery ?? Substitute.For<IQueryHandler<GetInstanceStorageSettingsQuery, InstanceStorageSettingsDto>>(),
            updateStorageHandler ?? Substitute.For<ICommandHandler<UpdateInstanceStorageSettingsCommand, BaseCommandResponse<Guid>>>(),
            testStorageHandler ?? Substitute.For<IQueryHandler<TestInstanceStorageProviderQuery, InstanceStorageProviderStatusDto>>(),
            Substitute.For<IQueryHandler<TestInstanceStorageProviderDuringSetupQuery, InstanceStorageProviderStatusDto>>(),
            recalculateStorageHandler ?? Substitute.For<ICommandHandler<RecalculateInstanceStorageUsageCommand, InstanceStorageUsageDto>>(),
            Substitute.For<ICommandHandler<RecalculateInstanceStorageUsageDuringSetupCommand, InstanceStorageUsageDto>>(),
            adminContext,
            setupSecretProvider)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = actor.HasValue
                        ? new ClaimsPrincipal(new ClaimsIdentity(
                            [new Claim(ClaimTypes.NameIdentifier, actor.Value.ToString("D"))], "ControllerFixture"))
                        : new ClaimsPrincipal()
                }
            }
        };
    }
}
