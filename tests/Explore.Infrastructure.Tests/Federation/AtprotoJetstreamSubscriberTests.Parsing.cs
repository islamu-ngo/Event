using System.Text.Json;
using CarpaNet;
using CarpaNet.Jetstream;
using Explore.Infrastructure.Services.Federation;

namespace Explore.Infrastructure.Tests.Federation;

public sealed partial class AtprotoJetstreamSubscriberTests
{
    [Test]
    public async Task Parser_InvalidCidIsQuarantinedWithoutThrowing()
    {
        JetstreamV2Event envelope = EventEnvelope(101);
        envelope.Commit!.Cid = "not-a-cid";

        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            envelope,
            100,
            [AllowedDid],
            ObservedAt);

        await Assert.That(outcome.Record).IsNull();
        await Assert.That(outcome.Quarantine!.ReasonCode).IsEqualTo("invalid_record_cid");
    }

    [Test]
    public async Task Parser_EmptyDidFilterAcceptsOtherwiseValidPublicRecord()
    {
        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            EventEnvelope(101),
            100,
            [],
            ObservedAt);

        await Assert.That(outcome.Record).IsNotNull();
        await Assert.That(outcome.Quarantine).IsNull();
    }

    [Test]
    [Arguments(JetstreamV2EventKind.Identity)]
    [Arguments(JetstreamV2EventKind.Account)]
    [Arguments(JetstreamV2EventKind.Sync)]
    public async Task Parser_NonCommitKindsAreIgnoredWithoutQuarantineEvidence(JetstreamV2EventKind kind)
    {
        // Collection filters never suppress these, so quarantining them would fill the table with the
        // whole network's identity churn.
        var envelope = new JetstreamV2Event
        {
            Did = AllowedDid,
            Seq = 101,
            TimeUs = BaseTimeUs + 101,
            Kind = kind
        };

        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            envelope,
            100,
            [AllowedDid],
            ObservedAt);

        await Assert.That(outcome.Ignored).IsTrue();
        await Assert.That(outcome.Record).IsNull();
        await Assert.That(outcome.Quarantine).IsNull();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Parser_AccountEventIsPurgeOnlyWhenDeactivated(bool active)
    {
        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            AccountEnvelope(101, active, active ? "active" : "deactivated"),
            100,
            [AllowedDid],
            ObservedAt);

        await Assert.That(outcome.AccountPurge is null).IsEqualTo(active);
        await Assert.That(outcome.Ignored).IsEqualTo(active);
        await Assert.That(outcome.Quarantine).IsNull();
    }

    [Test]
    public async Task Parser_DeactivatedAccountOutsideCuratedAllowlistIsIgnored()
    {
        JetstreamV2Event envelope = AccountEnvelope(101, active: false, status: "deleted");
        envelope.Did = "did:plc:someone-else";

        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            envelope,
            100,
            [AllowedDid],
            ObservedAt);

        await Assert.That(outcome.Ignored).IsTrue();
        await Assert.That(outcome.AccountPurge).IsNull();
    }

    [Test]
    public async Task Parser_DeactivatedAccountInPublicModeIsPurgedForAnyDid()
    {
        // With no curated allowlist any deleted account may own records we ingested publicly.
        JetstreamV2Event envelope = AccountEnvelope(101, active: false, status: "deleted");
        envelope.Did = "did:plc:someone-else";

        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            envelope,
            100,
            [],
            ObservedAt);

        await Assert.That(outcome.AccountPurge!.Did).IsEqualTo("did:plc:someone-else");
    }

    [Test]
    public async Task Parser_MalformedDidOnAccountEventIsIgnoredNotPurged()
    {
        JetstreamV2Event envelope = AccountEnvelope(101, active: false, status: "deleted");
        envelope.Did = "not-a-did";

        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            envelope,
            100,
            [],
            ObservedAt);

        await Assert.That(outcome.Ignored).IsTrue();
        await Assert.That(outcome.AccountPurge).IsNull();
    }

    [Test]
    [Arguments(JetstreamV2EventKind.Identity)]
    [Arguments(JetstreamV2EventKind.Sync)]
    public async Task Parser_IdentityAndSyncNeverPurge(JetstreamV2EventKind kind)
    {
        var envelope = new JetstreamV2Event
        {
            Did = AllowedDid,
            Seq = 101,
            TimeUs = BaseTimeUs + 101,
            Kind = kind,
            Account = new JetstreamV2Account { Did = AllowedDid, Active = false, Status = "deleted" }
        };

        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            envelope,
            100,
            [AllowedDid],
            ObservedAt);

        await Assert.That(outcome.Ignored).IsTrue();
        await Assert.That(outcome.AccountPurge).IsNull();
    }

    [Test]
    public async Task Parser_QuarantinesWrongCollectionTypeSizeAndShapeWithoutRawPayload()
    {
        string oversized = new('x', AtprotoRecordSizeValidator.MaximumJsonBytes + 1);
        JetstreamV2Event[] invalid =
        [
            EventEnvelope(101, collection: "app.bsky.feed.post"),
            EventEnvelope(102, type: AtprotoJetstreamConstants.RsvpCollection),
            EventEnvelope(103, json: JsonSerializer.Serialize(new { type = AtprotoJetstreamConstants.EventCollection, name = oversized, createdAt = "2026-07-19T10:00:00Z" }).Replace("\"type\"", "\"$type\"", StringComparison.Ordinal)),
            EventEnvelope(104, json: "{\"$type\":\"community.lexicon.calendar.event\",\"createdAt\":\"2026-07-19T10:00:00Z\"}"),
            EventEnvelope(105)
        ];

        AtprotoJetstreamParsedEnvelope[] outcomes = invalid
            .Select((value, index) => AtprotoJetstreamEnvelopeParser.Parse(
                value,
                100,
                index == invalid.Length - 1 ? ["did:plc:another-owner"] : [AllowedDid],
                ObservedAt))
            .ToArray();

        await Assert.That(outcomes.All(outcome => outcome.Quarantine is not null)).IsTrue();
        await Assert.That(outcomes.Select(outcome => outcome.Quarantine!.ReasonCode))
            .IsEquivalentTo(["collection_not_allowed", "record_type_mismatch", "record_too_large", "invalid_record_shape", "did_not_allowed"]);
        await Assert.That(outcomes.All(outcome => outcome.Quarantine!.EnvelopeHash.Length == 64)).IsTrue();
        await Assert.That(outcomes[3].EventProjectionInvalidation).IsNotNull();
        await Assert.That(outcomes[3].EventProjectionInvalidation!.SourceVersion).IsEqualTo(BaseTimeUs + 104);
    }

    [Test]
    public async Task ParserMaterializesBoundedFieldsAndSelectsFirstSafeHttpsSource()
    {
        string json = """
            {
              "$type":"community.lexicon.calendar.event",
              "name":"Remote gathering",
              "description":"Public description",
              "createdAt":"2026-07-19T10:00:00Z",
              "startsAt":"2026-07-20T10:00:00Z",
              "endsAt":"2026-07-20T11:00:00Z",
              "mode":"community.lexicon.calendar.event#virtual",
              "status":"community.lexicon.calendar.event#scheduled",
              "rsvpExpected":true,
              "uris":[
                {"uri":"http://unsafe.example/event"},
                {"uri":"https://events.example/event"}
              ]
            }
            """;

        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            EventEnvelope(106, json: json),
            105,
            [AllowedDid],
            ObservedAt);

        await Assert.That(outcome.Quarantine).IsNull();
        await Assert.That(outcome.EventProjection!.Name).IsEqualTo("Remote gathering");
        await Assert.That(outcome.EventProjection.Mode).IsEqualTo("virtual");
        await Assert.That(outcome.EventProjection.Status).IsEqualTo("scheduled");
        await Assert.That(outcome.EventProjection.RsvpExpected).IsTrue();
        await Assert.That(outcome.EventProjection.SourceUrl).IsEqualTo("https://events.example/event");
        await Assert.That(outcome.EventProjection.SourceVersion).IsEqualTo(BaseTimeUs + 106);
        await Assert.That(outcome.Cursor).IsEqualTo(106);
    }

    [Test]
    public async Task Parser_AcceptsRsvpAndBuildsEventTombstoneWithDependencyIdentity()
    {
        string cid = ATCid.FromSha256Hash(new byte[32]).Value;
        string subject = "at://did:plc:event-owner/community.lexicon.calendar.event/3m-event";
        JetstreamV2Event rsvp = EventEnvelope(
            101,
            AtprotoJetstreamConstants.RsvpCollection,
            AtprotoJetstreamConstants.RsvpCollection,
            $$"""{"$type":"community.lexicon.calendar.rsvp","subject":{"uri":"{{subject}}","cid":"{{cid}}"},"status":"community.lexicon.calendar.rsvp#interested"}""");
        JetstreamV2Event tombstone = EventEnvelope(
            102,
            operation: JetstreamV2CommitOperation.Delete,
            record: null);

        AtprotoJetstreamParsedEnvelope rsvpOutcome = AtprotoJetstreamEnvelopeParser.Parse(rsvp, 100, [AllowedDid], ObservedAt);
        AtprotoJetstreamParsedEnvelope tombstoneOutcome = AtprotoJetstreamEnvelopeParser.Parse(tombstone, 101, [AllowedDid], ObservedAt);

        await Assert.That(rsvpOutcome.Record!.SubjectUri).IsEqualTo(subject);
        await Assert.That(rsvpOutcome.Record.SubjectCid).IsEqualTo(cid);
        await Assert.That(tombstoneOutcome.Record!.TombstonedAt).IsEqualTo(ObservedAt);
        await Assert.That(tombstoneOutcome.Record.RecordJson).IsNull();
    }

    [Test]
    public async Task Parser_NonPositiveSeqIsQuarantinedWithoutAdvancingTheCursor()
    {
        AtprotoJetstreamParsedEnvelope outcome = AtprotoJetstreamEnvelopeParser.Parse(
            EventEnvelope(0),
            0,
            [AllowedDid],
            ObservedAt);

        await Assert.That(outcome.Quarantine!.ReasonCode).IsEqualTo("invalid_cursor");
        await Assert.That(outcome.AdvanceCursor).IsFalse();
    }
}
