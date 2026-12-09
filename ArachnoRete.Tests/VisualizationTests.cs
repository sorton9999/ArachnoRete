//-----------------------------------------------------------------------
// <copyright file="VisualizationTests.cs">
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
using Xunit;

namespace ArachnoRete.Tests
{
    /// <summary>
    /// Tests for the Rete network visualization functionality, including the identity-based graph walker
    /// (<see cref="ReteGraphWalker"/>) and the DOT/Mermaid exporters. These tests verify that the exported
    /// graph model correctly represents the network topology, including the special case of Beta-Node
    /// Sharing, where a single physical node is reachable from multiple rules and must appear exactly once
    /// in the exported graph, tagged with every rule that flows through it.
    /// </summary>
    public class VisualizationTests : IDisposable
    {
        private readonly ReteEngine _engine;

        public VisualizationTests()
        {
            _engine = new ReteEngine(enableBetaNodeSharing: true, enableBetaNodeStatisticsTracking: true);
        }

        public void Dispose()
        {
            _engine?.ClearBetaNodeCache();
        }

        /// <summary>
        /// Test 1: A single simple rule should produce a graph with a root node, a type node, a beta memory,
        /// and a terminal node, connected by edges representing the propagation path.
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_SingleRule_ProducesExpectedNodesAndEdges()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var model = _engine.BuildNetworkGraph();

            // Assert
            Assert.NotEmpty(model.Nodes);
            Assert.NotEmpty(model.Edges);

            var terminal = Assert.Single(model.Nodes, n => n.NodeKind == "TerminalNode");
            Assert.Equal("Terminal: Rule1", terminal.Label);
            Assert.Contains("Rule1", terminal.RuleNames);
            Assert.False(terminal.IsShared);

            // Root node should be present exactly once.
            Assert.Single(model.Nodes, n => n.NodeKind == "RootNode");
        }

