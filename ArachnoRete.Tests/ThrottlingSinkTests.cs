// <copyright file="ThrottlingSinkTests.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using ArachnoRete.Core;
using ArachnoRete.Core.Telemetry;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace ArachnoRete.Tests
{
    /// <summary>
    /// Tests for <see cref="ThrottlingSink"/>: rate capping, coalesced drop markers, and passthrough
    /// of upstream drop markers.
    /// </summary>
    [Collection("NetworkActivity")]
    public class ThrottlingSinkTests
    {
        private static readonly RootNode Node = new();

        private static NetworkActivityEvent Evt(int n, DateTimeOffset ts) =>
            new(NetworkActivityKind.Assert, Node, Guid.NewGuid(), n, ts);

        private sealed class RecordingSink : INetworkActivitySink
        {
            public List<NetworkActivityEvent> Received { get; } = new();
            public void OnActivity(NetworkActivityEvent activity) => Received.Add(activity);
        }

        [Fact]
        public void NullNext_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new ThrottlingSink(null!));
        }

        [Fact]
        public void MaxEventsPerSecondBelowOne_IsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new ThrottlingSink(new RecordingSink(), new ThrottlingSinkOptions { MaxEventsPerSecond = 0 }));
        }

        [Fact]
        public void EventsWithinLimit_AllForwarded_InOrder()
        {
            var inner = new RecordingSink();
            var sink = new ThrottlingSink(inner, new ThrottlingSinkOptions { MaxEventsPerSecond = 10 });
            var baseTime = DateTimeOffset.UtcNow;

            for (int i = 0; i < 5; i++) sink.OnActivity(Evt(i, baseTime));

            Assert.Equal(5, inner.Received.Count);
            Assert.Equal(Enumerable.Range(0, 5).ToList(), inner.Received.Select(e => (int)e.Payload!).ToList());
            Assert.Equal(0, sink.DroppedCount);
        }

        [Fact]
        public void EventsBeyondLimit_InSameSecond_AreDroppedAndCoalesced()
        {
            var inner = new RecordingSink();
            DroppedEventsInfo? reported = null;
            var sink = new ThrottlingSink(inner, new ThrottlingSinkOptions
            {
                MaxEventsPerSecond = 3,
                OnDropped = info => reported = info
            });
            var baseTime = DateTimeOffset.UtcNow;

            for (int i = 0; i < 6; i++) sink.OnActivity(Evt(i, baseTime));

            // 3 allowed, 3 dropped (gap pending, not yet flushed since no subsequent allowed event
            // or Dropped passthrough has occurred). Moving to the next second flushes the gap.
            Assert.Equal(3, sink.DroppedCount);
            Assert.Equal(3, inner.Received.Count(e => e.Kind != NetworkActivityKind.Dropped));
            Assert.Null(reported);

            sink.OnActivity(Evt(6, baseTime.AddSeconds(1)));

            Assert.NotNull(reported);
            Assert.Equal(3, reported!.Count);
            Assert.Equal(QueueOverflowPolicy.DropNewest, reported.Policy);
        }

        [Fact]
        public void NewSecond_ResetsWindow_AndFlushesPendingGap()
        {
            var inner = new RecordingSink();
            var sink = new ThrottlingSink(inner, new ThrottlingSinkOptions { MaxEventsPerSecond = 2 });
            var baseTime = DateTimeOffset.UtcNow;

            sink.OnActivity(Evt(0, baseTime));
            sink.OnActivity(Evt(1, baseTime));
            sink.OnActivity(Evt(2, baseTime)); // dropped, gap opened

            var nextSecond = baseTime.AddSeconds(1);
            sink.OnActivity(Evt(3, nextSecond)); // allowed; should flush the gap marker first

            var kinds = inner.Received.Select(e => e.Kind).ToList();
            Assert.Contains(NetworkActivityKind.Dropped, kinds);

            var droppedIndex = kinds.IndexOf(NetworkActivityKind.Dropped);
            var allowedIndex = inner.Received.FindIndex(e => e.Kind != NetworkActivityKind.Dropped && (int)e.Payload! == 3);
            Assert.True(droppedIndex < allowedIndex);

            Assert.Equal(1, sink.DroppedCount);
        }

        [Fact]
        public void UpstreamDroppedMarker_AlwaysPassesThrough_Unthrottled()
        {
            var inner = new RecordingSink();
            var sink = new ThrottlingSink(inner, new ThrottlingSinkOptions { MaxEventsPerSecond = 1 });
            var baseTime = DateTimeOffset.UtcNow;

            sink.OnActivity(Evt(0, baseTime));
            sink.OnActivity(Evt(1, baseTime)); // dropped internally

            var upstreamInfo = new DroppedEventsInfo(42, baseTime, baseTime, QueueOverflowPolicy.DropOldest);
            var upstreamDropped = new NetworkActivityEvent(NetworkActivityKind.Dropped, null, Guid.Empty, upstreamInfo, baseTime);
            sink.OnActivity(upstreamDropped);

            // Both the coalesced internal gap (count=1) and the upstream marker (count=42) should appear.
            var droppedPayloads = inner.Received
                .Where(e => e.Kind == NetworkActivityKind.Dropped)
                .Select(e => (DroppedEventsInfo)e.Payload!)
                .ToList();

            Assert.Contains(droppedPayloads, d => d.Count == 42 && d.Policy == QueueOverflowPolicy.DropOldest);
            Assert.Contains(droppedPayloads, d => d.Count == 1 && d.Policy == QueueOverflowPolicy.DropNewest);
        }
    }
}
