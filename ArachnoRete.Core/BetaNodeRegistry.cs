//-----------------------------------------------------------------------
// <copyright file="BetaNodeRegistry.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Xml.Linq;

namespace ArachnoRete.Core
{
    /// <summary>
    /// A registry for reusing shared beta memory nodes and join node pairs across multiple rules.
    /// This enables beta-node sharing: when two rules request the same (previousNode, patternSignature) pair,
    /// they receive the same physical node instance, dramatically reducing memory footprint and improving
    /// token propagation efficiency.
    /// 
    /// Sharing occurs at compilation time (rule definition) and is transparent to the rule engine.
    /// Each rule's TerminalNode still fires independently, but they share the upstream beta prefix.
    /// </summary>
    public class BetaNodeRegistry
    {
        /// <summary>
        /// Maps (previousNode, patternSignature) -> BetaMemory instance.
        /// Used for caching simple beta memory nodes created by Where<T> and other single-node operations.
        /// The key ensures that:
        /// - Same previousNode reference + same signature → reused BetaMemory
        /// - Different previousNode OR different signature → new BetaMemory
        /// </summary>
        private readonly Dictionary<(IReteNode?, string), BetaMemory> _betaMemoryCache = new();
        /// <summary>
        /// Maps (previousNode, patternSignature) -> BetaMemory instance.
        /// </summary>
        private readonly Dictionary<(IReteNode?, string), (IReteNode notNode, BetaMemory memory)> _notNodeCache = new();
        /// <summary>
        /// Maps (previousNode, joinSignature) → (JoinNode, BetaMemory) pair.
        /// Used for caching join node pairs created by And<T>, Not<T>, etc.
        /// Returns the exact same (join, beta) pair for identical signatures.
        /// </summary>
        private readonly Dictionary<(IReteNode?, string), (JoinNode, BetaMemory)> _joinNodeCache = new();
        /// <summary>
        /// A cache for Filter Node + Beta Memory
        /// </summary>
        private readonly Dictionary<(IReteNode?, string), (BetaFilterNode filterNode, BetaMemory betaMemory)> _filterNodeCache = new();
        /// <summary>
        /// A cache for Aggregation Node + Beta Memory
        /// </summary>
        private readonly Dictionary<(IReteNode?, string), (AggregationGroupNode groupNode, BetaMemory betaMemory)> _aggregationNodeCache = new();
        /// <summary>
        /// A cache for GroupBy Node + Beta Memory
        /// </summary>
        private readonly Dictionary<(AlphaMemory, string), (IReteNode groupByNode, BetaMemory betaMemory)> _groupByNodeCache = new();
        /// <summary>
        /// Counters for diagnostic/telemetry purposes.
        /// </summary>
        private int _betaMemoryCacheHits = 0;
        private int _betaMemoryCacheMisses = 0;
        private int _joinNodeCacheHits = 0;
        private int _joinNodeCacheMisses = 0;
        private int _notNodeCacheHits = 0;
        private int _notNodeCacheMisses = 0;
        private int _filterNodeCacheHits = 0;
        private int _filterNodeCacheMisses = 0;
        private int _aggregationNodeCacheHits = 0;
        private int _aggregationNodeCacheMisses = 0;
        private int _groupByNodeCacheHits = 0;
        private int _groupByNodeCacheMisses = 0;
        /// <summary>
        /// Tracks hit/miss counts per physical cached node instance (e.g. a specific BetaMemory or JoinNode), 
        /// rather than aggregated per cache-type as the counters above do. This allows callers - such as the 
        /// network visualizer - to pinpoint exactly which shared node is responsible for a cache's overall hit 
        /// rate, instead of only seeing an aggregate percentage for the whole cache.
        /// </summary>
        private readonly Dictionary<IReteNode, (int Hits, int Misses)> _nodeHitMissCounts = new(ReferenceEqualityComparer.Instance);

        /// <summary>
        /// Controls whether the registry writes diagnostic Console.WriteLine trace messages. Disabled by default.
        /// </summary>
        public bool EnableConsoleTraceLogging { get; set; }

        /// <summary>
        /// Controls whether the registry collects aggregate and per-node cache hit/miss statistics
        /// (used by <see cref="GetStatistics"/>, <see cref="GetNodeHitMissStatistics"/>, and the network
        /// visualizer). Enabled by default. Disable in performance-sensitive, long-running scenarios where
        /// these diagnostics are not needed, to avoid the per-node dictionary bookkeeping/growth.
        /// </summary>
        public bool EnableStatisticsTracking { get; set; } = true;

