using Event.Api.IntegrationTests.Fixtures;
using System.Net;
using Explore.Domain;

namespace Event.Api.IntegrationTests.Features;

public sealed partial class NativeEventDayHttpTests
{
    [Test]
    public async Task ConcurrentPatches_WithTheSameStamp_KeepOneDurableWinner()
    {
        await using var factory = await DayFactory.CreateAsync();
        using var owner = factory.Client(factory.OwnerId);
        var before = await DetailAsync(owner, factory.PublicDayId);
        var stamp = before.GetProperty("concurrencyStamp").GetGuid();
        factory.DayReads.Enabled = true;
        var first = PatchAsync(owner, factory.PublicDayId, new { sortOrder = new { value = 7 } }, $"\"{stamp}\"");
        var second = PatchAsync(owner, factory.PublicDayId, new { sortOrder = new { value = 9 } }, $"\"{stamp}\"");
        var responses = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            await Assert.That(factory.DayReads.Arrivals).IsEqualTo(2);
            await Assert.That(responses.Select(response => response.StatusCode))
                .IsEquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict });
            await ProblemAsync(responses.Single(response => response.StatusCode == HttpStatusCode.Conflict), HttpStatusCode.Conflict);
            var after = await DetailAsync(owner, factory.PublicDayId);
            await Assert.That(after.GetProperty("sortOrder").GetInt32()).IsEqualTo(responses[0].IsSuccessStatusCode ? 7 : 9);
            await Assert.That(after.GetProperty("concurrencyStamp").GetGuid()).IsNotEqualTo(stamp);
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }
    }

    private sealed partial class DayFactory
    {
        public ConcurrentReadBarrier<EventDay> DayReads { get; } = new();
    }
}
