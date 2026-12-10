//-----------------------------------------------------------------------
// <copyright file="ComposedDetailsSink.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------

namespace ArachnoRete.Core.Telemetry
{
    /// <summary>
    /// Configuration for <see cref="ComposedDetailsSink"/>.
    /// </summary>
    public sealed class ComposedDetailsSinkOptions
    {
        /// <summary>
        /// The describer used to build a <see cref="PayloadDetail"/> tree from each event's payload.
        /// Null (the default) uses a new <see cref="DefaultPayloadDescriber"/>.
        /// </summary>
        public IActivityPayloadDescriber? Describer { get; init; }

        /// <summary>
        /// Maximum nesting depth passed to <see cref="IActivityPayloadDescriber.Describe"/>. Default 3.
        /// </summary>
        public int DescribeDepth { get; init; } = 3;
    }

    /// <summary>
    /// A decorator sink that replaces each event's live fact/token <see cref="NetworkActivityEvent.Payload"/>
    /// with an immutable, already-computed <see cref="PayloadDetail"/> description, then forwards the
    /// rewritten event to an inner sink.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every other sink in this namespace (<see cref="QueuedActivitySink"/>, <see cref="RingBufferActivitySink"/>,
    /// <see cref="ThrottlingSink"/>, <see cref="BatchingSink"/>, <see cref="CompositeActivitySink"/>) stores or
    /// forwards events whose payload is a live reference to the actual fact or <see cref="Token"/> object the
    /// engine is working with. That is cheap (no copying on the hot path) but means: the referenced object cannot
    /// be garbage collected while the event is buffered; a slow consumer reading the payload later sees its
    /// current, possibly mutated or already-retracted state rather than its state when the event fired; and a
    /// consumer thread reading the payload can race with the engine thread mutating it.
    /// </para>
    /// <para>
    /// This sink trades a small amount of engine-thread CPU (reflection-based description, bounded by
    /// <see cref="ComposedDetailsSinkOptions.DescribeDepth"/>) to remove all three problems: once described, the
    /// forwarded event's payload is a frozen <see cref="PayloadDetail"/> tree of strings, holding no reference to
    /// the original fact or token. Place it closest to the producer (wrap it around whatever inner sink should
    /// receive safe, decoupled events), for example
    /// <c>composite.Add(new ComposedDetailsSink(new QueuedActivitySink()));</c>, so every downstream consumer
    /// gets already-described, long-lived-safe data regardless of how long it sits buffered.
    /// </para>
    /// <para>
    /// <see cref="NetworkActivityKind.Dropped"/> markers carry a <see cref="DroppedEventsInfo"/> payload, not a
    /// fact or token, and are forwarded unchanged.
    /// </para>
    /// </remarks>
    public sealed class ComposedDetailsSink : INetworkActivitySink
    {
        private readonly INetworkActivitySink _next;
        private readonly IActivityPayloadDescriber _describer;
        private readonly int _describeDepth;

        /// <summary>Creates a decorator that describes payloads before forwarding to <paramref name="next"/>.</summary>
        /// <param name="next">The sink that receives events with described payloads.</param>
        /// <param name="options">Describer and depth; null uses the defaults.</param>
        public ComposedDetailsSink(INetworkActivitySink next, ComposedDetailsSinkOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(next);
            _next = next;
            var opts = options ?? new ComposedDetailsSinkOptions();
            _describer = opts.Describer ?? new DefaultPayloadDescriber();
            _describeDepth = opts.DescribeDepth;
        }

        /// <summary>
        /// Implements <see cref="INetworkActivitySink"/>. Describes the payload and forwards the rewritten event to the inner sink.
        /// </summary>
        /// <param name="activity"></param>
        public void OnActivity(NetworkActivityEvent activity)
        {
            if (activity.Kind == NetworkActivityKind.Dropped || activity.Payload == null)
            {
                _next.OnActivity(activity);
                return;
            }

            var detail = _describer.Describe(activity.Payload, _describeDepth);
            _next.OnActivity(activity with { Payload = detail });
        }
    }
}