        /// <summary>
        /// Records a cache hit or miss against the physical node instance that was returned to the caller, so 
        /// that per-node hit/miss statistics can be reported later (e.g. by <see cref="GetNodeHitMissStatistics"/>).
        /// No-op when <see cref="EnableStatisticsTracking"/> is disabled.
        /// </summary>
        /// <param name="node">The physical node instance that was reused (hit) or newly created (miss).</param>
        /// <param name="wasHit">True if an existing node was reused; false if a new node was created.</param>
        private void RecordNodeHitOrMiss(IReteNode node, bool wasHit)
        {
            if (!EnableStatisticsTracking)
            {
                return;
            }

            _nodeHitMissCounts.TryGetValue(node, out var counts);
            _nodeHitMissCounts[node] = wasHit ? (counts.Hits + 1, counts.Misses) : (counts.Hits, counts.Misses + 1);
        }

        /// <summary>
        /// Increments the supplied aggregate hit/miss counter, unless <see cref="EnableStatisticsTracking"/>
        /// is disabled, in which case this is a no-op.
        /// </summary>
        /// <param name="counter">The aggregate counter field to increment (passed by reference).</param>
        private void IncrementAggregateCounter(ref int counter)
        {
            if (EnableStatisticsTracking)
            {
                counter++;
            }
        }

        /// <summary>
        /// Retrieves or creates a BetaMemory node for a given pattern at a given point in the network.
        /// If a BetaMemory with the exact (previousNode, patternSignature) pair exists, it is reused.
        /// Otherwise, a new BetaMemory is created and cached.
        /// </summary>
        /// <param name="previousNode">The node before this beta memory (where tokens flow in from). Can be null for root-level Where.</param>
        /// <param name="patternSignature">A unique string identifying the pattern (e.g., "Where<Product>(P):12345").</param>
        /// <returns>A cached or newly created BetaMemory instance.</returns>
        public BetaMemory GetOrCreateBetaMemory(IReteNode? previousNode, string patternSignature)
        {
            if (string.IsNullOrEmpty(patternSignature))
                throw new ArgumentException("Pattern signature cannot be null or empty.", nameof(patternSignature));

            var key = (previousNode, patternSignature);
            if (_betaMemoryCache.TryGetValue(key, out var beta))
            {
                IncrementAggregateCounter(ref _betaMemoryCacheHits);
                RecordNodeHitOrMiss(beta, wasHit: true);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Cache HIT: {patternSignature}");
                }
                return beta;
            }

            beta = new BetaMemory();
            _betaMemoryCache[key] = beta;
            IncrementAggregateCounter(ref _betaMemoryCacheMisses);
            RecordNodeHitOrMiss(beta, wasHit: false);
            if (EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[BetaRegistry] Cache MISS (created new): {patternSignature}");
            }
            return beta;
        }

        /// <summary>
        /// Retrieves or creates a (JoinNode, BetaMemory) pair for a join pattern.
        /// Join pairs are atomic: both the join condition and the following beta memory are cached together.
        /// If a pair with the exact (previousNode, joinSignature) exists, it is reused (including its join condition).
        /// Otherwise, a new pair is created and cached.
        /// </summary>
        /// <param name="previousNode">The node before the join (typically a BetaMemory).</param>
        /// <param name="joinSignature">A unique string identifying the join pattern.</param>
        /// <param name="alphaMemory">The alpha memory containing the facts to join with.</param>
        /// <param name="joinCondition">The predicate determining which token-fact pairs match.</param>
        /// <returns>A cached or newly created (JoinNode, BetaMemory) pair.</returns>
        public (JoinNode joinNode, BetaMemory betaMemory) GetOrCreateJoinPair(
            IReteNode? previousNode,
            string joinSignature,
            string tokenName,
            AlphaMemory alphaMemory,
            Func<Token, object, bool> joinCondition)
        {
            if (string.IsNullOrEmpty(joinSignature))
                throw new ArgumentException("Join signature cannot be null or empty.", nameof(joinSignature));
            if (alphaMemory == null)
                throw new ArgumentNullException(nameof(alphaMemory));
            if (joinCondition == null)
                throw new ArgumentNullException(nameof(joinCondition));

            var key = (previousNode, joinSignature);
            if (_joinNodeCache.TryGetValue(key, out var pair))
            {
                IncrementAggregateCounter(ref _joinNodeCacheHits);
                RecordNodeHitOrMiss(pair.Item1, wasHit: true);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Join HIT: {joinSignature}");
                }
                return pair;
            }

