//-----------------------------------------------------------------------
// <copyright file="TestRollback.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using ArachnoRete.Core;
using ArachnoRete.Engine;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace ArachnoRete.Tests;

public class TestRollback
{
    [Fact]
    public void RollbackContract_DefaultsToPublishedFactChangesFailFastAndIdempotent()
    {
        var options = new ReteEngineOptions();
        var engine = new ReteEngine(options);

        Assert.Equal(RollbackBoundaryMode.PublishedFactChangesOnly, options.RollbackBoundaryMode);
        Assert.Equal(RollbackConflictPolicy.FailFast, options.RollbackConflictPolicy);
        Assert.Equal(RollbackIdempotencyMode.Idempotent, options.RollbackIdempotencyMode);

        Assert.Equal(RollbackBoundaryMode.PublishedFactChangesOnly, engine.RollbackBoundaryMode);
        Assert.Equal(RollbackConflictPolicy.FailFast, engine.RollbackConflictPolicy);
        Assert.Equal(RollbackIdempotencyMode.Idempotent, engine.RollbackIdempotencyMode);
        Assert.False(engine.SupportsExternalSideEffectRollback);
    }

    [Fact]
    public void RollbackContract_CanBeConfiguredViaEngineOptions()
    {
        var options = new ReteEngineOptions
        {
            RollbackBoundaryMode = RollbackBoundaryMode.PublishedFactChangesOnly,
            RollbackConflictPolicy = RollbackConflictPolicy.FailFast,
            RollbackIdempotencyMode = RollbackIdempotencyMode.Idempotent
        };

        var engine = new ReteEngine(options);

        Assert.Equal(RollbackBoundaryMode.PublishedFactChangesOnly, engine.RollbackBoundaryMode);
        Assert.Equal(RollbackConflictPolicy.FailFast, engine.RollbackConflictPolicy);
        Assert.Equal(RollbackIdempotencyMode.Idempotent, engine.RollbackIdempotencyMode);
    }

    [Fact]
    public void RollbackContract_BooleanConstructorPathUsesDefaultBoundaryAndPolicies()
    {
        var engine = new ReteEngine(enableBetaNodeSharing: false);

        Assert.Equal(RollbackBoundaryMode.PublishedFactChangesOnly, engine.RollbackBoundaryMode);
        Assert.Equal(RollbackConflictPolicy.FailFast, engine.RollbackConflictPolicy);
        Assert.Equal(RollbackIdempotencyMode.Idempotent, engine.RollbackIdempotencyMode);
    }

    [Fact]
    public void RollbackContract_IsIndependentFromOtherEngineOptions()
    {
        var options = new ReteEngineOptions
        {
            EnableBetaNodeSharing = false,
            AutoRefreshOnPropertyChanged = false
        };

        var engine = new ReteEngine(options);

        Assert.Equal(RollbackBoundaryMode.PublishedFactChangesOnly, engine.RollbackBoundaryMode);
        Assert.Equal(RollbackConflictPolicy.FailFast, engine.RollbackConflictPolicy);
        Assert.Equal(RollbackIdempotencyMode.Idempotent, engine.RollbackIdempotencyMode);
    }

    [Fact]
    public void RollbackJournal_RecordsCommittedPublishedBatchWithProvenance()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        engine.Begin("RollbackPublish")
            .Where<Inventory>("inventory")
            .CtxThen(context =>
            {
                context.Assert(new Fact<int>(99));
                context.Publish();
            });

        engine.Assert(new Inventory { Id = Guid.NewGuid(), Quantity = 1 });
        engine.FireAll();

        RollbackJournalEntry entry = Assert.Single(engine.RollbackJournal);
        Assert.Equal(1, entry.Sequence);
        Assert.Equal(1, entry.Epoch);
        Assert.Equal("RollbackPublish", entry.RuleName);
        Assert.Equal("MAIN", entry.AgendaGroup);
        Assert.NotNull(entry.ActivationId);

