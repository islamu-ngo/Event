using System.Net;
using Event.Api.IntegrationTests.Fixtures;
using TUnit.Assertions;
using TUnit.Core;

namespace Event.Api.IntegrationTests.Features;

[ClassDataSource<ApiTestFixture>]
public sealed class EventMultiTagFilterTests(ApiTestFixture fixture)
{
    [Test]
    public async Task GetEvents_WithMultiTagFilters_ShouldReturnOk()
    {
        // Arrange
        var tag1 = Guid.CreateVersion7();
        var tag2 = Guid.CreateVersion7();
        var url = $"/api/event?includedTagIds={tag1}&includedTagIds={tag2}&inclusionMode=and&excludedTagIds={Guid.CreateVersion7()}&exclusionMode=or";

        // Act
        using var response = await fixture.Client.GetAsync(url);

        // Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async Task GetEvents_WithIncludedTags_OrMode_ShouldReturnOk()
    {
        // Arrange
        var tag1 = Guid.CreateVersion7();
        var url = $"/api/event?includedTagIds={tag1}&inclusionMode=or";

        // Act
        using var response = await fixture.Client.GetAsync(url);

        // Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }

    [Test]
    public async Task GetEvents_WithExcludedTags_AndMode_ShouldReturnOk()
    {
        // Arrange
        var tag1 = Guid.CreateVersion7();
        var url = $"/api/event?excludedTagIds={tag1}&exclusionMode=and";

        // Act
        using var response = await fixture.Client.GetAsync(url);

        // Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
    }
}
