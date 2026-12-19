//-----------------------------------------------------------------------
// <copyright file="DebugLabelTests.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using ArachnoRete.Core;
using ArachnoRete.Core.Visualization;
using ArachnoRete.Engine;
using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace ArachnoRete.Tests
{
    /// <summary>
    /// Tests for predicate debug labels: storage on nodes, propagation to the graph model, and rendering
    /// by the HTML, Mermaid, DOT and JSON exporters.
    /// </summary>
    public class DebugLabelTests : IDisposable
    {
        private readonly ReteEngine _engine;

        public DebugLabelTests()
        {
            _engine = new ReteEngine(enableBetaNodeSharing: true, enableBetaNodeStatisticsTracking: true);
        }

        public void Dispose()
        {
            _engine?.ClearBetaNodeCache();
        }

        private static ReteGraphModel ModelWithLabels(params string[] labels)
        {
            var model = new ReteGraphModel();
            model.Nodes.Add(new ReteGraphNode("n0", "JoinNode", "JoinNode", Array.Empty<string>())
            {
                DebugLabels = labels
            });
            return model;
        }

        // ---- Node storage ----

        [Fact]
        public void Nodes_ImplementIDebugLabeled()
        {
            Func<Token, object, bool> cond = (t, f) => true;
            Assert.IsAssignableFrom<IDebugLabeled>(new JoinNode(null, null, "J", cond));
            Assert.IsAssignableFrom<IDebugLabeled>(new NotNode("N", cond));
            Assert.IsAssignableFrom<IDebugLabeled>(new ExistsNode("E", cond));
            Assert.IsAssignableFrom<IDebugLabeled>(new IndexedExistsNode("I", t => 1, f => 1));
        }

        [Fact]
        public void AddDebugLabel_IgnoresNullBlankAndDuplicates_PreservesOrder()
        {
            IDebugLabeled node = new ExistsNode("E", (t, f) => true);

            node.AddDebugLabel(null);
            node.AddDebugLabel("");
            node.AddDebugLabel("   ");
            node.AddDebugLabel("first");
            node.AddDebugLabel("second");
            node.AddDebugLabel("first");

            Assert.Equal(new[] { "first", "second" }, node.DebugLabels);
        }

        [Fact]
        public void AddDebugLabel_IsThreadSafe()
        {
            IDebugLabeled node = new JoinNode(null, null, "J", (t, f) => true);

            Parallel.For(0, 200, i => node.AddDebugLabel($"label{i % 20}"));

            Assert.Equal(20, node.DebugLabels.Count);
        }

        [Fact]
        public void DebugLabels_ReturnsSnapshot()
        {
            IDebugLabeled node = new JoinNode(null, null, "J", (t, f) => true);
            node.AddDebugLabel("a");
            var snapshot = node.DebugLabels;

            node.AddDebugLabel("b");

            Assert.Single(snapshot);
            Assert.Equal(2, node.DebugLabels.Count);
        }

        // ---- Builder -> graph model ----

        [Fact]
        public void BuildNetworkGraph_AndWithDebugLabel_LabelsJoinNode()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Price > 1)
                .And<Sensor>("S", (t, s) => s.IsTriggered, "sensor triggered")
                .Then(t => { });

            var model = _engine.BuildNetworkGraph();

            var join = Assert.Single(model.Nodes, n => n.DebugLabels.Count > 0);
            Assert.Equal("JoinNode", join.NodeKind);
            Assert.Equal(new[] { "sensor triggered" }, join.DebugLabels);
        }

        [Fact]
        public void BuildNetworkGraph_NotWithDebugLabel_LabelsNotNode()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Price > 1)
                .Not<Sensor>("S", (t, s) => s.IsTriggered, "no triggered sensor")
                .Then(t => { });

            var model = _engine.BuildNetworkGraph();

            var node = Assert.Single(model.Nodes, n => n.DebugLabels.Count > 0);
            Assert.Equal("NotNode", node.NodeKind);
            Assert.Equal("no triggered sensor", Assert.Single(node.DebugLabels));
        }

        [Fact]
        public void BuildNetworkGraph_ExistsWithDebugLabel_LabelsExistsNode()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Price > 1)
                .Exists<Sensor>("S", (t, s) => s.IsTriggered, "some sensor triggered")
                .Then(t => { });

            var model = _engine.BuildNetworkGraph();

            var node = Assert.Single(model.Nodes, n => n.DebugLabels.Count > 0);
            Assert.Contains(node.NodeKind, new[] { "ExistsNode", "IndexedExistsNode" });
            Assert.Equal("some sensor triggered", Assert.Single(node.DebugLabels));
        }

        [Fact]
        public void BuildNetworkGraph_OrWithDebugLabel_LabelsJoinNode()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Price > 1)
                .Or<Sensor>("S", "either sensor", (t, s) => s.IsTriggered, (t, s) => s.Type == "x")
                .Then(t => { });

            var model = _engine.BuildNetworkGraph();

            var node = Assert.Single(model.Nodes, n => n.DebugLabels.Count > 0);
            Assert.Equal("either sensor", Assert.Single(node.DebugLabels));
        }

        [Fact]
        public void BuildNetworkGraph_NoExplicitDebugLabel_UsesCapturedPredicateText()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Price > 1)
                .And<Sensor>("S", (t, s) => s.IsTriggered)
                .Then(t => { });

            var model = _engine.BuildNetworkGraph();

            var join = Assert.Single(model.Nodes, n => n.DebugLabels.Count > 0);
            Assert.Equal("JoinNode", join.NodeKind);
            Assert.Equal("(t, s) => s.IsTriggered", Assert.Single(join.DebugLabels));
        }

        [Fact]
        public void BuildNetworkGraph_NoPredicateNodes_HaveEmptyLabels()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Price > 1)
                .Then(t => { });

            var model = _engine.BuildNetworkGraph();

            Assert.All(model.Nodes, n => Assert.Empty(n.DebugLabels));
        }

        [Fact]
        public void BuildNetworkGraph_SharedJoinNode_AccumulatesLabelsFromEveryRule()
        {
            Func<Product, bool> where = p => p.Price > 1;
            Func<Token, Sensor, bool> join = (t, s) => s.IsTriggered;

            _engine.Begin("Rule1").Where("P", where).And("S", join, "label one").Then(t => { });
            _engine.Begin("Rule2").Where("P", where).And("S", join, "label two").Then(t => { });

            var model = _engine.BuildNetworkGraph();

            var labeled = model.Nodes.Where(n => n.NodeKind == "JoinNode" && n.DebugLabels.Count > 0).ToList();
            var shared = Assert.Single(labeled);
            Assert.Equal(new[] { "label one", "label two" }, shared.DebugLabels);
            Assert.True(shared.IsShared);
        }

        [Fact]
        public void ReteGraphNode_DebugLabels_DefaultsToEmpty()
        {
            var node = new ReteGraphNode("n0", "Root", "RootNode", Array.Empty<string>());

            Assert.NotNull(node.DebugLabels);
            Assert.Empty(node.DebugLabels);
        }

        // ---- Exporters ----

        [Fact]
        public void MermaidExporter_RendersPredicates()
        {
            string output = new MermaidGraphExporter().Export(ModelWithLabels("a > b", "c < d"));

            Assert.Contains("[predicates: a > b; c < d]", output);
        }

        [Fact]
        public void DotExporter_RendersPredicates()
        {
            string output = new DotGraphExporter().Export(ModelWithLabels("a > b", "c < d"));

            Assert.Contains("\\n[predicates: a > b; c < d]", output);
        }

        [Fact]
        public void HtmlExporter_RendersPredicatesInTooltip()
        {
            string output = new HtmlGraphExporter().Export(ModelWithLabels("a > b"));

            Assert.Contains("Predicates: a > b", output);
        }

        [Fact]
        public void JsonExporter_IncludesDebugLabels()
        {
            string json = new JsonGraphExporter().Export(ModelWithLabels("a > b", "c < d"));

            using var doc = JsonDocument.Parse(json);
            var labels = doc.RootElement.GetProperty("nodes")[0].GetProperty("debugLabels");
            Assert.Equal(new[] { "a > b", "c < d" }, labels.EnumerateArray().Select(e => e.GetString()).ToArray());
        }

        [Fact]
        public void Exporters_WithoutLabels_OmitPredicateText()
        {
            var model = ModelWithLabels();

            Assert.DoesNotContain("predicates", new MermaidGraphExporter().Export(model));
            Assert.DoesNotContain("predicates", new DotGraphExporter().Export(model));
            Assert.DoesNotContain("Predicates", new HtmlGraphExporter().Export(model));
        }
    }
}