        RollbackJournalChangeEntry change = Assert.Single(entry.Changes);
        Assert.Equal(0, change.Index);
        Assert.Equal(FactChangeTypeEnum.Assert, change.Kind);
        Assert.False(change.ExistedBefore);
        Assert.True(change.ExistsAfter);
        Assert.NotNull(change.PublishedFact);
        Assert.NotNull(change.FactAfter);
    }

    [Fact]
    public void RollbackJournal_CapturesDetachedSnapshotsForPublishedFactChanges()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        var stagedFact = new Inventory { Id = Guid.NewGuid(), Quantity = 5 };

        engine.Begin("DetachSnapshots")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                context.Assert(stagedFact);
                context.Publish();
                stagedFact.Quantity = 777;
            });

        engine.Assert(new Fact<int>(1));
        engine.FireAll();

        RollbackJournalChangeEntry change = Assert.Single(Assert.Single(engine.RollbackJournal).Changes);
        var publishedSnapshot = Assert.IsType<Inventory>(change.PublishedFact);
        var afterSnapshot = Assert.IsType<Inventory>(change.FactAfter);
        Assert.Equal(5, publishedSnapshot.Quantity);
        Assert.Equal(5, afterSnapshot.Quantity);
        Assert.NotSame(stagedFact, publishedSnapshot);
        Assert.NotSame(stagedFact, afterSnapshot);
    }

    [Fact]
    public void RollbackJournal_AssignsMonotonicSequenceAndEpochAcrossPublishCycles()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        engine.Begin("MultiplePublishes")
            .Where<Inventory>("inventory")
            .CtxThen(context =>
            {
                context.Assert(new Fact<int>(1));
                context.Publish();
            });

        engine.Assert(
            new Inventory { Id = Guid.NewGuid(), Quantity = 1 },
            new Inventory { Id = Guid.NewGuid(), Quantity = 2 });
        engine.FireAll();

        Assert.Equal(2, engine.RollbackJournal.Count);
        Assert.Equal(1, engine.RollbackJournal[0].Sequence);
        Assert.Equal(2, engine.RollbackJournal[1].Sequence);
        Assert.Equal(1, engine.RollbackJournal[0].Epoch);
        Assert.Equal(2, engine.RollbackJournal[1].Epoch);
        Assert.True(engine.RollbackJournal[1].CommittedAt >= engine.RollbackJournal[0].CommittedAt);
    }

    [Fact]
    public void RollbackLifecycle_EmitsStartedAppliedAndCompletedWithEpochAndSequence()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        var lifecycle = new List<RollbackLifecycleEventArgs>();
        engine.RollbackLifecycle += (_, eventArgs) => lifecycle.Add(eventArgs);

        engine.Begin("LifecyclePublish")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                context.Assert(new Fact<string>("lifecycle"));
                context.Publish();
            });

        engine.Assert(new Fact<int>(1));
        engine.FireAll();

        Assert.Equal(3, lifecycle.Count);
        Assert.Equal(RollbackLifecycleStage.Started, lifecycle[0].Stage);
        Assert.Equal(RollbackLifecycleStage.Applied, lifecycle[1].Stage);
        Assert.Equal(RollbackLifecycleStage.Completed, lifecycle[2].Stage);

        Assert.Equal(lifecycle[0].Epoch, lifecycle[1].Epoch);
        Assert.Equal(lifecycle[1].Epoch, lifecycle[2].Epoch);
        Assert.Null(lifecycle[0].Sequence);
        Assert.Null(lifecycle[1].Sequence);
        Assert.NotNull(lifecycle[2].Sequence);
        Assert.Equal("LifecyclePublish", lifecycle[0].RuleName);
        Assert.Equal("MAIN", lifecycle[0].AgendaGroup);
        Assert.NotNull(lifecycle[0].ActivationId);
        Assert.NotNull(lifecycle[1].FactId);
        Assert.Equal(FactChangeTypeEnum.Assert, lifecycle[1].Kind);

        RollbackJournalEntry journal = Assert.Single(engine.RollbackJournal);
        Assert.Equal(journal.Sequence, lifecycle[2].Sequence);
    }

    [Fact]
    public void RollbackCorrelation_RuleFiredAndActivityLogShareActivationIdWithJournal()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        RuleFiredEventArgs? fired = null;
        engine.RuleFired += (_, eventArgs) => fired = eventArgs;

        engine.Begin("CorrelationPublish")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                context.Assert(new Fact<string>("correlation"));
                context.Publish();
            });

        engine.Assert(new Fact<int>(9));
        engine.FireAll();

        Assert.NotNull(fired);
        Assert.NotNull(fired!.ActivationId);

        RollbackJournalEntry journal = Assert.Single(engine.RollbackJournal);
        Assert.Equal(journal.ActivationId, fired.ActivationId);

        AgendaGroupActivityRecord completed = Assert.Single(engine.AgendaGroupActivityLog
            .Where(record => record.Activity == "ActivationCompleted" && record.RuleName == "CorrelationPublish"));
        Assert.Equal(fired.ActivationId, completed.ActivationId);
    }

    [Fact]
    public void RollbackExecution_RollsBackLatestBatchInReverseChangeOrder()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        var lifecycle = new List<RollbackLifecycleEventArgs>();
        engine.RollbackLifecycle += (_, eventArgs) => lifecycle.Add(eventArgs);

        engine.Begin("ReverseRollbackOrder")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                var created = new Fact<string>("v1");
                var updated = created.Snapshot();
                updated.Value = "v2";

                context.Assert(created);
                context.Update(updated, expectedRevision: 0);
                context.Publish();
            });

        engine.Assert(new Fact<int>(42));
        engine.FireAll();

        RollbackJournalEntry entry = Assert.Single(engine.RollbackJournal);
        Assert.Equal(2, entry.Changes.Count);

        Assert.True(engine.RollbackLastPublishedBatch());

        var rollbackApplied = lifecycle
            .Where(e => e.Sequence == entry.Sequence && e.Stage == RollbackLifecycleStage.Applied)
            .ToList();

        Assert.Equal(2, rollbackApplied.Count);
        Assert.Equal(1, rollbackApplied[0].ChangeIndex);
        Assert.Equal(0, rollbackApplied[1].ChangeIndex);
    }

    [Fact]
    public void RollbackExecution_PreventsOutOfOrderRollbackAcrossEpochs()
    {
        var engine = new ReteEngine(new ReteEngineOptions());

        engine.Begin("EpochRollbackOrder")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                context.Assert(new Fact<string>(Guid.NewGuid().ToString()));
                context.Publish();
            });

        engine.Assert(new Fact<int>(1), new Fact<int>(2));
        engine.FireAll();

        Assert.Equal(2, engine.RollbackJournal.Count);
        long firstSequence = engine.RollbackJournal[0].Sequence;
        long latestSequence = engine.RollbackJournal[1].Sequence;

        var ex = Assert.Throws<InvalidOperationException>(() => engine.RollbackPublishedBatch(firstSequence));
        Assert.Contains("Out-of-order rollback", ex.Message);

        Assert.True(engine.RollbackPublishedBatch(latestSequence));
        Assert.True(engine.RollbackPublishedBatch(firstSequence));
    }

    [Fact]
    public void RollbackExecution_FailFastWhenCurrentStateConflictsWithCommittedAfterState()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        var lifecycle = new List<RollbackLifecycleEventArgs>();
        engine.RollbackLifecycle += (_, eventArgs) => lifecycle.Add(eventArgs);

        Fact<string>? projected = null;

        engine.Begin("ConflictRollback")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                projected = new Fact<string>("stable");
                context.Assert(projected);
                context.Publish();
            });

        engine.Assert(new Fact<int>(7));
        engine.FireAll();

        RollbackJournalEntry entry = Assert.Single(engine.RollbackJournal);

        projected!.Value = "tampered";
        engine.Update(projected, nameof(Fact<string>.Value));

        Assert.Throws<InvalidOperationException>(() => engine.RollbackLastPublishedBatch());

        Assert.Contains(lifecycle, e =>
            e.Sequence == entry.Sequence &&
            e.Stage == RollbackLifecycleStage.Conflicted);
    }

    [Fact]
    public void RollbackExecution_IdempotentModeSkipsAlreadyRolledBackSequence()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        var lifecycle = new List<RollbackLifecycleEventArgs>();
        engine.RollbackLifecycle += (_, eventArgs) => lifecycle.Add(eventArgs);

        engine.Begin("IdempotentRollback")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                context.Assert(new Fact<string>("once"));
                context.Publish();
            });

        engine.Assert(new Fact<int>(11));
        engine.FireAll();

        RollbackJournalEntry entry = Assert.Single(engine.RollbackJournal);
        Assert.True(engine.RollbackPublishedBatch(entry.Sequence));

        lifecycle.Clear();
        Assert.True(engine.RollbackPublishedBatch(entry.Sequence));

        RollbackLifecycleEventArgs skipped = Assert.Single(lifecycle);
        Assert.Equal(RollbackLifecycleStage.Skipped, skipped.Stage);
        Assert.Equal(entry.Sequence, skipped.Sequence);
    }

    [Theory]
    [InlineData("MissingSequence")]
    [InlineData("OutOfOrderSequence")]
    [InlineData("ConflictedCurrentState")]
    public void RollbackFailureModes_MatrixProducesExpectedFailures(string failureMode)
    {
        var engine = new ReteEngine(new ReteEngineOptions());

        switch (failureMode)
        {
            case "MissingSequence":
            {
                var missing = Assert.Throws<InvalidOperationException>(() => engine.RollbackPublishedBatch(404));
                Assert.Contains("was not found", missing.Message);
                break;
            }
            case "OutOfOrderSequence":
            {
                engine.Begin("OutOfOrderMatrix")
                    .Where<Fact<int>>("signal")
                    .CtxThen(context =>
                    {
                        context.Assert(new Fact<string>(Guid.NewGuid().ToString()));
                        context.Publish();
                    });

                engine.Assert(new Fact<int>(1), new Fact<int>(2));
                engine.FireAll();

                long first = engine.RollbackJournal[0].Sequence;
                var outOfOrder = Assert.Throws<InvalidOperationException>(() => engine.RollbackPublishedBatch(first));
                Assert.Contains("Out-of-order rollback", outOfOrder.Message);
                break;
            }
            case "ConflictedCurrentState":
            {
                Fact<string>? projected = null;

                engine.Begin("ConflictMatrix")
                    .Where<Fact<int>>("signal")
                    .CtxThen(context =>
                    {
                        projected = new Fact<string>("stable");
                        context.Assert(projected);
                        context.Publish();
                    });

                engine.Assert(new Fact<int>(7));
                engine.FireAll();

                projected!.Value = "tampered";
                engine.Update(projected, nameof(Fact<string>.Value));

                var conflicted = Assert.Throws<InvalidOperationException>(() => engine.RollbackLastPublishedBatch());
                Assert.Contains("Rollback conflict", conflicted.Message);
                break;
            }
            default:
                throw new InvalidOperationException($"Unsupported failure-mode test case '{failureMode}'.");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RollbackFailureModes_ReturnsFalseWhenNoPendingEntry(bool afterRollingBackLatest)
    {
        var engine = new ReteEngine(new ReteEngineOptions());

        if (afterRollingBackLatest)
        {
            engine.Begin("NoPendingAfterRollback")
                .Where<Fact<int>>("signal")
                .CtxThen(context =>
                {
                    context.Assert(new Fact<string>("once"));
                    context.Publish();
                });

            engine.Assert(new Fact<int>(1));
            engine.FireAll();

            Assert.True(engine.RollbackLastPublishedBatch());
        }

        Assert.False(engine.RollbackLastPublishedBatch());
    }

    [Fact]
    public void RollbackDeterminism_RepeatedRunsProduceSameJournalAndLifecycleSignature()
    {
        static (string JournalSignature, string LifecycleSignature) RunScenario()
        {
            var engine = new ReteEngine(new ReteEngineOptions());
            var lifecycle = new List<RollbackLifecycleEventArgs>();
            engine.RollbackLifecycle += (_, eventArgs) => lifecycle.Add(eventArgs);

            engine.Begin("DeterminismMatrix")
                .Where<Fact<int>>("signal")
                .CtxThen(context =>
                {
                    var created = new Fact<string>("v1");
                    var updated = created.Snapshot();
                    updated.Value = "v2";

                    context.Assert(created);
                    context.Update(updated, expectedRevision: 0);
                    context.Publish();
                });

            engine.Assert(new Fact<int>(99));
            engine.FireAll();

            RollbackJournalEntry entry = Assert.Single(engine.RollbackJournal);
            Assert.True(engine.RollbackPublishedBatch(entry.Sequence));

            var journalSignature = string.Join("|", entry.Changes
                .OrderBy(change => change.Index)
                .Select(change => $"{change.Index}:{change.Kind}:{change.ExistedBefore}->{change.ExistsAfter}:{change.RevisionBefore}->{change.RevisionAfter}"));

            var lifecycleSignature = string.Join(">", lifecycle
                .Where(e => e.Epoch == entry.Epoch)
                .Select(e => $"{e.Stage}:{e.Sequence?.ToString() ?? "-"}:{e.ChangeIndex?.ToString() ?? "-"}:{e.Kind?.ToString() ?? "-"}"));

            return (journalSignature, lifecycleSignature);
        }

        var first = RunScenario();
        var second = RunScenario();
        var third = RunScenario();

        Assert.Equal(first.JournalSignature, second.JournalSignature);
        Assert.Equal(second.JournalSignature, third.JournalSignature);
        Assert.Equal(first.LifecycleSignature, second.LifecycleSignature);
        Assert.Equal(second.LifecycleSignature, third.LifecycleSignature);
    }

    [Fact]
    public void RollbackSideEffects_WithoutCompensatorRemainExternalAndAreAudited()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        var externalCounter = 0;

        engine.Begin("AuditOnlySideEffect")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                externalCounter++;
                context.RegisterSideEffect(
                    category: "Counter",
                    description: "Increment external counter");
                context.Assert(new Fact<string>("audit-only"));
                context.Publish();
            });

        engine.Assert(new Fact<int>(1));
        engine.FireAll();

        Assert.Equal(1, externalCounter);
        Assert.True(engine.RollbackLastPublishedBatch());
        Assert.Equal(1, externalCounter);

        RollbackSideEffectAuditEntry sideEffect = Assert.Single(engine.RollbackSideEffectAudit);
        Assert.Equal("Counter", sideEffect.Category);
        Assert.Equal("AuditOnlySideEffect", sideEffect.RuleName);
        Assert.NotNull(sideEffect.Sequence);
        Assert.Equal(RollbackSideEffectDisposition.NonRollbackable, sideEffect.Disposition);
    }

    [Fact]
    public void RollbackSideEffects_WithCompensatorAreCompensatedOnRollback()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        var externalQueue = new List<string>();

        engine.Begin("CompensatedSideEffect")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                externalQueue.Add("sent");
                context.RegisterSideEffect(
                    category: "Notification",
                    description: "Send external notification",
                    compensator: () => externalQueue.RemoveAt(externalQueue.Count - 1),
                    metadata: new Dictionary<string, string>
                    {
                        ["channel"] = "email",
                        ["severity"] = "info"
                    });
                context.Assert(new Fact<string>("compensated"));
                context.Publish();
            });

        engine.Assert(new Fact<int>(2));
        engine.FireAll();

        Assert.Single(externalQueue);
        Assert.True(engine.RollbackLastPublishedBatch());
        Assert.Empty(externalQueue);

        RollbackSideEffectAuditEntry sideEffect = Assert.Single(engine.RollbackSideEffectAudit);
        Assert.True(sideEffect.HasCompensator);
        Assert.Equal(RollbackSideEffectDisposition.Compensated, sideEffect.Disposition);
        Assert.Equal("email", sideEffect.Metadata["channel"]);
        Assert.NotNull(sideEffect.DisposedAt);
    }

    [Fact]
    public void RollbackSideEffects_AreAuditedWithoutSequenceWhenNoPublishOccurs()
    {
        var engine = new ReteEngine(new ReteEngineOptions());

        engine.Begin("SideEffectWithoutPublish")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                context.RegisterSideEffect(
                    category: "ExternalApi",
                    description: "Called external endpoint without publish");
            });

        engine.Assert(new Fact<int>(3));
        engine.FireAll();

        RollbackSideEffectAuditEntry sideEffect = Assert.Single(engine.RollbackSideEffectAudit);
        Assert.Equal("SideEffectWithoutPublish", sideEffect.RuleName);
        Assert.Null(sideEffect.Sequence);
        Assert.Null(sideEffect.Epoch);
        Assert.Equal(RollbackSideEffectDisposition.NonRollbackable, sideEffect.Disposition);
    }

    [Fact]
    public void RollbackLifecycle_ConflictEventIncludesFailFastOutcomeAndCorrelation()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        var lifecycle = new List<RollbackLifecycleEventArgs>();
        engine.RollbackLifecycle += (_, eventArgs) => lifecycle.Add(eventArgs);

        Fact<string>? projected = null;

        engine.Begin("ConflictOutcomeLifecycle")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                projected = new Fact<string>("stable");
                context.Assert(projected);
                context.Publish();
            });

        engine.Assert(new Fact<int>(17));
        engine.FireAll();

        RollbackJournalEntry entry = Assert.Single(engine.RollbackJournal);
        projected!.Value = "tampered";
        engine.Update(projected, nameof(Fact<string>.Value));

        Assert.Throws<InvalidOperationException>(() => engine.RollbackPublishedBatch(entry.Sequence));

        RollbackLifecycleEventArgs conflicted = Assert.Single(lifecycle.Where(e =>
            e.Stage == RollbackLifecycleStage.Conflicted &&
            e.Sequence == entry.Sequence));

        Assert.Equal(RollbackConflictOutcome.FailFastAborted, conflicted.ConflictOutcome);
        Assert.Equal(entry.ActivationId, conflicted.ActivationId);
        Assert.Equal(entry.Epoch, conflicted.Epoch);
    }

    [Fact]
    public void RollbackCorrelation_PublishedBatchMetadataCorrelatesWithRuleFiredActivityAndBatchOrigin()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        RuleFiredEventArgs? fired = null;
        PublishedBatchMetadataEntry? publishedMetadata = null;
        engine.RuleFired += (_, eventArgs) => fired = eventArgs;
        engine.PublishedBatchMetadataCommitted += metadata => publishedMetadata = metadata;

        engine.Begin("MetadataCorrelationPublish")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                context.Assert(new Fact<string>("meta"));
                context.Publish();
            });

        engine.Assert(new Fact<int>(4));
        engine.FireAll();

        Assert.NotNull(fired);
        Assert.NotNull(publishedMetadata);

        RollbackJournalEntry journal = Assert.Single(engine.RollbackJournal);
        PublishedBatchMetadataEntry metadata = Assert.Single(engine.PublishedBatchMetadata);
        Assert.Equal(metadata, publishedMetadata);

        Assert.Equal(journal.Sequence, metadata.Sequence);
        Assert.Equal(journal.Epoch, metadata.Epoch);
        Assert.Equal(journal.ActivationId, metadata.ActivationId);
        Assert.Equal(journal.RuleName, metadata.RuleName);
        Assert.Equal(journal.AgendaGroup, metadata.AgendaGroup);
        Assert.Equal(1, metadata.ChangeCount);

        FactChange change = Assert.Single(engine.PublishedChangeBatches.Single());
        Assert.Equal(metadata.ActivationId, change.Origin?.ActivationId);
        Assert.Equal(metadata.RuleName, change.Origin?.RuleName);
        Assert.Equal(metadata.AgendaGroup, change.Origin?.AgendaGroup);

        AgendaGroupActivityRecord completed = Assert.Single(engine.AgendaGroupActivityLog
            .Where(record => record.Activity == "ActivationCompleted" && record.RuleName == "MetadataCorrelationPublish"));
        Assert.Equal(metadata.ActivationId, completed.ActivationId);
        Assert.Equal(fired!.ActivationId, metadata.ActivationId);
    }

    [Fact]
    public void RollbackSharedReference_MutatingOriginalFactAfterPublishDoesNotAffectRollback()
    {
        var engine = new ReteEngine(new ReteEngineOptions());
        var stagedFact = new Inventory { Id = Guid.NewGuid(), Quantity = 5 };

        engine.Begin("SharedReferenceImmunity")
            .Where<Fact<int>>("signal")
            .CtxThen(context =>
            {
                context.Assert(stagedFact);
                context.Publish();
            });

        engine.Assert(new Fact<int>(1));
        engine.FireAll();

        // Mutate the original staged instance directly, bypassing the engine, after the batch has been
        // committed and journaled. The journal should hold a detached snapshot immune to this mutation.
        stagedFact.Quantity = 777;

        Assert.True(engine.RollbackLastPublishedBatch());

        var observed = new List<int>();
        engine.Begin("ObserveInventoryAfterRollback")
            .Where<Inventory>("inventory")
            .Then(t => observed.Add(t.Get<Inventory>("inventory").Quantity));

        engine.Assert(stagedFact);
        engine.FireAll();

        // Only the mutated instance remains asserted (since the committed/journaled copy was rolled back,
        // i.e., retracted), proving the journal/rollback path never observed or restored the mutated value.
        Assert.DoesNotContain(5, observed);
    }

    [Fact]
    public void RollbackReplay_SameInputAndSequenceProduceSameFinalFactBaseStateAcrossRuns()
    {
        static (bool RolledBack, bool FactRemainsAfterRollback, int? ObservedQuantityAfterRollback) RunScenario()
        {
            var engine = new ReteEngine(new ReteEngineOptions());
            var stagedFact = new Inventory { Id = Guid.NewGuid(), Quantity = 42 };

            engine.Begin("ReplayPublish")
                .Where<Fact<int>>("signal")
                .CtxThen(context =>
                {
                    context.Assert(stagedFact);
                    context.Publish();
                });

            engine.Assert(new Fact<int>(1));
            engine.FireAll();

            bool rolledBack = engine.RollbackLastPublishedBatch();

            var observed = new List<int>();
            engine.Begin("ReplayObserve")
                .Where<Inventory>("inventory")
                .Then(t => observed.Add(t.Get<Inventory>("inventory").Quantity));

            engine.FireAll();

            return (rolledBack, observed.Count > 0, observed.Count > 0 ? observed[0] : (int?)null);
        }

        var first = RunScenario();
        var second = RunScenario();
        var third = RunScenario();

        Assert.Equal(first.RolledBack, second.RolledBack);
        Assert.Equal(second.RolledBack, third.RolledBack);
        Assert.Equal(first.FactRemainsAfterRollback, second.FactRemainsAfterRollback);
        Assert.Equal(second.FactRemainsAfterRollback, third.FactRemainsAfterRollback);
        Assert.Equal(first.ObservedQuantityAfterRollback, second.ObservedQuantityAfterRollback);
        Assert.Equal(second.ObservedQuantityAfterRollback, third.ObservedQuantityAfterRollback);

        // The rolled-back fact should no longer be present in working memory.
        Assert.True(first.RolledBack);
        Assert.False(first.FactRemainsAfterRollback);
    }
}
