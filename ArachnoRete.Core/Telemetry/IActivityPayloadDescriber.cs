//-----------------------------------------------------------------------
// <copyright file="IActivityPayloadDescriber.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// One node in a drill-down tree describing an event payload.
    /// </summary>
    /// <param name="Name">Alias, property name or type label.</param>
    /// <param name="Value">Short text value, or null when the node only groups children.</param>
    /// <param name="Children">Nested entries (token bindings, then fact properties).</param>
    public sealed record PayloadDetail(string Name, string? Value, IReadOnlyList<PayloadDetail> Children);

    /// <summary>
    /// Describes event payloads (facts and tokens) for display. A Strategy so callers can plug in
    /// per-type formatting without touching the telemetry core.
    /// </summary>
    public interface IActivityPayloadDescriber
    {
        /// <summary>Returns a short one-line summary suitable for a log line or tooltip.</summary>
        /// <param name="payload">The fact or token.</param>
        string Summarize(object? payload);

        /// <summary>Returns a detail tree (token, then aliases, then fact properties), limited by <paramref name="maxDepth"/>.</summary>
        /// <param name="payload">The fact or token.</param>
        /// <param name="maxDepth">Maximum nesting depth; deeper values are shown as text.</param>
        PayloadDetail Describe(object? payload, int maxDepth = 3);
    }
}
