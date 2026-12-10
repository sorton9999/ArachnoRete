//-----------------------------------------------------------------------
// <copyright file="NetworkSnapshotJson.cs">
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
    /// Saves and loads <see cref="NetworkSnapshot"/> as JSON and renders its graph with any exporter,
    /// so a saved file can go through the same DOT, Mermaid and HTML exporters as a live network.
    /// </summary>
    public static class NetworkSnapshotJson
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true,
            // ReteGraphModel exposes get-only lists; populate them on load.
            PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate
        };

        /// <summary>
        /// Serializes a snapshot to indented JSON.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        public static string Serialize(NetworkSnapshot snapshot)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            return JsonSerializer.Serialize(snapshot, Options);
        }

        /// <summary>
        /// Reads a snapshot from JSON produced by <see cref="Serialize"/>.
        ///</summary>
        /// <param name="json">The JSON text.</param>
        public static NetworkSnapshot Deserialize(string json)
        {
            return JsonSerializer.Deserialize<NetworkSnapshot>(json, Options)
                ?? throw new JsonException("The JSON did not contain a snapshot.");
        }

        /// <summary>
        /// Reads a snapshot from a file.
        /// </summary>
        /// <param name="path">The file path.</param>
        public static NetworkSnapshot Load(string path) => Deserialize(File.ReadAllText(path));

        /// <summary>
        /// Writes a snapshot to a file.
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="path">The file path.</param>
        public static void Save(NetworkSnapshot snapshot, string path) => File.WriteAllText(path, Serialize(snapshot));

        /// <summary>
        /// Renders the snapshot's graph with the given exporter (for example <see cref="HtmlGraphExporter"/>).
        /// </summary>
        /// <param name="snapshot">The snapshot.</param>
        /// <param name="exporter">The exporter.</param>
        public static string Export(NetworkSnapshot snapshot, IReteGraphExporter exporter)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            ArgumentNullException.ThrowIfNull(exporter);
            return exporter.Export(snapshot.Graph);
        }
    }
}
