//-----------------------------------------------------------------------
// <copyright file="ActivityDetailTests.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using ArachnoRete.Core;
using ArachnoRete.Core.Telemetry;
using ArachnoRete.Core.Visualization;
using System;
using System.Linq;
using Xunit;

namespace ArachnoRete.Tests
{
    /// <summary>
    /// Tests for event classification, cause tracking, node id mapping and payload description.
    /// </summary>
    [Collection("NetworkActivity")]
    public class ActivityDetailTests
    {
        private sealed class Sample : Fact
        {
            public string Name2 { get; set; } = "abc";
            public int Count { get; set; } = 7;
        }

        [Fact]
        public void IsExit_And_IsMatchWithdrawn_AreDistinct()
        {
            var root = new RootNode();
            var exit = new NetworkActivityEvent(NetworkActivityKind.Retract, root, Guid.NewGuid(), null, DateTimeOffset.UtcNow);
            Assert.True(exit.IsExit);
            Assert.False(exit.IsMatchWithdrawn);
            Assert.False(new NetworkActivityEvent(NetworkActivityKind.Assert, root, Guid.NewGuid(), null, DateTimeOffset.UtcNow).IsExit);
            Assert.True(new NetworkActivityEvent(NetworkActivityKind.Assert, root, Guid.NewGuid(), null, DateTimeOffset.UtcNow).IsEntry);
        }

        [Fact]
        public void Publish_StampsCause_OnlyWhenDifferentFromOwnId()
        {
            var sink = new QueuedActivitySink();
            var previous = NetworkActivity.Sink;
            NetworkActivity.Sink = sink;
            try
            {
                var root = new RootNode();
                var cause = new Sample();
                var other = new Sample();
                using (NetworkActivity.BeginCause(cause))
                {
                    NetworkActivity.Publish(NetworkActivityKind.Assert, root, cause);
                    NetworkActivity.Publish(NetworkActivityKind.Assert, root, other);
                }
                NetworkActivity.Publish(NetworkActivityKind.Assert, root, other);

                sink.TryRead(out var own);
                sink.TryRead(out var caused);
                sink.TryRead(out var after);
                Assert.Equal(Guid.Empty, own!.CausedBy);
                Assert.NotEqual(Guid.Empty, caused!.CausedBy);
                Assert.NotEqual(caused.CorrelationId, caused.CausedBy);
                Assert.Equal(Guid.Empty, after!.CausedBy);
                Assert.True(caused.Sequence > own.Sequence);
            }
            finally
            {
                NetworkActivity.Sink = previous;
            }
        }

        [Fact]
        public void BuildNodeIdMap_MatchesGraphModelIds()
        {
            var root = new RootNode();
            var ids = ReteGraphWalker.BuildNodeIdMap(root);
            Assert.Equal("n0", ids[root]);
            Assert.Equal(ReteGraphWalker.Build(root).Nodes.Count, ids.Count);
        }

        [Fact]
        public void Describer_KeepsLongText_UpToConfiguredLimit()
        {
            var fact = new LongFact();
            var token = new Token("L", fact);

            Assert.Contains(new string('x', 200), DefaultPayloadDescriber.Instance.Summarize(token));
            Assert.Contains(new string('x', 200), new DefaultPayloadDescriber(0).Summarize(token));
            var cut = new DefaultPayloadDescriber(20).Summarize(token);
            Assert.Contains("...", cut);
            Assert.DoesNotContain(new string('x', 50), cut);
            Assert.Throws<ArgumentOutOfRangeException>(() => new DefaultPayloadDescriber(2));
        }

        private sealed class LongFact : Fact
        {
            public override string ToString() => new string('x', 200);
        }

        [Fact]
        public void Describer_ListsTokenBindings_AndFactProperties()
        {
            var token = new Token("S", new Sample());
            var d = DefaultPayloadDescriber.Instance;

            Assert.Contains("S=", d.Summarize(token));

            var tree = d.Describe(token);
            var s = Assert.Single(tree.Children);
            Assert.Equal("S", s.Name);
            Assert.Contains(s.Children, c => c.Name == "Count" && c.Value == "7");
            Assert.Contains(s.Children, c => c.Name == "Name2" && c.Value == "abc");
        }
    }
}
