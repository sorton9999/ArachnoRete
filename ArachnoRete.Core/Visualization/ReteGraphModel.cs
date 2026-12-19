//-----------------------------------------------------------------------
// <copyright file="ReteGraphModel.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System.Collections.Generic;

namespace ArachnoRete.Core.Visualization
{
    /// <summary>
    /// Represents a single node in the exported Rete network graph. Nodes are identified by a stable, generated 
    /// <see cref="Id"/> rather than by reference, so that exporters (DOT, Mermaid, etc.) can render the graph 
    /// without needing to know anything about the underlying Rete node types.
    /// </summary>
    /// <param name="Id">A stable, unique identifier assigned to this node for the duration of a single export.</param>
    /// <param name="Label">A human-readable description of the node, used as the rendered label.</param>
    /// <param name="NodeKind">The simple type name of the underlying Rete node (e.g. "BetaMemory", "TerminalNode").</param>
    /// <param name="RuleNames">
    /// The names of the rules whose terminal nodes are reachable downstream of this node. A count greater than one 
    /// indicates that this node is shared across multiple rules (e.g. via Beta-Node Sharing).
    /// </param>
    /// <param name="LiveItemCount">
    /// The number of facts or tokens currently held by this node at the time the graph was built (e.g. 
    /// <c>AlphaMemory.Facts.Count</c> or <c>ILatentMemory.Tokens.Count()</c>), or <see langword="null"/> for node 
    /// kinds that do not hold their own memory (e.g. <see cref="RootNode"/>, <see cref="TerminalNode"/>). This is a 
    /// point-in-time snapshot and will become stale as soon as the network processes further facts.
    /// </param>
    /// <param name="FireCount">
    /// The number of times the rule associated with this node has fired (i.e. how many "ActivationCompleted" 
    /// events have been recorded for it in the agenda's activity log) at the time the graph was built, or 
    /// <see langword="null"/> for node kinds other than <see cref="TerminalNode"/>, where the concept of 
    /// "firing" does not apply. This is a point-in-time snapshot and will become stale as soon as the rule 
    /// fires again.
    /// </param>
    /// <param name="CacheHits">
    /// The number of times this specific physical node instance was reused from the <c>BetaNodeRegistry</c> 
    /// cache (i.e. a later rule definition requested the same prefix and received this exact node), or 
    /// <see langword="null"/> for node kinds that are not managed by the beta-node cache (e.g. 
    /// <see cref="RootNode"/>, <see cref="TerminalNode"/>, type nodes, alpha memories). A value of <c>0</c> 
    /// means the node was created but has not (yet) been reused by another rule.
    /// </param>
    /// <param name="CacheMisses">
    /// The number of times this specific physical node instance was created as a new cache entry (normally 
    /// exactly <c>1</c>, since a node is only ever created once), or <see langword="null"/> for node kinds 
    /// that are not managed by the beta-node cache.
    /// </param>
    public sealed record ReteGraphNode(
        string Id,
        string Label,
        string NodeKind,
        IReadOnlyList<string> RuleNames,
        int? LiveItemCount = null,
        int? FireCount = null,
        int? CacheHits = null,
        int? CacheMisses = null)
    {
        /// <summary>
        /// Gets whether this node is shared by more than one rule.
        /// </summary>
        public bool IsShared => RuleNames.Count > 1;

        /// <summary>
        /// Gets the predicate labels recorded on the underlying node (e.g. the <c>debugLabel</c> passed to the rule
        /// builder), or an empty list if there are none. A shared node lists the labels of every rule using it.
        /// </summary>
        public IReadOnlyList<string> PredicateLabels { get; init; } = System.Array.Empty<string>();
    }

    /// <summary>
    /// Represents a directed edge between two nodes in the exported Rete network graph.
    /// </summary>
    /// <param name="FromId">The <see cref="ReteGraphNode.Id"/> of the source node.</param>
    /// <param name="ToId">The <see cref="ReteGraphNode.Id"/> of the destination node.</param>
    public sealed record ReteGraphEdge(string FromId, string ToId);

    /// <summary>
    /// An intermediate, exporter-agnostic representation of a Rete network graph. This model is produced by 
    /// <see cref="ReteGraphWalker"/> and consumed by implementations of <see cref="IReteGraphExporter"/> to 
    /// render the network in a specific textual format (DOT, Mermaid, etc.).
    /// </summary>
    public sealed class ReteGraphModel
    {
        /// <summary>
        /// The nodes discovered while walking the Rete network, in traversal order. Each physical node instance 
        /// appears exactly once, even if it is reachable via multiple paths (e.g. a shared beta memory).
        /// </summary>
        public List<ReteGraphNode> Nodes { get; } = new();

        /// <summary>
        /// The edges discovered while walking the Rete network, in traversal order.
        /// </summary>
        public List<ReteGraphEdge> Edges { get; } = new();

        /// <summary>
        /// Optional diagnostic text describing beta-node cache hit/miss performance (e.g. the output of 
        /// <c>BetaNodeRegistry.GetStatistics()</c>), supplied by the caller when available. Exporters may render 
        /// this alongside the graph to summarize how effective Beta-Node Sharing has been for the network. 
        /// <see langword="null"/> when no registry statistics were supplied.
        /// </summary>
        public string? RegistryStatistics { get; set; }
    }
}
