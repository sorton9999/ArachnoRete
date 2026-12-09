// <copyright file="BatchingSinkTests.cs">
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
using System.Threading;
using Xunit;

namespace ArachnoRete.Tests
{
    /// <summary>
    /// Tests for <see cref="BatchingSink"/>: size-triggered flush, timer-triggered flush,
    /// manual flush, and disposal.
    /// </summary>
    [Collection("NetworkActivity")]
    public class BatchingSinkTests
    {
        private static readonly RootNode Node = new();

        private static NetworkActivityEvent Evt(int n) =>
            new(NetworkActivityKind.Assert, Node, Guid.NewGuid(), n, DateTimeOffset.UtcNow);

        [Fact]
        public void NullCallback_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new BatchingSink(null!));
        }

        [Fact]
        public void MaxBatchSizeBelowOne_IsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new BatchingSink(_ => { }, new BatchingSinkOptions { MaxBatchSize = 0 }));
        }

        [Fact]
        public void NonPositiveFlushInterval_IsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new BatchingSink(_ => { }, new BatchingSinkOptions { FlushInterval = TimeSpan.Zero }));
        }

        [Fact]
        public void BatchFlushes_WhenSizeThresholdReached()
        {
            var batches = new List<IReadOnlyList<NetworkActivityEvent>>();
            using var sink = new BatchingSink(
                b => { lock (batches) batches.Add(b); },
                new BatchingSinkOptions { MaxBatchSize = 3, FlushInterval = TimeSpan.FromMinutes(5) });

            sink.OnActivity(Evt(0));
            sink.OnActivity(Evt(1));
            Assert.Equal(2, sink.PendingCount);
            Assert.Empty(batches);

            sink.OnActivity(Evt(2));

            Assert.Equal(0, sink.PendingCount);
            Assert.Single(batches);
            Assert.Equal(3, batches[0].Count);
            Assert.Equal(new[] { 0, 1, 2 }, batches[0].Select(e => (int)e.Payload!).ToArray());
        }

        [Fact]
        public void ManualFlush_DeliversPartialBatch()
        {
            var batches = new List<IReadOnlyList<NetworkActivityEvent>>();
            using var sink = new BatchingSink(
                b => batches.Add(b),
                new BatchingSinkOptions { MaxBatchSize = 10, FlushInterval = TimeSpan.FromMinutes(5) });

            sink.OnActivity(Evt(0));
            sink.Flush();

            Assert.Single(batches);
            Assert.Single(batches[0]);
            Assert.Equal(0, sink.PendingCount);

            // Flushing with nothing pending does not invoke the callback again.
            sink.Flush();
            Assert.Single(batches);
        }

        [Fact]
        public void Timer_FlushesPendingEvents_AfterInterval()
        {
            var signal = new ManualResetEventSlim(false);
            using var sink = new BatchingSink(
                _ => signal.Set(),
                new BatchingSinkOptions { MaxBatchSize = 100, FlushInterval = TimeSpan.FromMilliseconds(30) });

            sink.OnActivity(Evt(0));

            Assert.True(signal.Wait(TimeSpan.FromSeconds(2)), "Timer did not flush within expected time.");
            Assert.Equal(0, sink.PendingCount);
        }

        [Fact]
        public void Dispose_FlushesRemainingEvents_AndStopsTimer()
        {
            var batches = new List<IReadOnlyList<NetworkActivityEvent>>();
            var sink = new BatchingSink(
                b => batches.Add(b),
                new BatchingSinkOptions { MaxBatchSize = 10, FlushInterval = TimeSpan.FromMinutes(5) });

            sink.OnActivity(Evt(0));
            sink.OnActivity(Evt(1));
            sink.Dispose();

            Assert.Single(batches);
            Assert.Equal(2, batches[0].Count);

            // Further activity after dispose is ignored, not throwing.
            sink.OnActivity(Evt(2));
            Assert.Equal(0, sink.PendingCount);
        }
    }
}
