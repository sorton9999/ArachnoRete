//-----------------------------------------------------------------------
// <copyright file="NetworkActivityEvent.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// The kinds of activity that can be observed while facts and tokens move through the Rete network.
    /// </summary>
    public enum NetworkActivityKind
    {
        /// <summary>A fact or token was asserted into a node.</summary>
        Assert,
        /// <summary>A fact or token was retracted from a node.</summary>
        Retract,
        /// <summary>A fact or token was refreshed in a node.</summary>
        Refresh,
        /// <summary>A join (or negation/filter) condition matched and a token was propagated.</summary>
        JoinHit,
        /// <summary>A join (or negation/filter) condition did not match and propagation stopped.</summary>
        JoinMiss,
        /// <summary>A terminal node created an activation for a rule.</summary>
        RuleFired,
        /// <summary>
        /// A queueing sink discarded events because its limits were reached. The payload is a
        /// <see cref="DroppedEventsInfo"/> and the node is null.
        /// </summary>
        Dropped
    }

    /// <summary>
    /// An immutable description of one observed step in the network. This is the only contract
    /// consumers (loggers, recorders, transports, renderers) depend on.
    /// </summary>
    /// <param name="Kind">What happened.</param>
    /// <param name="Node">The physical node where it happened. Null for <see cref="NetworkActivityKind.Dropped"/> markers.</param>
    /// <param name="CorrelationId">Identifier tying together every step caused by one originating fact.</param>
    /// <param name="Payload">The fact or token involved.</param>
    /// <param name="Timestamp">When the step was observed (UTC).</param>
    /// <param name="CausedBy">Correlation id of the fact whose assert/retract/refresh at the root triggered this step, or empty when
    /// it is the same as <paramref name="CorrelationId"/> or unknown.</param>
    /// <param name="Sequence">Process-wide
    /// <param name="EngineId">Identifier of the <c>ReteEngine</c> instance that produced this event, or empty when published outside
    /// an engine operation (e.g. a test spy). Lets a shared sink demultiplex events from multiple concurrent engines.</param>
    public sealed record NetworkActivityEvent(
        NetworkActivityKind Kind,
        IReteNode? Node,
        Guid CorrelationId,
        object? Payload,
        DateTimeOffset Timestamp,
        long Sequence = 0,
        Guid CausedBy = default,
        Guid EngineId = default)
    {
        /// <summary>Gets whether this event is a fact entering the network (asserted at the root).</summary>
        public bool IsEntry => Kind == NetworkActivityKind.Assert && Node is RootNode;

        /// <summary>Gets whether this event is a fact leaving the network (retracted at the root).</summary>
        public bool IsExit => Kind == NetworkActivityKind.Retract && Node is RootNode;

        /// <summary>Gets whether a rule match (token) was withdrawn at a terminal. The fact may still be in the network.</summary>
        public bool IsMatchWithdrawn => Kind == NetworkActivityKind.Retract && Node is TerminalNode;
    }
}
