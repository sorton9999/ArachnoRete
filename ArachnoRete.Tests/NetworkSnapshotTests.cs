// <copyright file="NetworkSnapshotTests.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using ArachnoRete.Core;
using ArachnoRete.Core.Telemetry;
using ArachnoRete.Core.Visualization;
using ArachnoRete.Engine;
using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace ArachnoRete.Tests
{
    /// <summary>Tests for <c>CaptureSnapshot</c>, the history ring and the engine gate.</summary>
    [Collection("NetworkActivity")]
    public class NetworkSnapshotTests : IDisposable
    {
        private readonly ReteEngine _engine = new(new ReteEngineOptions
        {
            EnableLiveActivityTracking = true,
            EnableSnapshots = true,
            SnapshotHistoryCapacity = 50
        });

        public void Dispose()
        {
            _engine.DisableLiveActivityTracking();
            _engine.ClearBetaNodeCache();
        }

        private void AddRule()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });
        }

        [Fact]
        public void Capture_ContainsGraph_Items_AndEvents()
        {
            AddRule();
            _engine.Assert(new Product { Category = "Electronics" }).FireAll();

            var snap = _engine.CaptureSnapshot();

            Assert.NotEmpty(snap.Graph.Nodes);
            Assert.Contains(snap.NodeItems.Values, n => n.TotalCount > 0 && n.Items.Count > 0);
            Assert.Contains(snap.Events, e => e.IsEntry);
            Assert.Contains(snap.Events, e => e.Kind == NetworkActivityKind.RuleFired);
            Assert.True(snap.LastSequence >= snap.FirstSequence);
            Assert.All(snap.Events.Where(e => e.NodeId != null), e => Assert.Contains(snap.Graph.Nodes, n => n.Id == e.NodeId));
        }

        [Fact]
        public void Snapshot_IsFrozen_AndLatestIsReplaced()
        {
            AddRule();
            var product = new Product { Category = "Electronics" };
            _engine.Assert(product).FireAll();
            var first = _engine.CaptureSnapshot();
            int before = first.NodeItems.Values.Sum(n => n.TotalCount);

            _engine.Assert(new Product { Category = "Electronics" }).FireAll();

            Assert.Equal(before, first.NodeItems.Values.Sum(n => n.TotalCount));
            var second = _engine.CaptureSnapshot();
            Assert.Same(second, _engine.LatestSnapshot);
            Assert.NotSame(first, second);
            Assert.True(second.NodeItems.Values.Sum(n => n.TotalCount) > before);
        }

        [Fact]
        public void Options_LimitItemsAndEvents()
        {
            AddRule();
            for (int i = 0; i < 5; i++) _engine.Assert(new Product { Category = "Electronics" });
            _engine.FireAll();

            var snap = _engine.CaptureSnapshot(new NetworkSnapshotOptions { MaxItemsPerNode = 2, MaxEvents = 3 });

            Assert.True(snap.Events.Count <= 3);
            Assert.All(snap.NodeItems.Values, n => Assert.True(n.Items.Count <= 2));
            Assert.Contains(snap.NodeItems.Values, n => n.IsTruncated);

            var none = _engine.CaptureSnapshot(new NetworkSnapshotOptions { IncludeItems = false, MaxEvents = 0 });
            Assert.Empty(none.NodeItems);
            Assert.Empty(none.Events);
        }

        [Fact]
        public void History_IsBoundedByCapacity()
        {
            AddRule();
            for (int i = 0; i < 30; i++) _engine.Assert(new Product { Category = "Electronics" });
            _engine.FireAll();

            Assert.True(_engine.CaptureSnapshot().Events.Count <= 50);
        }

        [Fact]
        public void Capture_WithoutLiveTracking_HasNoEvents()
        {
            var plain = new ReteEngine(new ReteEngineOptions { EnableSnapshots = true });
            plain.Begin("R").Where<Product>("P", p => p.Category == "Electronics").Then(t => { });
            plain.Assert(new Product { Category = "Electronics" }).FireAll();

            var snap = plain.CaptureSnapshot();

            Assert.Empty(snap.Events);
            Assert.NotEmpty(snap.Graph.Nodes);
            plain.ClearBetaNodeCache();
        }

        [Fact]
        public void Capture_Throws_WhenSnapshotsNotEnabled()
        {
            var off = new ReteEngine();
            Assert.Throws<InvalidOperationException>(() => off.CaptureSnapshot());
            Assert.Throws<InvalidOperationException>(() => { _ = off.RequestSnapshotAsync(); return 0; });
            off.ClearBetaNodeCache();
        }

        [Fact]
        public async Task Request_FromAnotherThread_IsServedAtNextEngineOperation()
        {
            AddRule();
            _engine.Assert(new Product { Category = "Electronics" }).FireAll();

            var pending = _engine.RequestSnapshotAsync();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!pending.IsCompleted && DateTime.UtcNow < deadline)
            {
                _engine.Assert(new Product { Category = "Electronics" });
                await Task.Delay(5);
            }

            Assert.True(pending.IsCompleted);
            var snap = await pending;
            Assert.NotEmpty(snap.Graph.Nodes);
            Assert.Same(snap, _engine.LatestSnapshot);
        }

        [Fact]
        public void Snapshot_SerializesToJson()
        {
            AddRule();
            _engine.Assert(new Product { Category = "Electronics" }).FireAll();

            string json = System.Text.Json.JsonSerializer.Serialize(_engine.CaptureSnapshot());

            Assert.Contains("\"Graph\"", json);
            Assert.Contains("\"Events\"", json);
        }

        [Fact]
        public void Snapshot_RoundTripsThroughJson_AndExportsToHtml()
        {
            AddRule();
            _engine.Assert(new Product { Category = "Electronics" }).FireAll();
            var original = _engine.CaptureSnapshot();

            var loaded = NetworkSnapshotJson.Deserialize(NetworkSnapshotJson.Serialize(original));

            Assert.Equal(original.Graph.Nodes.Count, loaded.Graph.Nodes.Count);
            Assert.Equal(original.Graph.Edges.Count, loaded.Graph.Edges.Count);
            Assert.Equal(original.Events.Count, loaded.Events.Count);
            Assert.Equal(original.NodeItems.Count, loaded.NodeItems.Count);
            string html = NetworkSnapshotJson.Export(loaded, new HtmlGraphExporter());
            Assert.Equal(new HtmlGraphExporter().Export(original.Graph), html);
        }

        [Fact]
        public void SnapshotHtml_HasSidePanel_AndLeavesPlainExportUnchanged()
        {
            AddRule();
            _engine.Assert(new Product { Category = "Electronics" }).FireAll();
            var snap = _engine.CaptureSnapshot();
            var exporter = new HtmlGraphExporter();

            string withPanel = exporter.Export(snap);
            string plain = exporter.Export(snap.Graph);

            Assert.Contains("id=\"side\"", withPanel);
            Assert.Contains("const snap =", withPanel);
            Assert.Contains("function highlight", withPanel);
            Assert.Contains("\"isEntry\":true", withPanel);
            Assert.DoesNotContain("id=\"side\"", plain);
            Assert.DoesNotContain("const snap =", plain);
        }

        [Fact]
        public void SnapshotHtml_EscapesScriptEndTags_InData()
        {
            var graph = new ReteGraphModel();
            graph.Nodes.Add(new ReteGraphNode("n0", "Root", "RootNode", Array.Empty<string>()));
            var events = new[]
            {
                new SnapshotEvent(1, NetworkActivityKind.Assert, "n0", Guid.NewGuid(), Guid.Empty, DateTimeOffset.UtcNow, true, false, false, "</script><b>x</b>")
            };
            var snap = new NetworkSnapshot(DateTimeOffset.UtcNow, graph, new System.Collections.Generic.Dictionary<string, SnapshotNodeItems>(), events);

            string html = new HtmlGraphExporter().Export(snap);

            Assert.DoesNotContain("</script><b>", html);
        }

        [Fact]
        public void RingBuffer_KeepsLastEvents_OldestFirst()
        {
            var ring = new RingBufferActivitySink(3);
            for (int i = 1; i <= 5; i++)
            {
                ring.OnActivity(new NetworkActivityEvent(NetworkActivityKind.Assert, null, Guid.Empty, null, DateTimeOffset.UtcNow, i));
            }

            Assert.Equal(new long[] { 3, 4, 5 }, ring.ToList().Select(e => e.Sequence).ToArray());
            Assert.Throws<ArgumentOutOfRangeException>(() => new RingBufferActivitySink(0));
        }
    }
}
