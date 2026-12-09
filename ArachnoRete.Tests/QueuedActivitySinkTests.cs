// <copyright file="QueuedActivitySinkTests.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using ArachnoRete.Core;
using ArachnoRete.Core.Telemetry;
using ArachnoRete.Engine;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace ArachnoRete.Tests
{
    /// <summary>
    /// Tests for <see cref="QueuedActivitySink"/>: ordering, count and memory limits, both drop policies,
    /// drop markers and notifications, and asynchronous consumption.
    /// </summary>
    [Collection("NetworkActivity")]
    public class QueuedActivitySinkTests
    {
        private static readonly RootNode Node = new();

        private static NetworkActivityEvent Evt(int n) =>
            new(NetworkActivityKind.Assert, Node, Guid.NewGuid(), n, DateTimeOffset.UtcNow.AddMilliseconds(n));

        private static List<NetworkActivityEvent> Drain(QueuedActivitySink sink)
        {
            var list = new List<NetworkActivityEvent>();
            while (sink.TryRead(out var e)) list.Add(e);
            return list;
        }

        private static List<int> Numbers(IEnumerable<NetworkActivityEvent> events) =>
            events.Where(e => e.Kind != NetworkActivityKind.Dropped).Select(e => (int)e.Payload!).ToList();

        [Fact]
        public void FixedEventBytes_SetsCapacity_AndBytesNeverExceedCap()
        {
            var sink = new QueuedActivitySink(new QueuedActivitySinkOptions { MaxEventCount = 0, MaxEstimatedBytes = 1000, EventBytes = 100 });
            Assert.Equal(10, sink.EffectiveCapacity);
            for (int i = 0; i < 50; i++)
            {
                sink.OnActivity(Evt(i));
                Assert.True(sink.EstimatedBytes <= 1000);
            }
            Assert.Equal(10, sink.QueuedCount);
        }

        [Fact]
        public void EffectiveCapacity_IsSmallerLimit_AndNullWithDelegate()
        {
            Assert.Equal(10_000, new QueuedActivitySink().EffectiveCapacity);
            Assert.Equal(5, new QueuedActivitySink(new QueuedActivitySinkOptions { MaxEventCount = 5 }).EffectiveCapacity);
            Assert.Null(new QueuedActivitySink(new QueuedActivitySinkOptions { EstimateEventBytes = _ => 10 }).EffectiveCapacity);
        }

        [Fact]
        public void EventBytesBelowOne_IsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new QueuedActivitySink(new QueuedActivitySinkOptions { EventBytes = 0 }));
        }

        [Fact]
        public void Events_AreReadInOrder_AndNothingIsDropped_WithinLimits()
        {
            var sink = new QueuedActivitySink();
            for (int i = 0; i < 100; i++) sink.OnActivity(Evt(i));

            Assert.Equal(100, sink.QueuedCount);
            var events = Drain(sink);

            Assert.Equal(Enumerable.Range(0, 100).ToList(), Numbers(events));
            Assert.Equal(0, sink.DroppedCount);
            Assert.DoesNotContain(events, e => e.Kind == NetworkActivityKind.Dropped);
            Assert.Equal(0, sink.QueuedCount);
            Assert.Equal(0, sink.EstimatedBytes);
        }

        [Fact]
        public void DefaultOptions_AreTenThousandEvents_AndTwoMegabytes()
        {
            var o = new QueuedActivitySinkOptions();
            Assert.Equal(10_000, o.MaxEventCount);
            Assert.Equal(2L * 1024 * 1024, o.MaxEstimatedBytes);
            Assert.Equal(QueueOverflowPolicy.DropOldest, o.OverflowPolicy);
        }

        [Fact]
        public void DropOldest_KeepsNewest_AndPutsMarkerFirst()
        {
            var sink = new QueuedActivitySink(new QueuedActivitySinkOptions { MaxEventCount = 3, MaxEstimatedBytes = 0 });
            for (int i = 0; i < 5; i++) sink.OnActivity(Evt(i));

            Assert.Equal(2, sink.DroppedCount);
            var events = Drain(sink);

            Assert.Equal(NetworkActivityKind.Dropped, events[0].Kind);
            var info = Assert.IsType<DroppedEventsInfo>(events[0].Payload);
            Assert.Equal(2, info.Count);
            Assert.Equal(QueueOverflowPolicy.DropOldest, info.Policy);
            Assert.Null(events[0].Node);
            Assert.Equal(new List<int> { 2, 3, 4 }, Numbers(events));
        }

        [Fact]
        public void DropNewest_KeepsOldest_AndPutsMarkerLast()
        {
            var sink = new QueuedActivitySink(new QueuedActivitySinkOptions
            {
                MaxEventCount = 3,
                MaxEstimatedBytes = 0,
                OverflowPolicy = QueueOverflowPolicy.DropNewest
            });
            for (int i = 0; i < 5; i++) sink.OnActivity(Evt(i));

            Assert.Equal(2, sink.DroppedCount);
            var events = Drain(sink);

            Assert.Equal(new List<int> { 0, 1, 2 }, Numbers(events));
            var marker = Assert.Single(events, e => e.Kind == NetworkActivityKind.Dropped);
            Assert.Same(marker, events.Last());
            Assert.Equal(2, ((DroppedEventsInfo)marker.Payload!).Count);
        }

        [Fact]
        public void DropNewest_MarkerSitsWhereGapOccurred_WhenSpaceFreesUp()
        {
            var sink = new QueuedActivitySink(new QueuedActivitySinkOptions
            {
                MaxEventCount = 2,
                MaxEstimatedBytes = 0,
                OverflowPolicy = QueueOverflowPolicy.DropNewest
            });
            sink.OnActivity(Evt(0));
            sink.OnActivity(Evt(1));
            sink.OnActivity(Evt(2)); // dropped
            sink.OnActivity(Evt(3)); // dropped

            Assert.True(sink.TryRead(out var first));
            Assert.Equal(0, (int)first.Payload!);

            sink.OnActivity(Evt(4)); // fits again; marker is queued before it

            var rest = Drain(sink);
            Assert.Equal(NetworkActivityKind.Assert, rest[0].Kind);
            Assert.Equal(1, (int)rest[0].Payload!);
            Assert.Equal(NetworkActivityKind.Dropped, rest[1].Kind);
            Assert.Equal(2, ((DroppedEventsInfo)rest[1].Payload!).Count);
            Assert.Equal(4, (int)rest[2].Payload!);
        }

        [Fact]
        public void MemoryLimit_TriggersDrops_WhenCountLimitIsDisabled()
        {
            var sink = new QueuedActivitySink(new QueuedActivitySinkOptions
            {
                MaxEventCount = 0,
                MaxEstimatedBytes = 1000,
                EstimateEventBytes = _ => 100
            });
            for (int i = 0; i < 25; i++) sink.OnActivity(Evt(i));

            Assert.Equal(10, sink.QueuedCount);
            Assert.True(sink.EstimatedBytes <= 1000);
            Assert.Equal(15, sink.DroppedCount);
            Assert.Equal(Enumerable.Range(15, 10).ToList(), Numbers(Drain(sink)));
        }

        [Fact]
        public void EventLargerThanMemoryLimit_IsDropped_WithEitherPolicy()
        {
            foreach (var policy in new[] { QueueOverflowPolicy.DropOldest, QueueOverflowPolicy.DropNewest })
            {
                var sink = new QueuedActivitySink(new QueuedActivitySinkOptions
                {
                    MaxEventCount = 0,
                    MaxEstimatedBytes = 100,
                    EstimateEventBytes = _ => 500,
                    OverflowPolicy = policy
                });
                sink.OnActivity(Evt(1));

                Assert.Equal(1, sink.DroppedCount);
                Assert.Equal(0, sink.QueuedCount);
            }
        }

        [Fact]
        public void ZeroLimits_MeanUnbounded()
        {
            var sink = new QueuedActivitySink(new QueuedActivitySinkOptions { MaxEventCount = 0, MaxEstimatedBytes = 0 });
            for (int i = 0; i < 20_000; i++) sink.OnActivity(Evt(i));

            Assert.Equal(20_000, sink.QueuedCount);
            Assert.Equal(0, sink.DroppedCount);
        }

        [Fact]
        public void Drops_AreCoalescedIntoOneMarker()
        {
            var sink = new QueuedActivitySink(new QueuedActivitySinkOptions { MaxEventCount = 1, MaxEstimatedBytes = 0 });
            for (int i = 0; i < 1000; i++) sink.OnActivity(Evt(i));

            var events = Drain(sink);
            Assert.Equal(2, events.Count);
            Assert.Equal(999, ((DroppedEventsInfo)events[0].Payload!).Count);
            Assert.Equal(999, (int)events[1].Payload!);
        }

        [Fact]
        public void OnDroppedCallback_RunsOnConsumerSide_WhenMarkerIsRead()
        {
            var seen = new List<DroppedEventsInfo>();
            var sink = new QueuedActivitySink(new QueuedActivitySinkOptions
            {
                MaxEventCount = 1,
                MaxEstimatedBytes = 0,
                OnDropped = seen.Add
            });
            sink.OnActivity(Evt(0));
            sink.OnActivity(Evt(1));

            Assert.Empty(seen); // not invoked by the producer
            Drain(sink);

            var info = Assert.Single(seen);
            Assert.Equal(1, info.Count);
        }

        [Fact]
        public void Constructor_RejectsNegativeLimits()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new QueuedActivitySink(new QueuedActivitySinkOptions { MaxEventCount = -1 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => new QueuedActivitySink(new QueuedActivitySinkOptions { MaxEstimatedBytes = -1 }));
            Assert.Throws<ArgumentNullException>(() => new QueuedActivitySink(null!));
        }

        [Fact]
        public async Task ReadAllAsync_DeliversInOrder_AndEndsOnComplete()
        {
            var sink = new QueuedActivitySink();
            var received = new List<int>();

            var consumer = Task.Run(async () =>
            {
                await foreach (var e in sink.ReadAllAsync())
                {
                    received.Add((int)e.Payload!);
                    await Task.Delay(1); // a slower consumer than the producer
                }
            });

            for (int i = 0; i < 200; i++) sink.OnActivity(Evt(i));
            sink.Complete();

            await consumer.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(Enumerable.Range(0, 200).ToList(), received);
        }

        [Fact]
        public async Task ReadAllAsync_WaitsForEvents_ThatArriveLater()
        {
            var sink = new QueuedActivitySink();
            var consumer = Task.Run(async () =>
            {
                var list = new List<int>();
                await foreach (var e in sink.ReadAllAsync()) list.Add((int)e.Payload!);
                return list;
            });

            await Task.Delay(50);
            sink.OnActivity(Evt(1));
            await Task.Delay(50);
            sink.OnActivity(Evt(2));
            sink.Complete();

            var result = await consumer.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(new List<int> { 1, 2 }, result);
        }

        [Fact]
        public async Task ReadAllAsync_StopsOnCancellation()
        {
            var sink = new QueuedActivitySink();
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await foreach (var _ in sink.ReadAllAsync(cts.Token)) { }
            });
        }

        [Fact]
        public void AfterComplete_NewEventsAreIgnored_ButQueuedOnesCanBeRead()
        {
            var sink = new QueuedActivitySink();
            sink.OnActivity(Evt(1));
            sink.Complete();
            sink.OnActivity(Evt(2));

            Assert.Equal(new List<int> { 1 }, Numbers(Drain(sink)));
        }

        [Fact]
        public async Task Producer_IsNotBlocked_ByASlowConsumer()
        {
            var sink = new QueuedActivitySink(new QueuedActivitySinkOptions { MaxEventCount = 500, MaxEstimatedBytes = 0 });
            var gate = new SemaphoreSlim(0);
            var consumer = Task.Run(async () =>
            {
                await foreach (var _ in sink.ReadAllAsync())
                {
                    await gate.WaitAsync(); // consumer stalls until released
                }
            });

            // A stalled consumer must not stop the producer from enqueuing quickly.
            var producer = Task.Run(() =>
            {
                for (int i = 0; i < 50_000; i++) sink.OnActivity(Evt(i));
            });
            await producer.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(sink.DroppedCount > 0);
            Assert.True(sink.QueuedCount <= 500);

            sink.Complete();
            gate.Release(100_000);
            await consumer.WaitAsync(TimeSpan.FromSeconds(10));
        }

        [Fact]
        public void EngineEventsFlowThroughQueuedSink()
        {
            var sink = new QueuedActivitySink();
            var previous = NetworkActivity.Sink;
            NetworkActivity.Sink = sink;
            try
            {
                var engine = new ReteEngine();
                engine.Begin("R").Where<Product>("P", p => p.Category == "Electronics").Then(t => { });
                engine.Assert(new Product { Category = "Electronics" }).FireAll();
            }
            finally
            {
                NetworkActivity.Sink = previous;
            }

            Assert.Contains(Drain(sink), e => e.Kind == NetworkActivityKind.RuleFired);
        }
    }
}
