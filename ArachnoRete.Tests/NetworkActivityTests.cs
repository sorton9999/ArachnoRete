// <copyright file="NetworkActivityTests.cs">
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
using Xunit;

namespace ArachnoRete.Tests
{
    /// <summary>
    /// Collection definition that stops the static-telemetry tests from running in parallel with any other tests.
    /// </summary>
    [CollectionDefinition("NetworkActivity", DisableParallelization = true)]
    public class NetworkActivityCollection
    {
    }

    /// <summary>
    /// Tests for the <c>ReteCore.Telemetry</c> package: the sink plumbing and the node hooks that report
    /// the path facts take through the network.
    /// </summary>
    [Collection("NetworkActivity")]
    public class NetworkActivityTests : IDisposable
    {
        private sealed class RecordingSink : INetworkActivitySink
        {
            public List<NetworkActivityEvent> Events { get; } = new();
            public void OnActivity(NetworkActivityEvent activity) => Events.Add(activity);
        }

        private readonly ReteEngine _engine = new(enableBetaNodeSharing: true);
        private readonly RecordingSink _sink = new();

        public NetworkActivityTests()
        {
            NetworkActivity.Sink = _sink;
        }

        public void Dispose()
        {
            NetworkActivity.Sink = NullActivitySink.Instance;
            _engine.ClearBetaNodeCache();
        }

        /// <summary>
        /// The accessor is disabled by default and enabled only while a real sink is installed.
        /// </summary>
        [Fact]
        public void NetworkActivity_EnabledOnlyWhileSinkInstalled()
        {
            Assert.True(NetworkActivity.Enabled);

            NetworkActivity.Sink = NullActivitySink.Instance;
            Assert.False(NetworkActivity.Enabled);

            NetworkActivity.Sink = null!;
            Assert.False(NetworkActivity.Enabled);
            Assert.Same(NullActivitySink.Instance, NetworkActivity.Sink);
        }

        /// <summary>
        /// When no sink is installed, asserting facts publishes nothing.
        /// </summary>
        [Fact]
        public void Disabled_NoEventsAreProduced()
        {
            NetworkActivity.Sink = NullActivitySink.Instance;
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Assert(new Product { Category = "Electronics" }).FireAll();

            Assert.Empty(_sink.Events);
        }

        /// <summary>
        /// A fact that matches walks root, type, alpha and beta nodes and ends at the terminal node.
        /// </summary>
        [Fact]
        public void MatchingFact_ReachesTerminalNode_WithOneCorrelationId()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Assert(new Product { Category = "Electronics" }).FireAll();

            var fired = Assert.Single(_sink.Events, e => e.Kind == NetworkActivityKind.RuleFired);
            Assert.IsType<TerminalNode>(fired.Node);
            Assert.Contains(_sink.Events, e => e.Node is RootNode && e.Kind == NetworkActivityKind.Assert);

            // Every Assert step of that one fact shares the terminal event's correlation id.
            var path = _sink.Events.Where(e => e.CorrelationId == fired.CorrelationId).ToList();
            Assert.True(path.Count >= 3);
            Assert.Contains(path, e => e.Node is RootNode);
            Assert.Contains(path, e => e.Node is TerminalNode);
        }

        /// <summary>
        /// A fact that fails the alpha condition reports a miss and never reaches the terminal node.
        /// </summary>
        [Fact]
        public void NonMatchingFact_ReportsMiss_AndNeverFires()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Assert(new Product { Category = "Toys" }).FireAll();

            Assert.Contains(_sink.Events, e => e.Kind == NetworkActivityKind.JoinMiss);
            Assert.DoesNotContain(_sink.Events, e => e.Kind == NetworkActivityKind.RuleFired);
        }

        /// <summary>
        /// Two different facts get two different correlation ids.
        /// </summary>
        [Fact]
        public void DifferentFacts_GetDifferentCorrelationIds()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Assert(
                new Product { Category = "Electronics" },
                new Product { Category = "Electronics" }).FireAll();

            var ids = _sink.Events
                .Where(e => e.Kind == NetworkActivityKind.RuleFired)
                .Select(e => e.CorrelationId)
                .ToList();
            Assert.Equal(2, ids.Count);
            Assert.NotEqual(ids[0], ids[1]);
        }

        /// <summary>
        /// A join reports a hit whose output token inherits the correlation id of the left token.
        /// </summary>
        [Fact]
        public void Join_PropagatesCorrelationIdFromLeftToken()
        {
            var product = new Product { ProductId = 7, Category = "Electronics" };
            var inventory = new Inventory { ProductId = 7, Quantity = 5 };

            _engine.Begin("JoinRule")
                .Where<Product>("P", p => p.Category == "Electronics")
                .And<Inventory>("I", (t, i) => t.Get<Product>("P").ProductId == i.ProductId)
                .Then(t => { });

            _engine.Assert(product, inventory).FireAll();

            Assert.Contains(_sink.Events, e => e.Kind == NetworkActivityKind.JoinHit && e.Node is JoinNode);
            var fired = Assert.Single(_sink.Events, e => e.Kind == NetworkActivityKind.RuleFired);
            Assert.Contains(_sink.Events, e =>
                e.Node is JoinNode && e.Kind == NetworkActivityKind.JoinHit && e.CorrelationId == fired.CorrelationId);
        }

        /// <summary>
        /// Retracting a fact reports a retract step at the root.
        /// </summary>
        [Fact]
        public void Retract_ReportsRetractEvent()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });
            var product = new Product { Category = "Electronics" };
            _engine.Assert(product);
            _sink.Events.Clear();

            _engine.Retract(product);

            Assert.Contains(_sink.Events, e => e.Kind == NetworkActivityKind.Retract);
        }

        /// <summary>
        /// The composite sink fans events out to all its sinks and supports removal.
        /// </summary>
        [Fact]
        public void CompositeSink_FansOutAndSupportsRemove()
        {
            var a = new RecordingSink();
            var b = new RecordingSink();
            var composite = new CompositeActivitySink();
            composite.Add(a);
            composite.Add(b);
            composite.Add(a); // duplicate ignored
            Assert.Equal(2, composite.Count);

            var evt = new NetworkActivityEvent(NetworkActivityKind.Assert, new RootNode(), Guid.NewGuid(), null, DateTimeOffset.UtcNow);
            composite.OnActivity(evt);
            Assert.Single(a.Events);
            Assert.Single(b.Events);

            Assert.True(composite.Remove(a));
            Assert.False(composite.Remove(a));
            composite.OnActivity(evt);
            Assert.Single(a.Events);
            Assert.Equal(2, b.Events.Count);
        }
    }
}
