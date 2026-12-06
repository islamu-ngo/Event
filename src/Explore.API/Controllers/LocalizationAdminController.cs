using Asp.Versioning;
using Explore.API.Attributes;
using Explore.API.ExceptionHandling;
using Explore.API.Hateoas;
using Explore.Application.Contracts.Infrastructure;
using Explore.Application.DTOs.Localization;
using Explore.Application.Features.Localization.Requests.Commands;
using Explore.Application.Features.Localization.Requests.Queries;
using Explore.Application.Responses;
using Explore.Application.Contracts.Operations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Explore.API.Controllers;

[ApiVersion("0.1")]
[Route("api/admin/localization")]
[ApiController]
[Authorize]
[EndpointClassification(EndpointClass.Authenticated)]
[ApiSupport(ApiSupportLevel.Optional, ApiAudience.Operator, ApiContractOwners.PlatformOperations)]
public class LocalizationAdminController : ControllerBase
{
    private static readonly ApiValidationProblemDescriptor TestConnectionValidationProblem = new(
        "localizationTmsConnection",
        "Localization TMS connection validation failed",
        "Localization TMS connection test failed.");

    private static readonly ApiValidationProblemDescriptor GovernanceValidationProblem = new(
        "localizationGovernance",
        "Localization governance validation failed",
        "Localization governance update failed.");

    private static readonly ApiValidationProblemDescriptor ExportValidationProblem = new(
        "localizationExport",
        "Localization export validation failed",
        "Localization export from TMS failed.");

    private static readonly ApiValidationProblemDescriptor BundleImportValidationProblem = new(
        "localizationBundleImport",
        "Localization bundle import validation failed",
        "Localization bundle import failed.");

    private readonly IQueryHandler<TestTmsConnectionQuery, BaseCommandResponse<Guid>> _testConnectionQuery;
    private readonly IQueryHandler<GetLocalizationTmsApiKeyConfiguredQuery, bool> _apiKeyConfiguredQuery;
    private readonly IQueryHandler<ExportLocalizationBundleQuery, IReadOnlyDictionary<string, string>> _exportBundleQuery;
    private readonly ICommandHandler<UpdateLocalizationGovernanceCommand, BaseCommandResponse<Guid>> _updateGovernanceCommand;
    private readonly ICommandHandler<ImportLocalizationBundleCommand, BaseCommandResponse<Guid>> _importBundleCommand;
    private readonly ICommandHandler<ExportFromTmsCommand, BaseCommandResponse<Guid>> _exportFromTmsCommand;
    private readonly ITranslationConfigResolver _configResolver;
    private readonly IBundleFileWriter _bundleFileWriter;

    public LocalizationAdminController(
        IQueryHandler<TestTmsConnectionQuery, BaseCommandResponse<Guid>> testConnectionQuery,
        IQueryHandler<GetLocalizationTmsApiKeyConfiguredQuery, bool> apiKeyConfiguredQuery,
        IQueryHandler<ExportLocalizationBundleQuery, IReadOnlyDictionary<string, string>> exportBundleQuery,
        ICommandHandler<UpdateLocalizationGovernanceCommand, BaseCommandResponse<Guid>> updateGovernanceCommand,
        ICommandHandler<ImportLocalizationBundleCommand, BaseCommandResponse<Guid>> importBundleCommand,
        ICommandHandler<ExportFromTmsCommand, BaseCommandResponse<Guid>> exportFromTmsCommand,
        ITranslationConfigResolver configResolver,
        IBundleFileWriter bundleFileWriter)
    {
        _testConnectionQuery = testConnectionQuery;
        _apiKeyConfiguredQuery = apiKeyConfiguredQuery;
        _exportBundleQuery = exportBundleQuery;
        _updateGovernanceCommand = updateGovernanceCommand;
        _importBundleCommand = importBundleCommand;
        _exportFromTmsCommand = exportFromTmsCommand;
        _configResolver = configResolver;
        _bundleFileWriter = bundleFileWriter;
    }

