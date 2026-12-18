using Explore.AssuranceAudit.Verification;

namespace Event.Architecture.Tests;

[Category("Governance")]
public sealed class VerificationRecoveryTests
{
    private const string Fixture = "fixture";
    private const string Passed = "passed";
    private const string Pending = "pending";
    private const string Failed = "failed";
    private const string Interrupted = "interrupted";
    private const string FixtureBinary = "binary";

    /// <summary>EVENT-6909: a reaped child still has an observable exit, not an unknown launch.</summary>
    [Test]
    public async Task ReapedChildStillProvidesEvidenceAndAFastFailureReturnsItsExitCode()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var journal = new VerificationRecovery(directory.FullName, Fixture);
            string shell = OperatingSystem.IsWindows() ? "cmd.exe" : "/bin/sh";
            string option = OperatingSystem.IsWindows() ? "/c" : "-c";
            var first = journal.Begin(0, [option, "exit 0"]);
            using var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(shell)
            {
                UseShellExecute = false,
                ArgumentList = { option, "exit 0" }
            }) ?? throw new InvalidOperationException();
            await child.WaitForExitAsync();
            first.Running(child);
            first.Complete(Passed, child.ExitCode, FixtureBinary);
            await Assert.That(journal.Status(0, out _)).IsEqualTo(Passed);

            string[] arguments = [option, "exit 23"];
            var second = journal.Begin(1, arguments);
            int exit = VerificationCommand.Execute(shell, arguments, attempt: second);
            await Assert.That(exit).IsEqualTo(23);
            second.Complete(Failed, exit, FixtureBinary);
            await Assert.That(journal.Status(1, out _)).IsEqualTo(Failed);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>EVENT-6909: neither discovery nor execution may advance after a failed final capture.</summary>
    [Test]
    [Arguments(1)]
    [Arguments(2)]
    public async Task MissingPostRunInputLeavesAttemptInterrupted(int step)
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var journal = new VerificationRecovery(directory.FullName, Fixture);
            var attempt = journal.Begin(step, ["check"]);
            using var child = System.Diagnostics.Process.GetCurrentProcess();
            attempt.Running(child);
            Directory.CreateDirectory(attempt.Results);
            string input = Path.Combine(directory.FullName, "global.json");
            bool IsCurrent() => VerificationInputs.HashFile(input) == VerificationInputs.Digest(Fixture);

            await Assert.That(() => attempt.CompleteTests(Passed, 0, FixtureBinary, "digest", step == 2 ? 3 : null, IsCurrent))
                .Throws<FileNotFoundException>();
            await File.WriteAllTextAsync(input, Fixture);
            await Assert.That(journal.Status(step, out _)).IsEqualTo(Interrupted);
            await Assert.That(Directory.Exists(attempt.Results)).IsFalse();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(directory.FullName, "state")))
                .IsEqualTo($"starting-{step}\n");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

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
            var journal = new VerificationRecovery(directory, Fixture);
            journal.Begin(0, ["build"]);
            var recovered = new VerificationRecovery(directory, Fixture);
            await Assert.That(recovered.Status(0, out _)).IsEqualTo(Interrupted);
            await Assert.That(() => recovered.Begin(0, ["build"])).Throws<IOException>();
            await Assert.That(Directory.GetFiles(directory).Select(Path.GetFileName).Order(StringComparer.Ordinal)
                .SequenceEqual(["state", "step-0.starting"])).IsTrue();
            await Assert.That(recovered.Status(0, out _)).IsEqualTo(Interrupted);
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
            var journal = new VerificationRecovery(directory, Fixture);
            string scratch = journal.Begin(0, ["build"]).Results;
            Directory.CreateDirectory(scratch);
            string other = Directory.CreateDirectory(Path.Combine(directory, "results-other")).FullName;
            await Assert.That(journal.Recover(0, [])).IsEqualTo(-1);
            await Assert.That(Directory.Exists(scratch)).IsFalse();
            await Assert.That(Directory.Exists(other)).IsTrue();
            await Assert.That(journal.Status(0, out _)).IsEqualTo(Interrupted);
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
            var journal = new VerificationRecovery(directory, Fixture);
            await File.WriteAllTextAsync(Path.Combine(directory, "plan.json"), Fixture);
            using var child = System.Diagnostics.Process.GetCurrentProcess();
            for (int step = 0; step < 6; step++)
            {
                var attempt = journal.Begin(step, ["check"]);
                attempt.Running(child);
                attempt.Complete(Passed, 0, FixtureBinary);
            }
            journal.Seal();
            string seal = await File.ReadAllTextAsync(Path.Combine(directory, "seal"));
            new VerificationRecovery(directory, Fixture).Seal();
            await Assert.That(await File.ReadAllTextAsync(Path.Combine(directory, "seal"))).IsEqualTo(seal);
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
            [Passed, Passed, activeState, Pending, Pending, Pending],
            expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: true);

        await Assert.That(next).IsEqualTo(-1);
    }

    [Test]
    public async Task IncompleteCleanupBlocksAnOtherwiseEligibleLaunch()
    {
        int next = VerificationRecovery.Next(
            [Passed, Passed, Passed, Pending, Pending, Pending],
            expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: false);

        await Assert.That(next).IsEqualTo(-1);
    }

    [Test]
    public async Task ChangedInputsBlockRecoveryEvenWhenTheGenerationMatches()
    {
        int next = VerificationRecovery.Next(
            [Passed, Passed, Passed, Pending, Pending, Pending],
            expectedGeneration: 7, currentGeneration: 7,
            sameInputs: false, liveOwner: false, cleanupComplete: true);

        await Assert.That(next).IsEqualTo(-1);
    }

    [Test]
    public async Task SecondContenderCannotLaunchWhileTheFirstOwnsTheSlotOrAfterItsReceiptAdvances()
    {
        string[] observedQueue = [Passed, Passed, Passed, Pending, Pending, Pending];
        int first = VerificationRecovery.Next(
            observedQueue, expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: true);
        int secondWhileOwned = VerificationRecovery.Next(
            observedQueue, expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: true, cleanupComplete: true);

        string[] advancedQueue = [Passed, Passed, Passed, Passed, Pending, Pending];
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
            [Passed, Failed, Interrupted, Passed, Failed, Passed],
            expectedGeneration: 7, currentGeneration: 7,
            sameInputs: true, liveOwner: false, cleanupComplete: true);

        await Assert.That(next).IsEqualTo(-1);
    }
}
