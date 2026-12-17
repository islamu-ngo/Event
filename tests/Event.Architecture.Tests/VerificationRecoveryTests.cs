using Explore.AssuranceAudit.Verification;

namespace Event.Architecture.Tests;

[Category("Governance")]
public sealed class VerificationRecoveryTests
{
    [Test]
    public async Task APartialReceiptCannotBePromotedByFinalization()
    {
        var evidence = new VerificationEvidence("reviewed", "expected");
        await Assert.That(evidence.Confirms(1, 3, "other", null)).IsFalse();
        await Assert.That(evidence.Confirms(2, 3, new string('a', 64), 2)).IsFalse();
        await Assert.That(evidence.Confirms(2, 3, null, 3)).IsFalse();
    }

    [Test]
    public async Task StartingWithoutAChildWitnessNeverBecomesPending()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var journal = new VerificationRecovery(directory, "fixture");
            journal.Begin(0, ["build"]);
            var recovered = new VerificationRecovery(directory, "fixture");
            await Assert.That(recovered.Status(0, out _)).IsEqualTo("interrupted");
            await Assert.That(() => recovered.Begin(0, ["build"])).Throws<IOException>();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ReconcileAnUnknownStartCleansOnlyTheOwnedScratchWithoutReplay()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var journal = new VerificationRecovery(directory, "fixture");
            string scratch = journal.Begin(0, ["build"]).Results;
            Directory.CreateDirectory(scratch);
            string other = Directory.CreateDirectory(Path.Combine(directory, "results-other")).FullName;
            await Assert.That(journal.Recover(0, [])).IsEqualTo(-1);
            await Assert.That(Directory.Exists(scratch)).IsFalse();
            await Assert.That(Directory.Exists(other)).IsTrue();
            await Assert.That(journal.Status(0, out _)).IsEqualTo("interrupted");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task SixSettledStepsCanBeSealedTwiceWithoutASeventhStart()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var journal = new VerificationRecovery(directory, "fixture");
            File.WriteAllText(Path.Combine(directory, "plan.json"), "fixture");
            using var child = System.Diagnostics.Process.GetCurrentProcess();
            for (int step = 0; step < 6; step++)
            {
                var attempt = journal.Begin(step, ["check"]);
                attempt.Running(child);
                attempt.Complete("passed", 0, "binary");
            }
            journal.Seal();
            string seal = File.ReadAllText(Path.Combine(directory, "seal"));
            new VerificationRecovery(directory, "fixture").Seal();
            await Assert.That(File.ReadAllText(Path.Combine(directory, "seal"))).IsEqualTo(seal);
            await Assert.That(Directory.GetFiles(directory, "*.starting")).Count().IsEqualTo(6);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    [Arguments("pending pending pending pending pending pending", 0)]
    [Arguments("passed passed pending pending pending pending", 2)]
    [Arguments("passed failed pending pending pending pending", -1)]
    [Arguments("passed passed interrupted pending pending pending", -1)]
    [Arguments("passed failed interrupted pending pending pending", -1)]
    public async Task RecoverySelectsOnlyTheFirstNeverStartedStep(string queue, int expected)
    {
        int next = VerificationRecovery.Next(
            queue.Split(' '), expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: true);

        await Assert.That(next).IsEqualTo(expected);
    }

    [Test]
    [Arguments("starting")]
    [Arguments("running")]
    public async Task UnreconciledAttemptBlocksReplayAndLaterLaunches(string activeState)
    {
        int next = VerificationRecovery.Next(
            ["passed", "passed", activeState, "pending", "pending", "pending"],
            expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: true);

        await Assert.That(next).IsEqualTo(-1);
    }

    [Test]
    public async Task IncompleteCleanupBlocksAnOtherwiseEligibleLaunch()
    {
        int next = VerificationRecovery.Next(
            ["passed", "passed", "passed", "pending", "pending", "pending"],
            expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: false);

        await Assert.That(next).IsEqualTo(-1);
    }

    [Test]
    public async Task ChangedInputsBlockRecoveryEvenWhenTheGenerationMatches()
    {
        int next = VerificationRecovery.Next(
            ["passed", "passed", "passed", "pending", "pending", "pending"],
            expectedGeneration: 7, currentGeneration: 7,
            sameInputs: false, liveOwner: false, cleanupComplete: true);

        await Assert.That(next).IsEqualTo(-1);
    }

    [Test]
    public async Task SecondContenderCannotLaunchWhileTheFirstOwnsTheSlotOrAfterItsReceiptAdvances()
    {
        string[] observedQueue = ["passed", "passed", "passed", "pending", "pending", "pending"];
        int first = VerificationRecovery.Next(
            observedQueue, expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: true);
        int secondWhileOwned = VerificationRecovery.Next(
            observedQueue, expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: true, cleanupComplete: true);

        string[] advancedQueue = ["passed", "passed", "passed", "passed", "pending", "pending"];
        int secondAfterRelease = VerificationRecovery.Next(
            advancedQueue, expectedGeneration: 7, currentGeneration: 8,
            sameInputs: true, liveOwner: false, cleanupComplete: true);
        int refreshed = VerificationRecovery.Next(
            advancedQueue, expectedGeneration: 8, currentGeneration: 8,
            sameInputs: true, liveOwner: false, cleanupComplete: true);

        await Assert.That(first).IsEqualTo(3);
        await Assert.That(secondWhileOwned).IsEqualTo(-1);
        await Assert.That(secondAfterRelease).IsEqualTo(-1);
        await Assert.That(refreshed).IsEqualTo(4);
    }

    [Test]
    [Arguments("passed pending passed pending pending pending")]
    [Arguments("passed pending failed pending pending pending")]
    [Arguments("passed pending interrupted pending pending pending")]
    [Arguments("passed pending starting pending pending pending")]
    [Arguments("passed pending unknown pending pending pending")]
    public async Task MalformedQueueCannotLaunchEvenItsFirstPendingStep(string queue)
    {
        int next = VerificationRecovery.Next(
            queue.Split(' '), expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: true);

        await Assert.That(next).IsEqualTo(-1);
    }

    [Test]
    public async Task FullyAttemptedQueueCannotReplayAnyStep()
    {
        int next = VerificationRecovery.Next(
            ["passed", "failed", "interrupted", "passed", "failed", "passed"],
            expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: true);

        await Assert.That(next).IsEqualTo(-1);
    }
}