            // Create new join pair
            var join = new JoinNode(previousNode, alphaMemory, tokenName, joinCondition);
            var beta = new BetaMemory();
            join.AddSuccessor(beta);
            pair = (join, beta);

            _joinNodeCache[key] = pair;
            IncrementAggregateCounter(ref _joinNodeCacheMisses);
            RecordNodeHitOrMiss(join, wasHit: false);
            if (EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[BetaRegistry] Join MISS (created new): {joinSignature}");
            }
            return pair;
        }

        public (IReteNode, BetaMemory) GetOrCreateNotPair(
            IReteNode previousNode,
            string joinSignature,
            string tokenName,
            AlphaMemory alphaMemory,
            Func<Token, object, bool> joinCondition)
        {
            if (string.IsNullOrEmpty(joinSignature))
                throw new ArgumentException("Join signature cannot be null or empty.", nameof(joinSignature));
            if (alphaMemory == null)
                throw new ArgumentNullException(nameof(alphaMemory));
            if (joinCondition == null)
                throw new ArgumentNullException(nameof(joinCondition));

            var key = (previousNode, joinSignature);
            if (_notNodeCache.TryGetValue(key, out var pair))
            {
                IncrementAggregateCounter(ref _notNodeCacheHits);
                RecordNodeHitOrMiss(pair.notNode, wasHit: true);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Join HIT: {joinSignature}");
                }
                return pair;
            }

            var notNode = new NotNode(tokenName, joinCondition);
            var betaMemory = new BetaMemory();
            notNode.AddSuccessor(betaMemory);

            pair = (notNode, betaMemory);
            _notNodeCache[key] = pair;
            IncrementAggregateCounter(ref _notNodeCacheMisses);
            RecordNodeHitOrMiss(notNode, wasHit: false);
            if (EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[BetaRegistry] Join MISS (created new): {joinSignature}");
            }
            return pair;
        }

        public (BetaFilterNode filterNode, BetaMemory betaMemory) GetOrCreateFilterPair(
            IReteNode? previousNode,
            string filterSignature,
            Func<Token, bool> filterCondition)
        {
            if (string.IsNullOrEmpty(filterSignature))
            {
                throw new ArgumentException("Filter signature cannot be null or empty.", nameof(filterSignature));
            }
            if (filterCondition == null)
            {
                throw new ArgumentNullException(nameof(filterCondition));
            }

            var key = (previousNode, filterSignature);
            if (_filterNodeCache.TryGetValue(key, out var pair))
            {
                IncrementAggregateCounter(ref _filterNodeCacheHits);
                RecordNodeHitOrMiss(pair.filterNode, wasHit: true);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Filter HIT: {filterSignature}");
                }
                return pair;
            }

            var filterNode = new BetaFilterNode(filterCondition);
            var betaMemory = new BetaMemory();
            filterNode.AddSuccessor(betaMemory);

            pair = (filterNode, betaMemory);
            _filterNodeCache[key] = pair;
            IncrementAggregateCounter(ref _filterNodeCacheMisses);
            RecordNodeHitOrMiss(filterNode, wasHit: false);
            if (EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[BetaRegistry] Filter MISS (created new): {filterSignature}");
            }
            return pair;
        }

        public (AggregationGroupNode groupNode, BetaMemory betaMemory) GetOrCreateAggregationPair(
            IReteNode? previousNode,
            string groupSignature,
            AlphaMemory alphaMemory,
            Func<Token, object, bool> wrappedJoin,
            string variableName,
            Func<IEnumerable<object>, object> aggregator)
        {
            if (string.IsNullOrEmpty(groupSignature))
                throw new ArgumentException("Group signature cannot be null or empty.", nameof(groupSignature));
            if (alphaMemory == null)
                throw new ArgumentNullException(nameof(alphaMemory));
            if (aggregator == null)
                throw new ArgumentNullException(nameof(aggregator));

            var key = (previousNode, groupSignature);
            if (_aggregationNodeCache.TryGetValue(key, out var pair))
            {
                IncrementAggregateCounter(ref _aggregationNodeCacheHits);
                RecordNodeHitOrMiss(pair.groupNode, wasHit: true);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Group HIT: {groupSignature}");
                }
                return pair;
            }

            var groupNode = new AggregationGroupNode(
                (ILatentMemory)previousNode!,
                alphaMemory,
                wrappedJoin,
                variableName,
                aggregator);

            var betaMemory = new BetaMemory();
            groupNode.AddSuccessor(betaMemory);

            pair = (groupNode, betaMemory);
            _aggregationNodeCache[key] = pair;
            IncrementAggregateCounter(ref _aggregationNodeCacheMisses);
            RecordNodeHitOrMiss(groupNode, wasHit: false);
            if (EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[BetaRegistry] Group MISS (created new): {groupSignature}");
            }
            return pair;
        }

        public (IReteNode groupByNode, BetaMemory betaMemory) GetOrCreateGroupByPair(
            AlphaMemory alphaMemory,
            string groupBySignature,
            Func<IReteNode> nodeFactory)
        {
            if (alphaMemory == null)
                throw new ArgumentNullException(nameof(alphaMemory));
            if (string.IsNullOrEmpty(groupBySignature))
                throw new ArgumentException("GroupBy signature cannot be null or empty.", nameof(groupBySignature));
            if (nodeFactory == null)
                throw new ArgumentNullException(nameof(nodeFactory));

            var key = (alphaMemory, groupBySignature);
            if (_groupByNodeCache.TryGetValue(key, out var pair))
            {
                IncrementAggregateCounter(ref _groupByNodeCacheHits);
                RecordNodeHitOrMiss(pair.groupByNode, wasHit: true);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] GroupBy HIT: {groupBySignature}");
                }
                return pair;
            }

            var groupByNode = nodeFactory();
            var betaMemory = new BetaMemory();
            groupByNode.AddSuccessor(betaMemory);

            pair = (groupByNode, betaMemory);
            _groupByNodeCache[key] = pair;
            IncrementAggregateCounter(ref _groupByNodeCacheMisses);
            RecordNodeHitOrMiss(groupByNode, wasHit: false);
            if (EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[BetaRegistry] GroupBy MISS (created new): {groupBySignature}");
            }
            return pair;
        }



        /// <summary>
        /// Connects a node to its predecessor if not already connected.
        /// This ensures that when a cached node is reused, its predecessor knows about it.
        /// Safe to call multiple times; idempotent.
        /// </summary>
        /// <param name="previousNode">The node that should connect to nodeToConnect.</param>
        /// <param name="nodeToConnect">The node to be connected.</param>
        public void ConnectNodeIfNeeded(IReteNode? previousNode, IReteNode nodeToConnect)
        {
            if (previousNode == null)
                return; // Root level, no predecessor

            // Check if already connected
            if (previousNode.Successors.Contains(nodeToConnect))
            {
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Node already connected, skipping.");
                }
                return;
            }

            // Connect based on predecessor type
            if (previousNode is BetaMemory beta)
            {
                beta.AddSuccessor(nodeToConnect);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Connected BetaMemory → {nodeToConnect.GetType().Name}");
                }
            }
            else if (previousNode is CompositeBetaMemory compositeBeta)
            {
                compositeBeta.AddSuccessor(nodeToConnect);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Connected CompositeBetaMemory → {nodeToConnect.GetType().Name}");
                }
            }
            else if (previousNode is AlphaMemory alpha)
            {
                alpha.AddSuccessor(nodeToConnect);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Connected AlphaMemory → {nodeToConnect.GetType().Name}");
                }
            }
            else if (previousNode is AlphaToBetaAdapter adapter)
            {
                adapter.AddSuccessor(nodeToConnect);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Connected AlphaToBetaAdapter → {nodeToConnect.GetType().Name}");
                }
            }
            else
            {
                // Generic node type with AddSuccessor
                previousNode.AddSuccessor(nodeToConnect);
                if (EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[BetaRegistry] Connected {previousNode.GetType().Name} → {nodeToConnect.GetType().Name}");
                }
            }
        }

        /// <summary>
        /// Clears all cached nodes. Useful for test isolation or engine reset.
        /// </summary>
        public void Clear()
        {
            _betaMemoryCache.Clear();
            _joinNodeCache.Clear();
            _notNodeCache.Clear();
            _aggregationNodeCache.Clear();
            _groupByNodeCache.Clear();
            _filterNodeCache.Clear();
            _nodeHitMissCounts.Clear();
            _betaMemoryCacheHits = 0;
            _betaMemoryCacheMisses = 0;
            _joinNodeCacheHits = 0;
            _joinNodeCacheMisses = 0;
            _notNodeCacheHits = 0;
            _notNodeCacheMisses = 0;
            _filterNodeCacheHits = 0;
            _filterNodeCacheMisses = 0;
            _aggregationNodeCacheHits = 0;
            _aggregationNodeCacheMisses = 0;
            _groupByNodeCacheHits = 0;
            _groupByNodeCacheMisses = 0;
            if (EnableConsoleTraceLogging)
            {
                Console.WriteLine("[BetaRegistry] Cleared all cached nodes.");
            }
        }

        /// <summary>
        /// Returns diagnostic statistics about cache performance.
        /// </summary>
        public string GetStatistics()
        {
            int betaTotal = _betaMemoryCacheHits + _betaMemoryCacheMisses;
            int joinTotal = _joinNodeCacheHits + _joinNodeCacheMisses;
            int notNodeTotal = _notNodeCacheHits + _notNodeCacheMisses;
            double betaHitRate = betaTotal > 0 ? (_betaMemoryCacheHits * 100.0) / betaTotal : 0;
            double joinHitRate = joinTotal > 0 ? (_joinNodeCacheHits * 100.0) / joinTotal : 0;
            double notNodeHitRate = notNodeTotal > 0 ? (_notNodeCacheHits * 100.0) / notNodeTotal : 0;
            int totalNodes = GetTotalCachedNodeCount();
            int totalHits = _betaMemoryCacheHits + _notNodeCacheHits + _joinNodeCacheHits;
            int totalMisses = _betaMemoryCacheMisses + _notNodeCacheMisses + _joinNodeCacheMisses;

            return $@"
BetaNodeRegistry Statistics:
  BetaMemory Cache:  {_betaMemoryCacheHits} hits, {_betaMemoryCacheMisses} misses ({betaHitRate:F1}% hit rate)
  NotNode Cache: {_notNodeCacheHits} hits, {_notNodeCacheMisses} misses ({notNodeHitRate:F1}% hit rate)  
  JoinNode Cache:    {_joinNodeCacheHits} hits, {_joinNodeCacheMisses} misses ({joinHitRate:F1}% hit rate)
  Total HITS: {totalHits}, MISSES: {totalMisses}
  Total Cached Nodes: {totalNodes} Nodes --  {_betaMemoryCache.Count} BetaMemories + {_notNodeCache.Count} NotNodePairs + {_joinNodeCache.Count} JoinPairs
";
        }

        /// <summary>
        /// Counts how many nodes are currently cached.
        /// </summary>
        public int GetCachedBetaNodeCount() => _betaMemoryCache.Count;
        public int GetCachedNotNodeCount() => _notNodeCache.Count;
        public int GetCachedJoinPairCount() => _joinNodeCache.Count;
        public int GetTotalCachedNodeCount() => _betaMemoryCache.Count + _notNodeCache.Count + (_joinNodeCache.Count * 2); // *2 for join + beta pair

        /// <summary>
        /// Returns a point-in-time snapshot of hit/miss counts recorded against each individual physical cached 
        /// node instance (e.g. a specific <see cref="BetaMemory"/> or <see cref="JoinNode"/>), as opposed to the 
        /// aggregate per-cache-type counters reported by <see cref="GetStatistics"/>. This lets callers - such 
        /// as the network visualizer - identify precisely which shared node is driving a cache's hit rate, 
        /// which is especially useful for diagnosing whether Beta-Node Sharing is paying off for a specific 
        /// rule prefix rather than only seeing an aggregate percentage across the whole network.
        /// </summary>
        /// <returns>
        /// A read-only mapping from physical node instance to its recorded (Hits, Misses) counts. A node present 
        /// in this mapping with <c>Misses == 1</c> and <c>Hits == 0</c> was created once and never subsequently 
        /// reused; a node with <c>Hits &gt; 0</c> has been shared by at least that many additional rule 
        /// definitions beyond the one that originally created it.
        /// </returns>
        public IReadOnlyDictionary<IReteNode, (int Hits, int Misses)> GetNodeHitMissStatistics() =>
            new Dictionary<IReteNode, (int Hits, int Misses)>(_nodeHitMissCounts, ReferenceEqualityComparer.Instance);
    }
}