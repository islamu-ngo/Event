using Explore.Blazor.Client.Models.Events;

namespace Explore.Blazor.Client.Tests.Services;

public partial class EventServiceTests
{
    #region CreateEventAsync Tests

    [Test]
    public async Task CreateEventAsync_ReturnsSuccess_WhenValid()
    {
        // Arrange
        var createDto = ComponentDataBuilder.CreateEventRequest.Generate();
        var expectedId = Guid.NewGuid();
        var expectedResponse = ComponentDataBuilder.SuccessResponse(expectedId);

        _apiClient.CreateEventAsync(Arg.Any<CreateEventDraftRequestDto>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
        .Returns(expectedResponse);

        // Act
        var result = await _service.CreateEventAsync(createDto);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Success).IsTrue();
        await Assert.That(result.Id).IsEqualTo(expectedId);
    }

    [Test]
    public async Task CreateEventAsync_ReturnsNull_WhenApiThrowsException()
    {
        // Arrange
        var createDto = ComponentDataBuilder.CreateEventRequest.Generate();
        _apiClient.CreateEventAsync(Arg.Any<CreateEventDraftRequestDto>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
        .ThrowsAsync(CreateApiException("Bad Request", 400, "Validation failed"));

        // Act
        var result = await _service.CreateEventAsync(createDto);

        // Assert - Service propagates the exception, returns null
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task CreateEventAsync_CallsApiWithCorrectDto()
    {
        // Arrange
        var createDto = ComponentDataBuilder.CreateEventRequest.Generate();
        var expectedResponse = ComponentDataBuilder.SuccessResponse();
        _apiClient.CreateEventAsync(Arg.Any<CreateEventDraftRequestDto>(), Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
        .Returns(expectedResponse);

        // Act
        await _service.CreateEventAsync(createDto);

        // Assert
        await _apiClient.Received(1).CreateEventAsync(createDto, Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task CreateEventAsync_NormalizesNullableCollectionsBeforeCallingApi()
    {
        // Arrange
        var createDto = ComponentDataBuilder.CreateEventRequest.Generate();
        CreateEventDraftRequestDto? capturedRequest = null;
        _apiClient.CreateEventAsync(
                Arg.Do<CreateEventDraftRequestDto>(request => capturedRequest = request),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(ComponentDataBuilder.SuccessResponse());

        // Act
        await _service.CreateEventAsync(createDto);

        // Assert
        await Assert.That(capturedRequest).IsNotNull();
        await Assert.That(capturedRequest!.CategoryIds).IsNotNull();
        await Assert.That(capturedRequest.TagIds).IsNotNull();
        await Assert.That(capturedRequest.Locations).IsNotNull();
        await Assert.That(capturedRequest.Sessions).IsNotNull();
        await Assert.That(capturedRequest.Days).IsNotNull();
        await Assert.That(capturedRequest.Rooms).IsNotNull();
        await Assert.That(capturedRequest.AgendaItems).IsNotNull();
    }

    [Test]
    public async Task CreateEventAsync_PropagatesValidationProblemDetailsForFieldMapping()
    {
        // Arrange
        var createDto = ComponentDataBuilder.CreateEventRequest.Generate();
        var exception = new ApiException<ValidationProblemDetails>(
            "Bad Request",
            400,
            string.Empty,
            new Dictionary<string, IEnumerable<string>>(),
            new ValidationProblemDetails
            {
                Errors = new Dictionary<string, ICollection<string>>
                {
                    ["Title"] = ["The Title field is required."]
                }
            },
            null);
        _apiClient.CreateEventAsync(
                Arg.Any<CreateEventDraftRequestDto>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(exception);

        // Act
        var action = async () => await _service.CreateEventAsync(createDto);

        // Assert
        await Assert.That(action).Throws<ApiException<ValidationProblemDetails>>();
    }

    [Test]
    public async Task CreateEventAsync_WithConcreteGeneratedClient_SendsIdempotencyKey()
    {
        // Arrange
        var createDto = ComponentDataBuilder.CreateEventRequest.Generate();
        var idempotencyKey = Guid.NewGuid().ToString("N");
        using var handler = new CapturingHandler("""
            {"id":"11111111-1111-1111-1111-111111111111","success":true,"message":"Event created successfully."}
            """);
        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://example.test/")
        };
        var lifecycleClient = new EventLifecycleClient(httpClient);
        var service = new EventService(
            Substitute.For<IEventClient>(),
            lifecycleClient,
            Substitute.For<IEventManagementReadClient>(),
            Substitute.For<IEventParticipationClient>(),
            Substitute.For<IEventPublicActionClient>(),
            _logger);

        // Act
        var result = await service.CreateEventAsync(createDto, idempotencyKey);

        // Assert
        await Assert.That(result?.Success).IsTrue();
        IEnumerable<string>? values = null;
        var hasIdempotencyHeader = handler.LastRequest?.Headers.TryGetValues("Idempotency-Key", out values) == true;
        await Assert.That(hasIdempotencyHeader).IsTrue();
        await Assert.That(values!.Single()).IsEqualTo(idempotencyKey);
    }

    #endregion

    #region PublishEventAsync Tests

    [Test]
    public async Task PublishEventAsync_ReturnsSuccess_WhenApiSucceeds()
    {
        // Arrange
        var eventId = Guid.NewGuid();
        var concurrencyStamp = Guid.NewGuid();
        var expectedResponse = ComponentDataBuilder.SuccessResponse(eventId);

        _apiClient.PublishEventAsync(
                Arg.Any<Guid>(),
                Arg.Any<PublishEventRequestDto>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(expectedResponse);

        // Act
        var result = await _service.PublishEventAsync(eventId, concurrencyStamp);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Success).IsTrue();
        await Assert.That(result.Id).IsEqualTo(eventId);
    }

    [Test]
    public async Task PublishEventAsync_SendsExpectedConcurrencyStamp()
    {
        // Arrange
        var eventId = Guid.NewGuid();
        var concurrencyStamp = Guid.NewGuid();
        var expectedResponse = ComponentDataBuilder.SuccessResponse(eventId);

        _apiClient.PublishEventAsync(
                Arg.Any<Guid>(),
                Arg.Any<PublishEventRequestDto>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(expectedResponse);

        // Act
        await _service.PublishEventAsync(eventId, concurrencyStamp);

        // Assert
        await _apiClient.Received(1).PublishEventAsync(
            eventId,
            Arg.Is<PublishEventRequestDto>(request => request.ExpectedConcurrencyStamp == concurrencyStamp),
            Arg.Any<string?>(),
            Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task PublishEventAsync_ReturnsCommandResponse_WhenApiRejectsPublish()
    {
        // Arrange
        var eventId = Guid.NewGuid();
        var concurrencyStamp = Guid.NewGuid();
        var rejectedResponse = new BaseCommandResponseOfGuid
        {
            Success = false,
            Id = eventId,
            FailureCode = "event_publish_concurrency_conflict",
            Errors = ["Refresh the event and try publishing again."]
        };

        _apiClient.PublishEventAsync(
                Arg.Any<Guid>(),
                Arg.Any<PublishEventRequestDto>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException<BaseCommandResponseOfGuid>(
                "Conflict",
                409,
                string.Empty,
                new Dictionary<string, IEnumerable<string>>(),
                rejectedResponse,
                null));

        // Act
        var result = await _service.PublishEventAsync(eventId, concurrencyStamp);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Success).IsFalse();
        await Assert.That(result.FailureCode).IsEqualTo("event_publish_concurrency_conflict");
    }

    [Test]
    public async Task PublishEventAsync_ReturnsNull_WhenApiThrowsUnexpectedException()
    {
        // Arrange
        _apiClient.PublishEventAsync(
                Arg.Any<Guid>(),
                Arg.Any<PublishEventRequestDto>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(CreateApiException("Server Error", 500));

        // Act
        var result = await _service.PublishEventAsync(Guid.NewGuid(), Guid.NewGuid());

        // Assert
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task PublishEventAsync_PassesCancellationToken()
    {
        // Arrange
        using var cancellationTokenSource = new CancellationTokenSource();
        var eventId = Guid.NewGuid();
        var expectedResponse = ComponentDataBuilder.SuccessResponse(eventId);

        _apiClient.PublishEventAsync(
                Arg.Any<Guid>(),
                Arg.Any<PublishEventRequestDto>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(expectedResponse);

        // Act
        await _service.PublishEventAsync(eventId, Guid.NewGuid(), cancellationTokenSource.Token);

        // Assert
        await _apiClient.Received(1).PublishEventAsync(
            eventId,
            Arg.Any<PublishEventRequestDto>(),
            Arg.Any<string?>(),
            Arg.Any<string?>(),
            cancellationTokenSource.Token);
    }

    #endregion


    #region UpdateEventAsync Tests

    [Test]
    public async Task UpdateEventAsync_ReturnsSuccess_WhenValid()
    {
        // Arrange
        var eventId = Guid.NewGuid();
        var updateDto = new EventDraftEditModel
        {
            ExpectedConcurrencyStamp = Guid.NewGuid(),
            Title = "Updated Title"
        };
        var expectedResponse = ComponentDataBuilder.SuccessResponse(eventId);

        _apiClient.UpdateEventAsync(
                Arg.Any<Guid>(),
                Arg.Any<UpdateEventDto>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(expectedResponse);

        // Act
        var result = await _service.UpdateEventAsync(eventId, updateDto);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Success).IsTrue();
        await Assert.That(result.Id).IsEqualTo(eventId);
    }

    [Test]
    public async Task UpdateEventAsync_ReturnsNull_WhenApiThrowsException()
    {
        // Arrange
        var eventId = Guid.NewGuid();
        var updateDto = new EventDraftEditModel
        {
            ExpectedConcurrencyStamp = Guid.NewGuid(),
            Title = "Updated Title"
        };
        _apiClient.UpdateEventAsync(
                Arg.Any<Guid>(),
                Arg.Any<UpdateEventDto>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(CreateApiException("Not Found", 404));

        // Act
        var result = await _service.UpdateEventAsync(eventId, updateDto);

        // Assert - Service propagates the exception, returns null
        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task UpdateEventAsync_CallsApiWithCorrectParameters()
    {
        // Arrange
        var eventId = new Guid("d415b43c-3f93-4b68-9a2d-59021d838e11");
        var concurrencyStamp = Guid.NewGuid();
        var updateDto = new EventDraftEditModel
        {
            ExpectedConcurrencyStamp = concurrencyStamp,
            Title = "Test Title"
        };
        var expectedResponse = ComponentDataBuilder.SuccessResponse(eventId);
        UpdateEventDto? capturedUpdate = null;
        string? capturedIfMatch = null;
        _apiClient.UpdateEventAsync(
                Arg.Any<Guid>(),
                Arg.Do<UpdateEventDto>(dto => capturedUpdate = dto),
                Arg.Do<string?>(value => capturedIfMatch = value),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(expectedResponse);

        // Act
        await _service.UpdateEventAsync(eventId, updateDto);

        await _apiClient.Received(1).UpdateEventAsync(
            eventId,
            Arg.Any<UpdateEventDto>(),
            Arg.Any<string?>(),
            Arg.Any<string?>(),
            Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
        await Assert.That(capturedUpdate).IsNotNull();
        await Assert.That(capturedUpdate!.Title?.Value).IsEqualTo("Test Title");
        await Assert.That(capturedUpdate.Subtitle?.Value.HasValue).IsTrue();
        await Assert.That(capturedUpdate.FeaturedImage?.Value.HasValue).IsTrue();
        await Assert.That(capturedIfMatch).IsEqualTo($"\"{concurrencyStamp:D}\"");
    }

    [Test]
    public async Task UpdateEventAsync_WhenApiReturnsConflictProblem_ReturnsStaleDraftFailure()
    {
        // Arrange
        var eventId = Guid.NewGuid();
        var updateDto = new EventDraftEditModel
        {
            ExpectedConcurrencyStamp = Guid.NewGuid(),
            Title = "Updated Title"
        };
        var problemDetails = new ProblemDetails
        {
            Status = 409,
            Title = "Concurrency conflict",
            Detail = "The event draft changed since it was loaded. Refresh the event and try again."
        };

        _apiClient.UpdateEventAsync(
                Arg.Any<Guid>(),
                Arg.Any<UpdateEventDto>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new ApiException<ProblemDetails>(
                "Conflict",
                409,
                string.Empty,
                new Dictionary<string, IEnumerable<string>>(),
                problemDetails,
                null));

        // Act
        var result = await _service.UpdateEventAsync(eventId, updateDto);

        // Assert
        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Success).IsFalse();
        await Assert.That(result.FailureCode).IsEqualTo("event_concurrency_conflict");
        await Assert.That(result.Message).Contains("event draft changed");
    }

    #endregion

    private sealed class CapturingHandler(string responseBody) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.Created)
            {
                Content = new StringContent(responseBody, System.Text.Encoding.UTF8, "application/json")
            };

            return Task.FromResult(response);
        }
    }
}
