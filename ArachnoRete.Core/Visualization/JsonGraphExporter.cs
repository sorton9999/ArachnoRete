//-----------------------------------------------------------------------
// <copyright file="JsonGraphExporter.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArachnoRete.Core.Visualization
{
    /// <summary>
    /// Renders a <see cref="ReteGraphModel"/> as indented JSON: the same nodes, edges and statistics the other
    /// exporters draw, but as plain data for a web front end or any other consumer that would rather parse JSON
    /// than DOT, Mermaid or HTML.
    /// </summary>
    /// <remarks>
    /// This exporter only serializes the graph structure, matching <see cref="IReteGraphExporter"/>. A snapshot's
    /// copied item contents and event history are a separate concern handled by
    /// <see cref="NetworkSnapshotJson"/>.
    /// </remarks>
    public sealed class JsonGraphExporter : IReteGraphExporter
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter() }
        };

        /// <summary>
        /// Serializes the specified Rete graph model to indented JSON.
        /// </summary>
        /// <param name="model">The Rete graph model to export.</param>
        /// <returns>A string containing the JSON representation of the Rete graph.</returns>
        public string Export(ReteGraphModel model)
        {
            ArgumentNullException.ThrowIfNull(model);
            return JsonSerializer.Serialize(model, Options);
        }
    }
}