        /// <summary>
        /// JsonGraphExporter should round-trip the graph's nodes and edges, and should match
        /// IReteGraphExporter.Export through the engine's generic ExportNetworkGraph.
        /// </summary>
        [Fact]
        public void JsonGraphExporter_RoundTripsNodesAndEdges()
        {
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });
            var model = _engine.BuildNetworkGraph();
            var exporter = new JsonGraphExporter();

            string json = exporter.Export(model);
            string viaEngine = _engine.ExportNetworkGraph(exporter);

            Assert.Equal(json, viaEngine);
            var loaded = System.Text.Json.JsonSerializer.Deserialize<ReteGraphModel>(json, new System.Text.Json.JsonSerializerOptions
            {
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                PreferredObjectCreationHandling = System.Text.Json.Serialization.JsonObjectCreationHandling.Populate
            });
            Assert.NotNull(loaded);
            Assert.Equal(model.Nodes.Count, loaded!.Nodes.Count);
            Assert.Equal(model.Edges.Count, loaded.Edges.Count);
            Assert.Contains(loaded.Nodes, n => n.NodeKind == "TerminalNode" && n.RuleNames.Contains("Rule1"));
        }

        [Fact]
        public void BuildNetworkGraph_AllEdgeEndpoints_ReferenceKnownNodes()
        {
            // Arrange
            Func<Token, Inventory, bool> joinCondition = (t, i) =>
                i.ProductId == t.Get<Product>("P").ProductId;

            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .And<Inventory>("I", joinCondition)
                .Then(t => { });

            // Act
            var model = _engine.BuildNetworkGraph();
            var knownIds = model.Nodes.Select(n => n.Id).ToHashSet();

            // Assert
            foreach (var edge in model.Edges)
            {
                Assert.Contains(edge.FromId, knownIds);
                Assert.Contains(edge.ToId, knownIds);
            }
        }

        /// <summary>
        /// Test 3: Two rules sharing an identical Where prefix should result in the shared beta node appearing
        /// exactly once in the graph model, tagged with both rule names, while each rule's own terminal node
        /// remains distinct and unshared.
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_TwoRulesWithSharedPrefix_SharedNodeAppearsOnceWithBothRuleNames()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Begin("Rule2")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var model = _engine.BuildNetworkGraph();

            // Assert: exactly two terminal nodes, one per rule, neither shared.
            var terminals = model.Nodes.Where(n => n.NodeKind == "TerminalNode").ToList();
            Assert.Equal(2, terminals.Count);
            Assert.Contains(terminals, n => n.Label == "Terminal: Rule1");
            Assert.Contains(terminals, n => n.Label == "Terminal: Rule2");
            Assert.All(terminals, n => Assert.False(n.IsShared));

            // Assert: at least one non-terminal node is shared by both rules (the shared Where prefix).
            var sharedNodes = model.Nodes
                .Where(n => n.NodeKind != "TerminalNode" && n.NodeKind != "RootNode" && n.IsShared)
                .ToList();
            Assert.NotEmpty(sharedNodes);
            Assert.All(sharedNodes, n =>
            {
                Assert.Contains("Rule1", n.RuleNames);
                Assert.Contains("Rule2", n.RuleNames);
            });
        }

        /// <summary>
        /// Test 4: Two rules with different Where conditions should not share their condition-filtering beta
        /// memory, even though they may still legitimately share upstream type-dispatch nodes (e.g. the
        /// <c>ObjectTypeNode&lt;Product&gt;</c> that both rules pass through before their conditions diverge).
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_TwoRulesWithDifferentConditions_DoNotShareBetaMemory()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Price > 100)
                .Then(t => { });

            _engine.Begin("Rule2")
                .Where<Product>("P", p => p.Price < 50)
                .Then(t => { });

            // Act
            var model = _engine.BuildNetworkGraph();

            // Assert: no BetaMemory node (the condition-filtering node) is shared between the two rules.
            var sharedBetaMemoryNodes = model.Nodes
                .Where(n => n.NodeKind == "BetaMemory" && n.IsShared)
                .ToList();
            Assert.Empty(sharedBetaMemoryNodes);
        }

        /// <summary>
        /// Test 5: After facts are asserted, nodes that hold their own memory (AlphaMemory, BetaMemory) should report 
        /// a live item count reflecting the current number of facts/tokens, while pass-through nodes (RootNode, 
        /// TerminalNode) should report a null live item count since they do not retain their own collection of matches.
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_AfterAssertingFacts_LiveItemCountsReflectCurrentState()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            var product1 = new Product { Id = Guid.NewGuid(), Category = "Electronics" };
            var product2 = new Product { Id = Guid.NewGuid(), Category = "Electronics" };
            _engine.Assert(product1, product2).FireAll();

            // Act
            var model = _engine.BuildNetworkGraph();

            // Assert: the AlphaMemory and BetaMemory feeding Rule1's condition should report 2 live items.
            var alphaMemory = Assert.Single(model.Nodes, n => n.NodeKind == "AlphaMemory");
            Assert.Equal(2, alphaMemory.LiveItemCount);

            var betaMemory = Assert.Single(model.Nodes, n => n.NodeKind == "BetaMemory");
            Assert.Equal(2, betaMemory.LiveItemCount);

            // Assert: pass-through node kinds do not report a live item count.
            var root = Assert.Single(model.Nodes, n => n.NodeKind == "RootNode");
            Assert.Null(root.LiveItemCount);

            var terminal = Assert.Single(model.Nodes, n => n.NodeKind == "TerminalNode");
            Assert.Null(terminal.LiveItemCount);
        }

        /// <summary>
        /// Test 6: BuildNetworkGraph should carry the engine's current beta-node cache hit/miss statistics on the 
        /// resulting model, so that exporters can render them without needing separate access to the engine.
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_CarriesRegistryStatistics()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Begin("Rule2")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var model = _engine.BuildNetworkGraph();

            // Assert
            Assert.False(string.IsNullOrWhiteSpace(model.RegistryStatistics));
            Assert.Equal(_engine.GetBetaNodeRegistryStatistics(), model.RegistryStatistics);
            Assert.Contains("BetaNodeRegistry Statistics", model.RegistryStatistics);
        }

        /// <summary>
        /// Test 7: The DOT exporter should produce a valid-looking digraph containing one node declaration per 
        /// graph node and one edge declaration per graph edge, with the terminal node highlighted.
        /// </summary>
        [Fact]
        public void ExportNetworkToDot_ProducesDigraphWithNodesAndEdges()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var dot = _engine.ExportNetworkToDot();

            // Assert
            Assert.StartsWith("digraph ReteNetwork {", dot.TrimStart());
            Assert.Contains("->", dot);
            Assert.Contains("Terminal: Rule1", dot);
            Assert.Contains("fillcolor=lightgreen", dot);
            Assert.EndsWith("}", dot.TrimEnd());
        }

        /// <summary>
        /// Test 8: The DOT exporter should highlight nodes shared across multiple rules with a distinct fill
        /// color and annotate the label with the sharing rule names.
        /// </summary>
        [Fact]
        public void ExportNetworkToDot_SharedNode_IsHighlightedWithRuleNames()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Begin("Rule2")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var dot = _engine.ExportNetworkToDot();

            // Assert
            Assert.Contains("fillcolor=lightyellow", dot);
            Assert.Contains("shared: Rule1, Rule2", dot);
        }

        /// <summary>
        /// Test 9: The DOT exporter should embed the beta-node registry hit/miss statistics as comment lines 
        /// near the top of the digraph, when the model carries them.
        /// </summary>
        [Fact]
        public void ExportNetworkToDot_EmbedsRegistryStatisticsAsComments()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var dot = _engine.ExportNetworkToDot();

            // Assert
            Assert.Contains("// --- BetaNodeRegistry statistics ---", dot);
            Assert.Contains("BetaNodeRegistry Statistics", dot);
        }

        /// <summary>
        /// Test 10: The Mermaid exporter should produce a flowchart with one node declaration per graph node, 
        /// arrow syntax for edges, and class assignments for terminal nodes.
        /// </summary>
        [Fact]
        public void ExportNetworkToMermaid_ProducesFlowchartWithNodesAndEdges()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var mermaid = _engine.ExportNetworkToMermaid();

            // Assert
            Assert.StartsWith("graph TD", mermaid.TrimStart());
            Assert.Contains("-->", mermaid);
            Assert.Contains("Terminal: Rule1", mermaid);
            Assert.Contains("classDef terminal", mermaid);
            Assert.Contains("class ", mermaid);
        }

        /// <summary>
        /// Test 11: The Mermaid exporter should tag shared nodes with the "shared" class and annotate the label
        /// with the sharing rule names.
        /// </summary>
        [Fact]
        public void ExportNetworkToMermaid_SharedNode_IsTaggedAndLabeled()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Begin("Rule2")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var mermaid = _engine.ExportNetworkToMermaid();

            // Assert
            Assert.Contains("classDef shared", mermaid);
            Assert.Contains("shared: Rule1, Rule2", mermaid);
        }

        /// <summary>
        /// Test 12: The Mermaid exporter should embed the beta-node registry hit/miss statistics as comment lines 
        /// near the top of the flowchart, when the model carries them.
        /// </summary>
        [Fact]
        public void ExportNetworkToMermaid_EmbedsRegistryStatisticsAsComments()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var mermaid = _engine.ExportNetworkToMermaid();

            // Assert
            Assert.Contains("%% --- BetaNodeRegistry statistics ---", mermaid);
            Assert.Contains("BetaNodeRegistry Statistics", mermaid);
        }

        /// <summary>
        /// Test 13: The HTML exporter should produce a complete, well-formed document embedding the vis-network 
        /// library reference, the node/edge data as JSON, and the terminal node's rule name.
        /// </summary>
        [Fact]
        public void ExportNetworkToHtml_ProducesWellFormedDocumentWithEmbeddedGraphData()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var html = _engine.ExportNetworkToHtml();

            // Assert
            Assert.StartsWith("<!DOCTYPE html>", html.TrimStart());
            Assert.Contains("vis-network", html);
            Assert.Contains("new vis.DataSet(", html);
            Assert.Contains("Terminal: Rule1", html);
            Assert.EndsWith("</html>", html.TrimEnd());
        }

        /// <summary>
        /// Test 14: The HTML exporter should visually distinguish nodes shared across multiple rules (e.g. via 
        /// Beta-Node Sharing) by embedding the shared-node color and an on-graph marker indicating the share count.
        /// </summary>
        [Fact]
        public void ExportNetworkToHtml_SharedNode_IsColoredAndMarked()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Begin("Rule2")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var html = _engine.ExportNetworkToHtml();

            // Assert
            Assert.Contains("#ffffa0", html);
            Assert.Contains("shared x2", html);
        }

        /// <summary>
        /// Test 15: The HTML exporter should embed the live item count notation (e.g. [2]) on a node's label after 
        /// facts have been asserted, and should render the registry statistics panel when available.
        /// </summary>
        [Fact]
        public void ExportNetworkToHtml_ShowsLiveItemCountAndRegistryStatisticsPanel()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            var product1 = new Product { Id = Guid.NewGuid(), Category = "Electronics" };
            var product2 = new Product { Id = Guid.NewGuid(), Category = "Electronics" };
            _engine.Assert(product1, product2).FireAll();

            // Act
            var html = _engine.ExportNetworkToHtml();

            // Assert
            Assert.Contains("[2]", html);
            Assert.Contains("id=\"registry-stats\"", html);
            Assert.Contains("BetaNodeRegistry Statistics", html);
        }

        /// <summary>
        /// Test 16: ExportNetworkGraph should throw when given a null exporter, guarding callers against a 
        /// silent null-reference failure deeper in the export pipeline.
        /// </summary>
        [Fact]
        public void ExportNetworkGraph_NullExporter_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _engine.ExportNetworkGraph(null!));
        }

        /// <summary>
        /// Test 17: Building the graph twice in succession (without any network changes in between) should
        /// yield structurally identical models, confirming the walker is deterministic and side-effect free.
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_CalledTwice_ProducesStructurallyIdenticalModel()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var first = _engine.BuildNetworkGraph();
            var second = _engine.BuildNetworkGraph();

            // Assert
            Assert.Equal(first.Nodes.Count, second.Nodes.Count);
            Assert.Equal(first.Edges.Count, second.Edges.Count);
            Assert.Equal(
                first.Nodes.Select(n => n.Label).OrderBy(l => l),
                second.Nodes.Select(n => n.Label).OrderBy(l => l));
        }

        /// <summary>
        /// Test 18: After a rule fires N times (across N distinct, non-duplicate activations), its terminal
        /// node's FireCount should reflect that count, while a rule that has never fired should show 0.
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_AfterRuleFires_TerminalNodeFireCountReflectsActivationCount()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Begin("Rule2")
                .Where<Product>("P", p => p.Category == "Furniture")
                .Then(t => { });

            var product1 = new Product { Id = Guid.NewGuid(), Category = "Electronics" };
            var product2 = new Product { Id = Guid.NewGuid(), Category = "Electronics" };
            _engine.Assert(product1, product2).FireAll();

            // Act
            var model = _engine.BuildNetworkGraph();

            // Assert
            var rule1Terminal = Assert.Single(model.Nodes, n => n.NodeKind == "TerminalNode" && n.Label == "Terminal: Rule1");
            var rule2Terminal = Assert.Single(model.Nodes, n => n.NodeKind == "TerminalNode" && n.Label == "Terminal: Rule2");
            Assert.Equal(2, rule1Terminal.FireCount);
            Assert.Equal(0, rule2Terminal.FireCount);
        }

        /// <summary>
        /// Test 19: Non-terminal nodes should never carry a fire count, since the concept of "firing" only
        /// applies to a rule's terminal node.
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_NonTerminalNodes_HaveNullFireCount()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Assert(new Product { Id = Guid.NewGuid(), Category = "Electronics" }).FireAll();

            // Act
            var model = _engine.BuildNetworkGraph();

            // Assert
            Assert.All(model.Nodes.Where(n => n.NodeKind != "TerminalNode"), n => Assert.Null(n.FireCount));
        }

        /// <summary>
        /// Test 20: The DOT, Mermaid, and HTML exporters should all render the terminal node's fire count once
        /// the rule has fired.
        /// </summary>
        [Fact]
        public void Exporters_RenderFireCountOnTerminalNode_AfterRuleFires()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            _engine.Assert(new Product { Id = Guid.NewGuid(), Category = "Electronics" }).FireAll();

            // Act
            var dot = _engine.ExportNetworkToDot();
            var mermaid = _engine.ExportNetworkToMermaid();
            var html = _engine.ExportNetworkToHtml();

            // Assert
            Assert.Contains("fired: 1x", dot);
            Assert.Contains("fired: 1x", mermaid);
            Assert.Contains("fired: 1x", html);
        }

        /// <summary>
        /// Test 21: A node shared via Beta-Node Sharing (e.g. a cached node reused by a second rule with an
        /// identical prefix) should carry a cache hit count of at least 1 on the graph model, reflecting the
        /// reuse recorded by the BetaNodeRegistry, with exactly 1 recorded miss (its original creation). Beta-node
        /// sharing keys on predicate delegate identity, so both rules must use the exact same predicate instance
        /// for their shared BetaMemory to actually be reused rather than merely their upstream type/alpha nodes.
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_SharedNode_HasCacheHitRecorded()
        {
            // Arrange
            Func<Product, bool> isElectronics = p => p.Category == "Electronics";

            _engine.Begin("Rule1")
                .Where<Product>("P", isElectronics)
                .Then(t => { });

            _engine.Begin("Rule2")
                .Where<Product>("P", isElectronics)
                .Then(t => { });

            // Act
            var model = _engine.BuildNetworkGraph();

            // Assert
            var cachedSharedNodes = model.Nodes.Where(n => n.IsShared && n.CacheHits.HasValue).ToList();
            Assert.NotEmpty(cachedSharedNodes);
            Assert.All(cachedSharedNodes, n =>
            {
                Assert.True(n.CacheHits > 0);
                Assert.Equal(1, n.CacheMisses);
            });
        }

        /// <summary>
        /// Test 22: Node kinds that are not managed by the BetaNodeRegistry cache (e.g. RootNode, TerminalNode)
        /// should never carry cache hit/miss counts.
        /// </summary>
        [Fact]
        public void BuildNetworkGraph_UncachedNodeKinds_HaveNullCacheCounts()
        {
            // Arrange
            _engine.Begin("Rule1")
                .Where<Product>("P", p => p.Category == "Electronics")
                .Then(t => { });

            // Act
            var model = _engine.BuildNetworkGraph();

            // Assert
            Assert.All(
                model.Nodes.Where(n => n.NodeKind == "RootNode" || n.NodeKind == "TerminalNode"),
                n =>
                {
                    Assert.Null(n.CacheHits);
                    Assert.Null(n.CacheMisses);
                });
        }

        /// <summary>
        /// Test 23: The DOT, Mermaid, and HTML exporters should all render the per-node cache hit/miss notation
        /// for a shared node.
        /// </summary>
        [Fact]
        public void Exporters_RenderPerNodeCacheHitMissCounts_ForSharedNode()
        {
            // Arrange
            Func<Product, bool> isElectronics = p => p.Category == "Electronics";

            _engine.Begin("Rule1")
                .Where<Product>("P", isElectronics)
                .Then(t => { });

            _engine.Begin("Rule2")
                .Where<Product>("P", isElectronics)
                .Then(t => { });

            // Act
            var dot = _engine.ExportNetworkToDot();
            var mermaid = _engine.ExportNetworkToMermaid();
            var html = _engine.ExportNetworkToHtml();

            // Assert
            Assert.Contains("cache: 1H/1M", dot);
            Assert.Contains("cache: 1H/1M", mermaid);
            Assert.Contains("cache: 1H/1M", html);
        }
    }
}