    /// <summary>
    /// Test connection to the configured TMS provider.
    /// </summary>
    [HttpPost("test-connection", Name = RouteNames.TestLocalizationTmsConnection)]
    [EndpointSummary("Test TMS Connection")]
    [EndpointDescription("Verifies that the configured Translation Management System (Tolgee/Weblate) is reachable.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult> TestConnection(CancellationToken cancellationToken = default)
    {
        var result = await _testConnectionQuery.QueryAsync(new TestTmsConnectionQuery(), cancellationToken);

        if (result.IsSuccess)
            return Ok(result);

        return this.ToCommandValidationProblem(result, TestConnectionValidationProblem);
    }

    /// <summary>
    /// Get current localization configuration.
    /// </summary>
    [HttpGet("configuration", Name = RouteNames.GetLocalizationConfiguration)]
    [EndpointSummary("Get Localization Configuration")]
    [EndpointDescription("Returns the current TMS provider settings and connection status.")]
    [ProducesResponseType(typeof(LocalizationConfigDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<LocalizationConfigDto>> GetConfiguration(CancellationToken cancellationToken = default)
    {
        var config = await _configResolver.ResolveAsync(cancellationToken);

        var dto = new LocalizationConfigDto
        {
            DefaultLanguage = config.DefaultLanguage,
            TmsProvider = config.Provider.ToString(),
            TmsApiUrl = config.ApiUrl,
            TmsProjectId = config.ProjectId,
            TmsComponent = config.Component,
            EnabledLanguages = config.EnabledLanguages.ToList(),
            FallbackLanguage = config.FallbackLanguage,
            ClientPickerEnabled = config.ClientPickerEnabled,
            ForceOfflineMode = config.ForceOfflineMode,
            TmsApiKeyConfigured = await _apiKeyConfiguredQuery.QueryAsync(
                new GetLocalizationTmsApiKeyConfiguredQuery(),
                cancellationToken),
        };

        return Ok(dto);
    }

    /// <summary>
    /// Probes the writable bundle path for health — directory existence and write permission.
    /// </summary>
    [HttpGet("bundle-health", Name = RouteNames.CheckLocalizationBundleHealth)]
    [EndpointSummary("Check Bundle Path Health")]
    [EndpointDescription("Reports whether the offline bundle target directory is writable. Admin UI surfaces this as a health banner.")]
    [ProducesResponseType(typeof(WritablePathHealth), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<WritablePathHealth>> GetBundlePathHealth(CancellationToken cancellationToken = default)
    {
        var health = await _bundleFileWriter.CheckHealthAsync(cancellationToken);
        return Ok(health);
    }

    /// <summary>
    /// Update localization governance settings (TMS provider, enabled languages, kill-switches, fallback language).
    /// </summary>
    [HttpPatch("governance", Name = RouteNames.UpdateLocalizationGovernance)]
    [EndpointSummary("Update Localization Governance")]
    [EndpointDescription("Persists TMS provider configuration, enabled languages, fallback language, and kill-switches.")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> UpdateGovernance(
        [FromBody] UpdateLocalizationGovernanceDto dto,
        CancellationToken cancellationToken = default)
    {
        var result = await _updateGovernanceCommand.ExecuteAsync(
            new UpdateLocalizationGovernanceCommand { Dto = dto },
            cancellationToken);

        if (result.IsSuccess)
            return Ok(result);

        return this.ToCommandValidationProblem(result, GovernanceValidationProblem);
    }

    [HttpGet("bundle", Name = RouteNames.ExportLocalizationBundle)]
    [EndpointSummary("Export Static Localization Bundle")]
    [EndpointDescription("Returns the merged static bundle for the requested language without calling a live TMS provider.")]
    [ProducesResponseType(typeof(IReadOnlyDictionary<string, string>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyDictionary<string, string>>> ExportBundle(
        [FromQuery] string languageCode,
        CancellationToken cancellationToken = default)
    {
        var translations = await _exportBundleQuery.QueryAsync(
            new ExportLocalizationBundleQuery { LanguageCode = languageCode },
            cancellationToken);

        return Ok(translations);
    }

    [HttpPost("bundle", Name = RouteNames.ImportLocalizationBundle)]
    [RequestSizeLimit(Explore.Domain.Common.Localization.LocalizationBundlePolicy.MaximumBytes + 1024)]
    [EndpointSummary("Import Static Localization Bundle")]
    [EndpointDescription("Validates and writes a flat static localization bundle, then invalidates translation caches.")]
    [ProducesResponseType(typeof(BaseCommandResponse<Guid>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<BaseCommandResponse<Guid>>> ImportBundle(
        [FromBody] ImportLocalizationBundleDto dto,
        CancellationToken cancellationToken = default)
    {
        var result = await _importBundleCommand.ExecuteAsync(
            new ImportLocalizationBundleCommand { Dto = dto },
            cancellationToken);

        if (result.IsSuccess)
            return Ok(result);

        return this.ToCommandValidationProblem(result, BundleImportValidationProblem);
    }

    /// <summary>
    /// Export translations from TMS for a specific language.
    /// </summary>
    [HttpPost("export-from-tms", Name = RouteNames.ExportLocalizationFromTms)]
    [EndpointSummary("Export Translations from TMS")]
    [EndpointDescription("Pulls translations from the connected TMS for the specified language and refreshes the cache.")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult> ExportFromTms(
        [FromQuery] string languageCode,
        CancellationToken cancellationToken = default)
    {
        var result = await _exportFromTmsCommand.ExecuteAsync(
            new ExportFromTmsCommand { LanguageCode = languageCode },
            cancellationToken);

        if (result.IsSuccess)
            return Ok(result);

        return this.ToCommandValidationProblem(result, ExportValidationProblem);
    }

}
