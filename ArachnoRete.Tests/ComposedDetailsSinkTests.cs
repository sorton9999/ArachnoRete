// <copyright file="ComposedDetailsSinkTests.cs">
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
using Xunit;

namespace ArachnoRete.Tests
{
    /// <summary>
    /// Tests for <see cref="ComposedDetailsSink"/>: payload replacement with a described tree,
    /// Dropped-marker passthrough, and null-payload passthrough.
    /// </summary>
    [Collection("NetworkActivity")]
    public class ComposedDetailsSinkTests
    {
        private static readonly RootNode Node = new();

        private sealed class SampleFact
        {
            public string Name { get; set; } = "widget";
            public int Count { get; set; } = 3;
        }

        private sealed class RecordingSink : INetworkActivitySink
        {
            public List<NetworkActivityEvent> Received { get; } = new();
            public void OnActivity(NetworkActivityEvent activity) => Received.Add(activity);
        }

        [Fact]
        public void NullNext_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => new ComposedDetailsSink(null!));
        }

        [Fact]
        public void Payload_IsReplaced_WithPayloadDetail()
        {
            var inner = new RecordingSink();
            var sink = new ComposedDetailsSink(inner);
            var fact = new SampleFact();

            sink.OnActivity(new NetworkActivityEvent(NetworkActivityKind.Assert, Node, Guid.NewGuid(), fact, DateTimeOffset.UtcNow));

            Assert.Single(inner.Received);
            var forwarded = inner.Received[0];
            Assert.IsType<PayloadDetail>(forwarded.Payload);
            Assert.NotSame(fact, forwarded.Payload);
        }

        [Fact]
        public void OriginalEventFields_ArePreserved_ExceptPayload()
        {
            var inner = new RecordingSink();
            var sink = new ComposedDetailsSink(inner);
            var fact = new SampleFact();
            var correlationId = Guid.NewGuid();
            var timestamp = DateTimeOffset.UtcNow;
            var original = new NetworkActivityEvent(NetworkActivityKind.JoinHit, Node, correlationId, fact, timestamp, 5, Guid.NewGuid());

            sink.OnActivity(original);

            var forwarded = inner.Received[0];
            Assert.Equal(original.Kind, forwarded.Kind);
            Assert.Same(original.Node, forwarded.Node);
            Assert.Equal(original.CorrelationId, forwarded.CorrelationId);
            Assert.Equal(original.Timestamp, forwarded.Timestamp);
            Assert.Equal(original.Sequence, forwarded.Sequence);
            Assert.Equal(original.CausedBy, forwarded.CausedBy);
        }

        [Fact]
        public void DroppedMarker_PassesThrough_Unchanged()
        {
            var inner = new RecordingSink();
            var sink = new ComposedDetailsSink(inner);
            var info = new DroppedEventsInfo(3, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, QueueOverflowPolicy.DropOldest);
            var dropped = new NetworkActivityEvent(NetworkActivityKind.Dropped, null, Guid.Empty, info, DateTimeOffset.UtcNow);

            sink.OnActivity(dropped);

            Assert.Single(inner.Received);
            Assert.Same(info, inner.Received[0].Payload);
        }

        [Fact]
        public void NullPayload_PassesThrough_Unchanged()
        {
            var inner = new RecordingSink();
            var sink = new ComposedDetailsSink(inner);
            var evt = new NetworkActivityEvent(NetworkActivityKind.Assert, Node, Guid.Empty, null, DateTimeOffset.UtcNow);

            sink.OnActivity(evt);

            Assert.Single(inner.Received);
            Assert.Null(inner.Received[0].Payload);
        }

        [Fact]
        public void CustomDescriber_IsUsed_WhenProvided()
        {
            var inner = new RecordingSink();
            var customDetail = new PayloadDetail("custom", "value", Array.Empty<PayloadDetail>());
            var describer = new StubDescriber(customDetail);
            var sink = new ComposedDetailsSink(inner, new ComposedDetailsSinkOptions { Describer = describer });

            sink.OnActivity(new NetworkActivityEvent(NetworkActivityKind.Assert, Node, Guid.NewGuid(), new SampleFact(), DateTimeOffset.UtcNow));

            Assert.Same(customDetail, inner.Received[0].Payload);
        }

        private sealed class StubDescriber : IActivityPayloadDescriber
        {
            private readonly PayloadDetail _detail;
            public StubDescriber(PayloadDetail detail) => _detail = detail;
            public string Summarize(object? payload) => "stub";
            public PayloadDetail Describe(object? payload, int maxDepth = 3) => _detail;
        }
    }
}
