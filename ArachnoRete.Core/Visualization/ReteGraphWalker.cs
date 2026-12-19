//-----------------------------------------------------------------------
// <copyright file="ReteGraphWalker.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace ArachnoRete.Core.Visualization
{
    /// <summary>
    /// Walks a Rete network starting from its <see cref="RootNode"/> and produces an exporter-agnostic 
    /// <see cref="ReteGraphModel"/>. The walk is identity-based rather than path-based: each physical node 
    /// instance is visited and emitted exactly once, even if it is reachable via multiple paths through the 
    /// network. This correctly represents Beta-Node Sharing, where a single beta memory or join node may be 
    /// a successor of more than one predecessor and may feed more than one terminal node.
    /// </summary>
    public static class ReteGraphWalker
    {
        /// <summary>
        /// Builds a map from each physical node to the same id that <see cref="Build"/> assigns it
        /// (n0, n1, ... in depth-first order), so the node on a network activity event can be resolved to a graph node id.
        /// The ids stay valid until the network structure changes.
        /// </summary>
        /// <param name="root">The root of the network.</param>
        /// <returns>A reference-keyed map of node to id.</returns>
        public static Dictionary<IReteNode, string> BuildNodeIdMap(RootNode root)
        {
            var ids = new Dictionary<IReteNode, string>(ReferenceEqualityComparer.Instance);
            int counter = 0;

            void Walk(IReteNode node)
            {
                if (ids.ContainsKey(node)) return;
                ids[node] = $"n{counter++}";
                foreach (var successor in node.Successors) Walk(successor);
            }

            Walk(root);
            return ids;
        }

        /// <summary>
        /// Builds a graph model describing the structure of the Rete network reachable from the given root node.
        /// </summary>
        /// <param name="root">The root node of the Rete network to walk.</param>
        /// <param name="registryStatistics">
        /// Optional diagnostic text describing beta-node cache hit/miss performance (e.g. the output of 
        /// <c>BetaNodeRegistry.GetStatistics()</c>), to be carried along on the resulting <see cref="ReteGraphModel"/> 
        /// for exporters that choose to render it.
        /// </param>
        /// <param name="ruleFireCounts">
        /// Optional mapping from rule name to the number of times that rule has fired (e.g. derived from 
        /// <c>Agenda.GroupActivityLog</c>), used to annotate each <see cref="TerminalNode"/>'s graph node with 
        /// its fire count. Rule names absent from the mapping are treated as never having fired. Pass 
        /// <see langword="null"/> to omit fire-count annotation entirely.
        /// </param>
        /// <param name="nodeHitMissStatistics">
        /// Optional mapping from physical node instance to its recorded (Hits, Misses) counts (e.g. derived from 
        /// <c>BetaNodeRegistry.GetNodeHitMissStatistics()</c>), used to annotate each beta-node-cache-managed 
        /// node (BetaMemory, JoinNode, NotNode, etc.) with its individual cache hit/miss counts. Nodes absent 
        /// from the mapping (e.g. RootNode, TerminalNode, type/alpha nodes) are left unannotated. Pass 
        /// <see langword="null"/> to omit per-node cache statistics entirely.
        /// </param>
        /// <returns>A <see cref="ReteGraphModel"/> describing the discovered nodes and edges.</returns>
        public static ReteGraphModel Build(
            RootNode root,
            string? registryStatistics = null,
            IReadOnlyDictionary<string, int>? ruleFireCounts = null,
            IReadOnlyDictionary<IReteNode, (int Hits, int Misses)>? nodeHitMissStatistics = null)
        {
            var model = new ReteGraphModel { RegistryStatistics = registryStatistics };
            var nodeIds = new Dictionary<IReteNode, string>(ReferenceEqualityComparer.Instance);
            int counter = 0;

            // First pass: assign stable ids and discover nodes/edges via depth-first traversal,
            // short-circuiting whenever a node has already been visited (handles shared nodes and
            // guards against re-walking large shared subgraphs).
            void Walk(IReteNode node)
            {
                if (nodeIds.ContainsKey(node)) return;

                string id = $"n{counter++}";
                nodeIds[node] = id;

                foreach (var successor in node.Successors)
                {
                    bool alreadyVisited = nodeIds.ContainsKey(successor);
                    Walk(successor);
                    model.Edges.Add(new ReteGraphEdge(id, nodeIds[successor]));
                    _ = alreadyVisited; // edge is recorded regardless of whether the successor was newly visited
                }
            }

            Walk(root);

            // Second pass: compute, for every node, the set of rule names reachable downstream. This is what
            // allows a shared node to be labeled with every rule that flows through it.
            var downstreamRuleNames = ComputeDownstreamRuleNames(nodeIds.Keys);

            foreach (var (node, id) in nodeIds)
            {
                var ruleNames = downstreamRuleNames.TryGetValue(node, out var names)
                    ? names.OrderBy(n => n, System.StringComparer.Ordinal).ToArray()
                    : System.Array.Empty<string>();
                int? fireCount = node is TerminalNode terminalNode
                    ? GetFireCount(terminalNode, ruleFireCounts)
                    : null;
                (int? cacheHits, int? cacheMisses) = GetNodeCacheStatistics(node, nodeHitMissStatistics);
                model.Nodes.Add(new ReteGraphNode(
                    id,
                    DescribeNode(node),
                    node.GetType().Name,
                    ruleNames,
                    GetLiveItemCount(node),
                    fireCount,
                    cacheHits,
                    cacheMisses)
                {
                    PredicateLabels = node is IPredicateLabeled labeled ? labeled.PredicateLabels : System.Array.Empty<string>()
                });
            }

            return model;
        }

        /// <summary>
        /// Computes, for each discovered node, the distinct set of rule names belonging to every terminal node 
        /// reachable downstream of it. A node with more than one associated rule name is a shared node.
        /// </summary>
        /// <param name="nodes">The complete set of discovered nodes.</param>
        /// <returns>A mapping from node to the set of downstream rule names.</returns>
        private static Dictionary<IReteNode, HashSet<string>> ComputeDownstreamRuleNames(IEnumerable<IReteNode> nodes)
        {
            var result = new Dictionary<IReteNode, HashSet<string>>(ReferenceEqualityComparer.Instance);

            HashSet<string> Collect(IReteNode node, Dictionary<IReteNode, HashSet<string>> memo)
            {
                if (memo.TryGetValue(node, out var cached)) return cached;

                var names = new HashSet<string>();
                // Seed with this node's own memo entry before recursing, in case of any unexpected cycles;
                // Rete networks are acyclic in practice, but this keeps the walk defensive.
                memo[node] = names;

                if (node is TerminalNode terminal)
                {
                    names.Add(terminal.RuleMetadata.Name);
                }

                foreach (var successor in node.Successors)
                {
                    names.UnionWith(Collect(successor, memo));
                }

                return names;
            }

            foreach (var node in nodes)
            {
                Collect(node, result);
            }

            return result;
        }

        /// <summary>
        /// Produces a human-readable label for a node based on its concrete Rete node type. Falls back to the 
        /// simple type name for node kinds that do not have a specialized description.
        /// </summary>
        /// <param name="node">The node to describe.</param>
        /// <returns>A label suitable for display in an exported graph.</returns>
        private static string DescribeNode(IReteNode node) => node switch
        {
            RootNode => "Root",
            TerminalNode terminal => $"Terminal: {terminal.RuleMetadata.Name}",
            AlphaToBetaAdapter adapter => $"AlphaToBetaAdapter: {adapter.Name}",
            JoinNode => "JoinNode",
            NotNode => "NotNode",
            ExistsNode => "ExistsNode",
            CompositeBetaMemory => "CompositeBetaMemory (OR)",
            BetaMemory => "BetaMemory",
            AlphaMemory => "AlphaMemory",
            _ => DescribeObjectTypeNodeOrDefault(node)
        };

        /// <summary>
        /// Produces a friendly label for generic <c>ObjectTypeNode&lt;T&gt;</c> instances by extracting the 
        /// underlying fact type name, falling back to the simple type name for any other node kind.
        /// </summary>
        /// <param name="node">The node to describe.</param>
        /// <returns>A label describing the node.</returns>
        private static string DescribeObjectTypeNodeOrDefault(IReteNode node)
        {
            var type = node.GetType();
            if (type.IsGenericType && type.Name.StartsWith("ObjectTypeNode", System.StringComparison.Ordinal))
            {
                var factType = type.GetGenericArguments().FirstOrDefault();
                return factType != null ? $"TypeNode<{factType.Name}>" : type.Name;
            }
            return type.Name;
        }

        /// <summary>
        /// Captures a point-in-time snapshot of how many facts or tokens a node is currently holding, for node 
        /// kinds that maintain their own memory. Returns <see langword="null"/> for pass-through node kinds (e.g. 
        /// <see cref="RootNode"/>, join/filter nodes, <see cref="TerminalNode"/>) that do not retain their own 
        /// collection of matches.
        /// </summary>
        /// <param name="node">The node to inspect.</param>
        /// <returns>The current item count, or <see langword="null"/> if not applicable to this node kind.</returns>
        private static int? GetLiveItemCount(IReteNode node) => node switch
        {
            AlphaMemory alphaMemory => alphaMemory.Facts.Count,
            ILatentMemory latentMemory => latentMemory.Tokens.Count(),
            _ => null
        };

        /// <summary>
        /// Looks up the recorded fire count for a terminal node's rule, if a fire-count mapping was supplied.
        /// </summary>
        /// <param name="terminal">The terminal node to look up.</param>
        /// <param name="ruleFireCounts">The rule name -> fire count mapping, or <see langword="null"/>.</param>
        /// <returns>
        /// The recorded fire count, <c>0</c> if a mapping was supplied but the rule has no recorded fires, or 
        /// <see langword="null"/> if no mapping was supplied at all.
        /// </returns>
        private static int? GetFireCount(TerminalNode terminal, IReadOnlyDictionary<string, int>? ruleFireCounts)
        {
            if (ruleFireCounts == null) return null;
            return ruleFireCounts.TryGetValue(terminal.RuleMetadata.Name, out int count) ? count : 0;
        }

        /// <summary>
        /// Looks up the recorded per-node cache hit/miss counts for a node, if a statistics mapping was supplied.
        /// </summary>
        /// <param name="node">The node to look up.</param>
        /// <param name="nodeHitMissStatistics">The node -> (hits, misses) mapping, or <see langword="null"/>.</param>
        /// <returns>
        /// The recorded (hits, misses) pair, or <c>(null, null)</c> if no mapping was supplied or the node is not 
        /// present in it (e.g. because it is not managed by the beta-node cache).
        /// </returns>
        private static (int? Hits, int? Misses) GetNodeCacheStatistics(
            IReteNode node,
            IReadOnlyDictionary<IReteNode, (int Hits, int Misses)>? nodeHitMissStatistics)
        {
            if (nodeHitMissStatistics == null) return (null, null);
            return nodeHitMissStatistics.TryGetValue(node, out var counts) ? (counts.Hits, counts.Misses) : (null, null);
        }
    }
}
