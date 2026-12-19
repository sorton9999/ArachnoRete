//-----------------------------------------------------------------------
// <copyright file="HtmlGraphExporter.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ArachnoRete.Core.Visualization
{
    /// <summary>
    /// Renders a <see cref="ReteGraphModel"/> as a single, self-contained HTML document that can be opened directly
    /// in a browser (double-click the file, or serve it from a web server) with no local dependencies beyond an
    /// internet connection to load the <c>vis-network</c> rendering library from its CDN. The resulting page shows
    /// an interactive, pannable/zoomable node-link diagram of the Rete network: nodes can be dragged to rearrange
    /// the layout, hovering shows the node kind and associated rule names, and nodes shared by multiple rules
    /// (e.g. via Beta-Node Sharing) are highlighted and clearly labeled.
    /// </summary>
    public sealed partial class HtmlGraphExporter : IReteGraphExporter
    {
        /// <summary>
        /// The version of the <c>vis-network</c> library loaded from the unpkg CDN.
        /// </summary>
        private const string VisNetworkCdnUrl = "https://unpkg.com/vis-network@9.1.9/standalone/umd/vis-network.min.js";

        /// <summary>
        /// JSON serializer options used to embed graph data into the generated page. Property names are kept as 
        /// camelCase for idiomatic JavaScript consumption, and all strings are HTML-safely encoded to guard 
        /// against rule or fact names that happen to contain characters significant to HTML or <c>&lt;script&gt;</c> 
        /// parsing (e.g. a rule literally named <c>&lt;/script&gt;</c>).
        /// </summary>
        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>
        /// Exports the specified ReteGraphModel to an HTML document for interactive visualization. 
        /// </summary>
        /// <param name="model">The ReteGraphModel containing the nodes and edges to export.</param>
        /// <returns>An HTML string representing the visualized graph.</returns>
        public string Export(ReteGraphModel model)
        {
            return Render(model, null);
        }

        /// <summary>
        /// Builds the page for a graph, adding the snapshot side panel when a snapshot is supplied.
        /// </summary>
        /// <param name="model">The graph to draw.</param>
        /// <param name="snapshot">Optional snapshot whose events and items are shown beside the graph.</param>
        /// <returns>The HTML document.</returns>
        private string Render(ReteGraphModel model, NetworkSnapshot? snapshot)
        {
            var visNodes = model.Nodes.Select(node => new VisNode(
                Id: node.Id,
                Label: BuildLabel(node),
                Title: BuildTooltip(node),
                Color: DescribeColor(node),
                Shape: node.NodeKind == "TerminalNode" ? "box" : "ellipse")).ToList();

            var visEdges = model.Edges.Select(edge => new VisEdge(edge.FromId, edge.ToId)).ToList();

            string nodesJson = JsonSerializer.Serialize(visNodes, SerializerOptions);
            string edgesJson = JsonSerializer.Serialize(visEdges, SerializerOptions);

            var sharedCount = model.Nodes.Count(n => n.NodeKind != "TerminalNode" && n.IsShared);
            var terminalCount = model.Nodes.Count(n => n.NodeKind == "TerminalNode");

            var html = new StringBuilder();
            html.AppendLine("<!DOCTYPE html>");
            html.AppendLine("<html lang=\"en\">");
            html.AppendLine("<head>");
            html.AppendLine("  <meta charset=\"utf-8\" />");
            html.AppendLine("  <title>ArachnoRete Network Visualizer</title>");
            html.AppendLine($"  <script src=\"{VisNetworkCdnUrl}\"></script>");
            html.AppendLine("  <style>");
            html.AppendLine("    html, body { margin: 0; padding: 0; height: 100%; font-family: Segoe UI, Helvetica, Arial, sans-serif; }");
            html.AppendLine("    #header { padding: 10px 16px; background: #1e1e2e; color: #f0f0f0; display: flex; align-items: center; gap: 16px; }");
            html.AppendLine("    #header h1 { font-size: 16px; margin: 0; font-weight: 600; }");
            html.AppendLine("    #header span { font-size: 12px; color: #bbbbbb; }");
            html.AppendLine("    #network { width: 100%; height: calc(100% - 46px); background: #fafafa; }");
            html.AppendLine("    .legend-swatch { display: inline-block; width: 10px; height: 10px; border-radius: 2px; margin-right: 4px; vertical-align: middle; }");
            html.AppendLine("    #registry-stats { margin: 0; padding: 8px 16px; background: #2a2a3a; color: #d8d8d8; font-size: 11px; white-space: pre-wrap; }");
            html.AppendLine("  </style>");
            if (snapshot != null)
            {
                html.AppendLine("  <style>");
                html.AppendLine(SnapshotCss());
                html.AppendLine("  </style>");
            }
            html.AppendLine("</head>");
            html.AppendLine("<body>");
            html.AppendLine("  <div id=\"header\">");
            html.AppendLine("    <h1>ArachnoRete Network Visualizer</h1>");
            html.AppendLine($"    <span>{visNodes.Count} nodes &middot; {visEdges.Count} edges &middot; {terminalCount} rule(s) &middot; {sharedCount} shared node(s)</span>");
            html.AppendLine("    <span><span class=\"legend-swatch\" style=\"background:#add8e6\"></span>Live item count shown as [n]</span>");
            html.AppendLine("    <span><span class=\"legend-swatch\" style=\"background:#90ee90\"></span>Terminal (rule)</span>");
            html.AppendLine("    <span><span class=\"legend-swatch\" style=\"background:#ffffa0\"></span>Shared (Beta-Node Sharing)</span>");
            html.AppendLine("    <span><span class=\"legend-swatch\" style=\"background:#d0d0d0\"></span>Network node</span>");
            html.AppendLine("  </div>");
            if (!string.IsNullOrWhiteSpace(model.RegistryStatistics))
            {
                html.AppendLine("  <pre id=\"registry-stats\">" + System.Net.WebUtility.HtmlEncode(model.RegistryStatistics.Trim()) + "</pre>");
            }
            html.AppendLine("  <div id=\"network\"></div>");
            if (snapshot != null)
            {
                html.AppendLine("  <div id=\"side\"></div>");
            }
            html.AppendLine("  <script>");
            html.AppendLine($"    const nodes = new vis.DataSet({nodesJson});");
            html.AppendLine($"    const edges = new vis.DataSet({edgesJson});");
            html.AppendLine("    const container = document.getElementById('network');");
            html.AppendLine("    const data = { nodes: nodes, edges: edges };");
            html.AppendLine("    const options = {");
            html.AppendLine("      layout: { hierarchical: { enabled: true, direction: 'UD', sortMethod: 'directed', levelSeparation: 110, nodeSpacing: 160 } },");
            html.AppendLine("      edges: { arrows: 'to', smooth: { type: 'cubicBezier', forceDirection: 'vertical' } },");
            html.AppendLine("      nodes: { font: { size: 13 }, margin: 10 },");
            html.AppendLine("      physics: false,");
            html.AppendLine("      interaction: { hover: true, tooltipDelay: 100 }");
            html.AppendLine("    };");
            html.AppendLine("    const network = new vis.Network(container, data, options);");
            html.AppendLine("  </script>");
            if (snapshot != null)
            {
                html.AppendLine("  <script>");
                html.AppendLine(SnapshotScript(snapshot));
                html.AppendLine("  </script>");
            }
            html.AppendLine("</body>");
            html.AppendLine("</html>");

            return html.ToString();
        }

        /// <summary>
        /// Builds the on-graph label for a node, including a shared-node marker and (for terminal nodes) a 
        /// fire-count marker, plus per-node cache hit/miss counts when available, so that these facts are 
        /// visible without needing to hover.
        /// </summary>
        /// <param name="node">The node to label.</param>
        /// <returns>The label text, with embedded newlines for multi-line rendering.</returns>
        private static string BuildLabel(ReteGraphNode node)
        {
            string label = node.Label;
            if (node.LiveItemCount.HasValue)
            {
                label += $" [{node.LiveItemCount.Value}]";
            }
            if (node.CacheHits.HasValue && node.CacheMisses.HasValue)
            {
                label += $"\n(cache: {node.CacheHits.Value}H/{node.CacheMisses.Value}M)";
            }
            if (node.NodeKind == "TerminalNode" && node.FireCount.HasValue)
            {
                label += $"\n(fired: {node.FireCount.Value}x)";
            }
            if (node.NodeKind != "TerminalNode" && node.IsShared)
            {
                label += $"\n(shared x{node.RuleNames.Count})";
            }
            return label;
        }

        /// <summary>
        /// Builds the hover tooltip for a node, listing its kind, live item count, fire count (for terminal 
        /// nodes), and every rule reachable downstream of it.
        /// </summary>
        /// <param name="node">The node to describe.</param>
        /// <returns>The tooltip text.</returns>
        private static string BuildTooltip(ReteGraphNode node)
        {
            string rules = node.RuleNames.Count > 0 ? string.Join(", ", node.RuleNames) : "(none)";
            string liveCount = node.LiveItemCount.HasValue ? node.LiveItemCount.Value.ToString() : "n/a";
            string tooltip = $"Kind: {node.NodeKind}\nLive items: {liveCount}\nRules: {rules}";
            if (node.CacheHits.HasValue && node.CacheMisses.HasValue)
            {
                tooltip += $"\nCache: {node.CacheHits.Value} hit(s), {node.CacheMisses.Value} miss(es)";
            }
            if (node.NodeKind == "TerminalNode" && node.FireCount.HasValue)
            {
                tooltip += $"\nFired: {node.FireCount.Value}x";
            }
            if (node.PredicateLabels.Count > 0)
            {
                tooltip += "\nPredicates: " + string.Join("; ", node.PredicateLabels);
            }
            return tooltip;
        }

        /// <summary>
        /// Determines the fill color for a node based on its kind and whether it is shared by multiple rules.
        /// </summary>
        /// <param name="node">The node to color.</param>
        /// <returns>A CSS-compatible color string.</returns>
        private static string DescribeColor(ReteGraphNode node)
        {
            if (node.NodeKind == "TerminalNode") return "#90ee90";
            if (node.NodeKind == "RootNode") return "#d0d0d0";
            if (node.IsShared) return "#ffffa0";
            return "#add8e6";
        }

        /// <summary>
        /// A minimal projection of <see cref="ReteGraphNode"/> matching the shape expected by <c>vis-network</c>'s
        /// <c>DataSet</c> constructor.
        /// </summary>
        /// <param name="Id">The node identifier.</param>
        /// <param name="Label">The on-graph label text.</param>
        /// <param name="Title">The hover tooltip text.</param>
        /// <param name="Color">The node fill color.</param>
        /// <param name="Shape">The vis-network shape keyword (e.g. "box", "ellipse").</param>
        private sealed record VisNode(string Id, string Label, string Title, string Color, string Shape);

        /// <summary>
        /// A minimal projection of <see cref="ReteGraphEdge"/> matching the shape expected by <c>vis-network</c>'s
        /// <c>DataSet</c> constructor.
        /// </summary>
        /// <param name="From">The source node identifier.</param>
        /// <param name="To">The destination node identifier.</param>
        private sealed record VisEdge(string From, string To);
    }
}
