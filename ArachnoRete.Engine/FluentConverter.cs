// -----------------------------------------------------------------------
// <copyright file="FluentConverter.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
// -----------------------------------------------------------------------
using ArachnoRete.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace ArachnoRete.Engine
{
    /*
     * This file contains the FluentConverter class, which provides a fluent interface for defining rules in the Rete engine. 
     * It allows users to create rules using a more natural and readable syntax, chaining method calls to specify conditions 
     * and actions for rules. The FluentConverter class implements several interfaces (IRuleSetup, IEvaluationBuilder, 
     * IConnectionBuilder, IAggregationBuilder) that define the various stages of rule construction, enabling users to build 
     * complex rules with ease. This helps to prompt the designer to think about the structure of their rules in a more 
     * intuitive way and avoid becoming lost in the API, while still leveraging the underlying capabilities of the Rete 
     * engine for efficient pattern matching and rule evaluation.
     */

    /// <summary>
    /// This is the starting point for the fluent interface for defining rules in the Rete engine. It provides methods for 
    /// specifying global conditions, rule priority, and the initial conditions for the rule. 
    /// </summary>
    public interface IRuleSetup
    {
        IRuleSetup If(string name, Func<bool> globalCondition);
        IConnectionBuilder If<T>(string name, Func<T, bool> lateCondition);
        IRuleSetup AgendaGroup(string groupName);
        IRuleSetup Priority(int priority);
        IRuleSetup First();
        IRuleSetup Next();
        IRuleSetup Next(int seed);
        IRuleSetup AutoFocus();

        IEvaluationBuilder Where<T>(string name, Func<T, bool> initialCondition = null, 
            [CallerArgumentExpression(nameof(initialCondition))] string? debugLabel = null);
        IEvaluationBuilder Trace(string label, TextWriter? output = null);
        IAggregationBuilder Where<T>(Func<Token, T, bool> joinCondition);
        IAggregationBuilder Group<TRightFact>(string alphaMemoryName);
        IAggregationBuilder GroupBy<TRightFact, TKey>(Func<TRightFact, TKey> keySelector, string asKeyName, string alphaMemoryName = "default");
        IEvaluationBuilder StartWith<T>(AlphaMemory alpha, string factName);
        IEvaluationBuilder Not<T>(string name, Func<Token, T, bool> joinCondition, 
            [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null);
        IEvaluationBuilder Exists<T>(string name, Func<Token, T, bool> joinCondition,
            [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null);


        IAggregationBuilder From<T>(string? alias = null, Func<Token, T, bool> joinCondition = null, 
            [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null);
    }

    /// <summary>
    /// This interface defines the methods for building connections between conditions in a rule. It allows for chaining multiple conditions 
    /// together using logical AND and OR operators, as well as specifying the actions to be taken when the rule is fired. The And and Or 
    /// methods allow for adding additional conditions to the rule, while the Then method specifies the action to be executed when the rule 
    /// is activated.
    /// </summary>
    public interface IConnectionBuilder : IRuleSetup
    {
        IConnectionBuilder And<T>(string name, Func<Token, T, bool> joinCondition, 
            [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null);
        IConnectionBuilder Or<T>(string name, [CallerArgumentExpression(nameof(orConditions))] string? debugLabel = null, 
            params Func<Token, T, bool>[] orConditions);
        IConnectionBuilder AndNot<T>(string name, Func<Token, T, bool> joinCondition);
        IConnectionBuilder Where(Func<Token, bool> filter, string? debugLabel = null);
        // These are for when you want to chain multiple conditions on the same fact type without needing to repeat
        // the fact type in the method signature
        IConnectionBuilder And();
        IConnectionBuilder Or();

        void Then(Action<Token> action, int salience = 0);
        void CtxThen(Action<RuleExecutionContext> action, int salience = 0);
    }

    /// <summary>
    /// This interface defines the methods for building evaluation conditions in a rule. It allows for specifying conditions that operate on individual 
    /// facts, as well as joining conditions that connect multiple facts together.
    /// </summary>
    public interface IEvaluationBuilder
    {
        IEvaluationBuilder Trace(string label, TextWriter? output = null);
        IEvaluationBuilder Where<T>(string name, Func<T, bool> initialCondition = null, 
            [CallerArgumentExpression(nameof(initialCondition))] string? debugLabel = null);
        IAggregationBuilder Where<T>(Func<Token, T, bool> joinCondition);
        IAggregationBuilder Group<TRightFact>(string alphaMemoryName);
        IAggregationBuilder GroupBy<TRightFact, TKey>(Func<TRightFact, TKey> keySelector, string asKeyName, string alphaMemoryName = "default");
        IEvaluationBuilder JoinWith<T>(AlphaMemory nextAlpha, Func<Token, T, bool> condition);
        IEvaluationBuilder Exists<T>(string name, Func<Token, T, bool> joinCondition, 
            [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null);
        IEvaluationBuilder Not<T>(string name, Func<Token, T, bool> joinCondition,
            [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null);
        IEvaluationBuilder AndNot<T>(string name, Func<Token, T, bool> joinCondition, 
            [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null);
        IConnectionBuilder And<T>(string name, Func<Token, T, bool> joinCondition, 
            [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null);
        IConnectionBuilder Or<T>(string name, [CallerArgumentExpression(nameof(orConditions))] string? debugLabel = null,
            params Func<Token, T, bool>[] orConditions);
        IConnectionBuilder Where(Func<Token, bool> filter, string? debugLabel = null);
        IEvaluationBuilder Having(Func<Token, bool> predicate, [CallerArgumentExpression(nameof(predicate))] string? debugLabel = null);
        // These are for when you want to chain multiple conditions on the same fact type without needing to repeat
        // the fact type in the method signature
        IConnectionBuilder And();
        IConnectionBuilder Or();

        void Then(Action<Token> action, int salience = 0);
        void CtxThen(Action<RuleExecutionContext> action, int salience = 0);
    }

    /// <summary>
    /// This interface defines the method for building aggregate conditions in a rule. It allows for specifying an aggregate predicate that 
    /// operates on a collection of facts, enabling the creation of rules that depend on the collective state of multiple facts rather than 
    /// just individual facts.
    /// </summary>
    public interface IAggregationBuilder
    {
        IAggregationBuilder Where<T>(Func<Token, T, bool> joinCondition);
        IAggregationBuilder Where<T>(Func<T, bool> filter);
        IEvaluationBuilder All<T>(Func<IEnumerable<T>, bool> aggregatePredicate);
        IEvaluationBuilder Sum<T>(Func<T, decimal> aggregatePredicate, string asVariableName);
        IEvaluationBuilder Sum<T>(Func<T, int> aggregatePredicate, string asVariableName);
        IEvaluationBuilder Average<T>(Func<T, decimal> aggregatePredicate, string asVariableName);
        IEvaluationBuilder Count<T>(string asVariableName);
        IEvaluationBuilder Min<T, TResult>(Func<T, TResult> selector, string asVariableName) where TResult : IComparable<TResult>;
        IEvaluationBuilder Max<T, TResult>(Func<T, TResult> selector, string asVariableName) where TResult : IComparable<TResult>;
    }

    /// <summary>
    /// The FluentConverter class provides a fluent interface for defining rules in the Rete engine. It implements the IRuleSetup, 
    /// IEvaluationBuilder, IConnectionBuilder, and IAggregationBuilder interfaces, allowing users to build complex rules using a natural and 
    /// readable syntax. The class internally uses a ReteBuilder to construct the rule based on the method calls made through the fluent 
    /// interface. This class helps to abstract away the complexities of the underlying Rete engine and provides a more intuitive way for 
    /// users to define rules, while still leveraging the capabilities of the engine.
    /// </summary>
    /// <typeparam name="TInitial">The type of the initial fact that the rule operates on.</typeparam>
    public class FluentConverter<TInitial> : IRuleSetup, IEvaluationBuilder, IConnectionBuilder, IAggregationBuilder
    {
        /// <summary>
        /// The ReteBuilder instance that is used internally to construct the rule based on the method calls made through the fluent interface.
        /// </summary>
        private readonly ReteBuilder<TInitial> _builder;
        /// <summary>
        /// The ReteEngine instance that is used to create the ReteBuilder and ultimately build the rule. This is passed in through the constructor.
        /// </summary>
        private readonly ReteEngine _engine;
        /// <summary>
        /// An instance to build group operations in the Rete network. It allows the user to define conditions for grouping facts and specify 
        /// aggregation operations such as Sum, Count, and Average on the grouped data. The interface is generic and works with an initial 
        /// fact type TInitial, while the specific type of facts being grouped is determined by the implementation.  This is a shim that
        /// reduces the template signature from 2 types (TInital, TRightFact) to 1 type (TInitial)
        /// </summary>
        private IGroupAggregationShim<TInitial>? _groupShim;
        /// <summary>
        /// The name of the aggregate being built. This is used to keep track of the current aggregate when building rules that involve aggregation, 
        /// allowing for multiple aggregates to be defined within the same rule without conflicts.
        /// </summary>
        private string aggregateName = "default_agg";

        /// <summary>
        /// The constructor for the FluentConverter class. It takes a ReteEngine instance and a rule name as parameters, which are used to create a 
        /// new ReteBuilder instance.
        /// </summary>
        /// <param name="engine">The ReteEngine instance used to create the ReteBuilder.</param>
        /// <param name="ruleName">The name of the rule being defined.</param>
        public FluentConverter(ReteEngine engine, string ruleName, int priority = 0)
        {
            _engine = engine;
            _builder = new ReteBuilder<TInitial>(engine, ruleName, priority);
            // This is instantiated in the Group or GroupBy call when creating a rule
            _groupShim = null;
        }

        /// <summary>
        /// A convenience method that allows for chaining multiple conditions on the same fact type without needing to repeat the fact type in the method 
        /// signature.  This allows for the progression of conditions in a more natural way, where you can start with a condition on a fact type and then 
        /// chain additional conditions on the same fact type using <see cref="And"/> and <see cref="Or"/> without needing to specify the fact type again. 
        /// This helps to keep the rule definition more concise and readable when dealing with multiple conditions on the same fact type.
        /// </summary>
        /// <returns>The current <see cref="IConnectionBuilder"/> (this instance) to continue building the rule.</returns>
        public IConnectionBuilder And()
        {
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder{TInitial}.AgendaGroup"/> that assigns this rule to an agenda group.
        /// </summary>
        public IRuleSetup AgendaGroup(string groupName)
        {
            _builder.AgendaGroup(groupName);
            return this;
        }

        /// <summary>
        /// A convenience method that allows for chaining multiple conditions on the same fact type without needing to repeat the fact type in the method 
        /// signature for similar reasons as with the <see cref="And"/> call above.
        /// </summary>
        /// <returns>The current <see cref="IConnectionBuilder"/> (this instance) to continue building the rule.</returns>
        public IConnectionBuilder Or()
        {
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.If that registers a global boolean condition.
        /// </summary>
        /// <param name="name">The name to assign to the global condition within the rule.</param>
        /// <param name="globalCondition">A function returning <c>true</c> when the global condition holds.</param>
        /// <returns>The current <see cref="IRuleSetup"/> to continue rule setup.</returns>
        public IRuleSetup If(string name, Func<bool> globalCondition)
        {
            _builder.If(name, globalCondition);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.If that registers a typed late evaluation condition.
        /// </summary>
        /// <typeparam name="T">The fact type the condition evaluates.</typeparam>
        /// <param name="name">The name to assign to the condition within the rule.</param>
        /// <param name="lateCondition">A predicate invoked with a fact of type <typeparamref name="T"/> to evaluate the condition.</param>
        /// <returns>The current <see cref="IConnectionBuilder"/> to continue building connections.</returns>
        public IConnectionBuilder If<T>(string name, Func<T, bool> lateCondition)
        {
            _builder.If(name, lateCondition);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.AndNot that registers an .And join condition,
        /// but negated to get the Not conditional.
        /// </summary>
        /// <typeparam name="T">The fact type the condition evaluates.</typeparam>
        /// <param name="name">The name to assign to the condition within the rule.</param>
        /// <param name="joinCondition">A predicate invoked with a token and a fact of type <typeparamref name="T"/>.</param>
        /// <returns></returns>
        public IConnectionBuilder AndNot<T>(string name, Func<Token, T, bool> joinCondition)
        {
            _builder.AndNot(name, joinCondition);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Priority that sets rule priority.
        /// </summary>
        /// <param name="priorityVal">The priority value to assign to the rule.</param>
        /// <returns>The current <see cref="IRuleSetup"/> to continue rule setup.</returns>
        public IRuleSetup Priority(int priorityVal)
        {
            _builder.Priority(priorityVal);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.First that marks the rule as first in ordering.
        /// </summary>
        /// <returns>The current <see cref="IRuleSetup"/> to continue rule setup.</returns>
        public IRuleSetup First()
        {
            _builder.First();
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Next that advances the rule ordering.
        /// </summary>
        /// <returns>The current <see cref="IRuleSetup"/> to continue rule setup.</returns>
        public IRuleSetup Next()
        {
            _builder.Next();
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Next that advances the rule ordering using a seed.
        /// </summary>
        /// <param name="seed">A seed value used when computing the next ordering position.</param>
        /// <returns>The current <see cref="IRuleSetup"/> to continue rule setup.</returns>
        public IRuleSetup Next(int seed)
        {
            _builder.Next(seed);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.AutoFocus that sets the rule to capture processing focus automatically
        /// when group conditions are met.
        /// </summary>
        /// <returns>The current <see cref="IRuleSetup"/> to continue rule setup.</returns>
        public IRuleSetup AutoFocus()
        {
            _builder.AutoFocus();
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Where to add an initial evaluation condition on a fact type.
        /// </summary>
        /// <typeparam name="T">The fact type the condition evaluates.</typeparam>
        /// <param name="name">The name to assign to the fact in the rule.</param>
        /// <param name="debugLabel">An optional debug label for diagnostics.</param>
        /// <param name="initialCondition">An optional predicate evaluated against facts of type <typeparamref name="T"/>.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations.</returns>
        public IEvaluationBuilder Where<T>(string name, Func<T, bool> initialCondition = null ,[CallerArgumentExpression(nameof(initialCondition))] string? debugLabel = null)
        {
            _builder.Where(name, debugLabel, initialCondition);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Where to add a condition that continues to filter facts.
        /// </summary>
        /// <param name="filter">A predicate that is added to test facts' truth state</param>
        /// <param name="debugLabel">An optional debug label for diagnostics</param>
        /// <returns>The current <see cref="IConnectionBuilder"/> to continue building evaluations.</returns>
        public IConnectionBuilder Where(Func<Token, bool> filter, [CallerArgumentExpression(nameof(filter))] string? debugLabel = null)
        {
            _builder.Where(filter, debugLabel);
            return this;
        }

        /// <summary>
        /// Filters aggregated or grouped tokens using a post-aggregation predicate, equivalent to a SQL <c>HAVING</c> clause.
        /// </summary>
        /// <param name="predicate">The condition evaluated against the <see cref="Token"/> containing the aggregated variable(s).</param>
        /// <param name="debugLabel">Optional trace label automatically populated from the caller's predicate expression for diagnostic logging.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> instance to continue chaining rule conditions or actions.</returns>
        public IEvaluationBuilder Having(Func<Token, bool> predicate, [CallerArgumentExpression(nameof(predicate))] string? debugLabel = null)
        {
            _builder.Having(predicate, debugLabel);
            return this;
        }

        /// <summary>Adds a labeled pass-through trace checkpoint after the current rule condition.</summary>
        /// <param name="label">The trace label.</param>
        /// <param name="output">Optional writer for trace and node-state output.</param>
        /// <returns>This builder for continued rule construction.</returns>
        public IEvaluationBuilder Trace(string label, TextWriter? output = null)
        {
            _builder.Trace(label, output);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Where to add a join condition on a fact type.
        /// </summary>
        /// <typeparam name="T">The fact type the join condition evaluates.</typeparam>
        /// <param name="joinCondition">A predicate invoked with the current <see cref="Token"/> and a fact of type <typeparamref name="T"/>
        /// to evaluate the join condition.</param>
        /// <returns>The current <see cref="IAggregationBuilder"/> to continue building aggregations.</returns>
        public IAggregationBuilder Where<T>(Func<Token, T, bool> joinCondition)
        {
            _groupShim!.ApplyWhere(joinCondition);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Where which applies a single-fact filter predicate to restrict which
        /// items are included in the current group or aggregation before calculation.
        /// </summary>
        /// <typeparam name="T">The type of fact being filtered within the group.</typeparam>
        /// <param name="filter">The predicate evaluated against each candidate fact of type <typeparamref name="T"/>.</param>
        /// <returns>The current <see cref="IAggregationBuilder"/> instance to chain an aggregation operation.</returns>        
        public IAggregationBuilder Where<T>(Func<T, bool> filter)
        {
            _groupShim!.ApplyWhere(filter);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Group to start a new group of conditions for a fact type.
        /// </summary>
        /// <typeparam name="T">The fact type contained in the group.</typeparam>
        /// <param name="name">The name to assign to the group.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations.</returns>
        public IAggregationBuilder Group<TRightFact>(string alphaMemoryName)
        {
            _groupShim = (IGroupAggregationShim<TInitial>)_builder.Group<TRightFact>(alphaMemoryName);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.GroupBy which dynamically partitions incoming facts of type
        /// <typeparamref name="TRightFact"/> into buckets based on a derived key, emitting one aggregated token per
        /// distinct key without requiring a left-hand anchor fact.
        /// </summary>
        /// <typeparam name="TRightFact">The type of fact being grouped and aggregated.</typeparam>
        /// <typeparam name="TKey">The non-nullable type of the grouping key.</typeparam>
        /// <param name="keySelector">A function that extracts the grouping key from each fact of type <typeparamref name="TRightFact"/>.</param>
        /// <param name="asKeyName">The token alias under which each bucket's distinct grouping key will be stored and accessed downstream.</param>
        /// <param name="alphaMemoryName">The named <see cref="AlphaMemory"/> stream to draw facts from (defaults to <c>"default"</c>).</param>
        /// <returns>The current <see cref="IAggregationBuilder"/> instance to chain optional filters.</returns>
        public IAggregationBuilder GroupBy<TRightFact, TKey>(Func<TRightFact, TKey> keySelector, string asKeyName, string alphaMemoryName = "default")
            where TKey : notnull
        {
            _groupShim = (IGroupAggregationShim<TInitial>)_builder.GroupBy(keySelector, asKeyName, alphaMemoryName);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.StartWith to begin the rule with a provided alpha memory.
        /// </summary>
        /// <typeparam name="T">The fact type stored in the provided alpha memory.</typeparam>
        /// <param name="alpha">The <see cref="AlphaMemory"/> to start the rule with.</param>
        /// <param name="factName">The name to assign to the fact produced by the alpha memory.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations.</returns>
        public IEvaluationBuilder StartWith<T>(AlphaMemory alpha, string factName)
        {
            _builder.StartWith(alpha, factName);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.JoinWith to join the current token stream with another alpha memory.
        /// </summary>
        /// <typeparam name="T">The fact type in the next alpha memory.</typeparam>
        /// <param name="nextAlpha">The alpha memory to join with.</param>
        /// <param name="condition">A join predicate invoked with the current <see cref="Token"/> and a fact of type <typeparamref name="T"/>.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations.</returns>
        public IEvaluationBuilder JoinWith<T>(AlphaMemory nextAlpha, Func<Token, T, bool> condition)
        {
            _builder.JoinWith(nextAlpha, condition);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Not to add a negative (not) condition joined to the current token.
        /// </summary>
        /// <typeparam name="T">The fact type to test non-existence for.</typeparam>
        /// <param name="name">The name to assign to the negative test fact within the rule.</param>
        /// <param name="joinCondition">A join predicate invoked with the current <see cref="Token"/> and a fact of type <typeparamref name="T"/>.</param>
        /// <param name="debugLabel">An optional debug label for diagnostics.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations.</returns>
        public IEvaluationBuilder Not<T>(string name, Func<Token, T, bool> joinCondition, [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null)
        {
            _builder.Not(name, joinCondition, debugLabel);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.AndNot to add an additional negative (and not) condition joined to the current token.
        /// </summary>
        /// <typeparam name="T">The fact type to test non-existence for.</typeparam>
        /// <param name="name">The name to assign to the negative test fact within the rule.</param>
        /// <param name="joinCondition">A join predicate invoked with the current <see cref="Token"/> and a fact of type <typeparamref name="T"/>.</param>
        /// <param name="debugLabel">An optional debug label for diagnostics.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations.</returns>
        public IEvaluationBuilder AndNot<T>(string name, Func<Token, T, bool> joinCondition, [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null)
        {
            _builder.AndNot(name, joinCondition, debugLabel);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Exists to add an existence test joined to the current token.
        /// </summary>
        /// <typeparam name="T">The fact type to test existence for.</typeparam>
        /// <param name="name">The name to assign to the existence test fact within the rule.</param>
        /// <param name="joinCondition">A join predicate invoked with the current <see cref="Token"/> and a fact of type <typeparamref name="T"/>.</param>
        /// <param name="debugLabel">An optional debug label for diagnostics.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations.</returns>
        public IEvaluationBuilder Exists<T>(string name, Func<Token, T, bool> joinCondition, [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null)
        {
            _builder.Exists(name, joinCondition, debugLabel);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.From to start building an aggregate from a fact source.
        /// </summary>
        /// <typeparam name="T">The fact type that will be aggregated.</typeparam>
        /// <param name="alias">An optional alias name for the aggregate; if null the current aggregate name is preserved.</param>
        /// <param name="joinCondition">An optional join predicate used to relate tokens to items in the aggregate.</param>
        /// <param name="debugLabel">An optional debug label for diagnostics.</param>
        /// <returns>The current <see cref="IAggregationBuilder"/> to define aggregate predicates.</returns>
        public IAggregationBuilder From<T>(string? alias = null, Func<Token, T, bool> joinCondition = null, [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null)
        {
            aggregateName = alias ?? aggregateName;
            _builder.From(aggregateName, joinCondition, debugLabel);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.All to add an aggregate predicate that evaluates a collection of facts.
        /// </summary>
        /// <typeparam name="T">The fact type contained in the aggregate.</typeparam>
        /// <param name="aggregatePredicate">A predicate that receives the aggregated <see cref="IEnumerable{T}"/> and returns <c>true</c> if the 
        /// aggregate condition holds.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations after the aggregate.</returns>
        public IEvaluationBuilder All<T>(Func<IEnumerable<T>, bool> aggregatePredicate)
        {
            _builder.All(aggregateName, aggregatePredicate);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Sum to add an aggregate predicate that computes the sum of a numeric property 
        /// across a collection of facts.
        /// </summary>
        /// <typeparam name="T">The fact type contained in the aggregate.</typeparam>
        /// <param name="aggregatePredicate">A predicate that receives the aggregated <see cref="IEnumerable{T}"/> and returns <c>true</c> if the 
        /// aggregate condition holds.</param>
        /// <param name="asVariableName">The name to assign to the result of the aggregate computation.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations after the aggregate.</returns>
        public IEvaluationBuilder Sum<T>(Func<T, decimal> aggregatePredicate, string asVariableName)
        {
            _groupShim!.Sum<T>(aggregatePredicate, asVariableName);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Sum to add an aggregate predicate that computes the sum of a numeric property 
        /// across a collection of facts.   
        /// </summary>
        /// <typeparam name="T">The fact type contained in the aggregate.</typeparam>
        /// <param name="aggregatePredicate">A predicate that receives the aggregated <see cref="IEnumerable{T}"/> and returns <c>true</c> if the 
        /// aggregate condition holds.</param>
        /// <param name="asVariableName">The name to assign to the result of the aggregate computation.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations after the aggregate.</returns>
        public IEvaluationBuilder Sum<T>(Func<T, int> aggregatePredicate, string asVariableName)
        {
            _groupShim!.Sum<T>(aggregatePredicate, asVariableName);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Average to add an aggregate predicate that computes the average of a numeric property 
        /// across a collection of facts.       
        /// </summary>
        /// <typeparam name="T">The fact type contained in the aggregate.</typeparam>
        /// <param name="aggregatePredicate">A predicate that receives the aggregated <see cref="IEnumerable{T}"/> and returns <c>true</c> if the 
        /// aggregate condition holds.</param>
        /// <param name="asVariableName">The name to assign to the result of the aggregate computation.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations after the aggregate.</returns>
        public IEvaluationBuilder Average<T>(Func<T, decimal> aggregatePredicate, string asVariableName)
        {
            _groupShim!.Average<T>(aggregatePredicate, asVariableName);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Min to add an aggregate predicate that computes the Minimum value across a collection
        /// of facts.
        /// </summary>
        /// <typeparam name="T">The fact type contained in the aggregate.</typeparam>
        /// <typeparam name="TResult">The type of the resultant minumum value</typeparam>
        /// <param name="selector">The aggregate predicate.</param>
        /// <param name="asVariableName">The name to assign to the result of the aggregate computation.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations after the aggregate.</returns>
        public IEvaluationBuilder Min<T, TResult>(Func<T, TResult> selector, string asVariableName)
            where TResult : IComparable<TResult>
        {
            _groupShim!.Min(selector, asVariableName);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Max to add an aggregate predicate that computes the Maximum value across a collection
        /// of facts.
        /// </summary>
        /// <typeparam name="T">The fact type contained in the aggregate.</typeparam>
        /// <typeparam name="TResult">The type of the resultant maximum value</typeparam>
        /// <param name="selector">The aggregate predicate.</param>
        /// <param name="asVariableName">The name to assign to the result of the aggregate computation.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations after the aggregate.</returns>
        public IEvaluationBuilder Max<T, TResult>(Func<T, TResult> selector, string asVariableName)
            where TResult : IComparable<TResult>
        {
            _groupShim!.Max(selector, asVariableName);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Count to add an aggregate predicate that computes the count of a collection of facts.
        /// </summary>
        /// <typeparam name="T">The fact type contained in the aggregate.</typeparam>
        /// <param name="asVariableName">The name to assign to the result of the aggregate computation.</param>
        /// <returns>The current <see cref="IEvaluationBuilder"/> to continue building evaluations after the aggregate.</returns>
        public IEvaluationBuilder Count<T>(string asVariableName)
        {
            _groupShim!.Count(asVariableName);
            return this;
        }


        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.And that adds a join condition for a named fact.
        /// </summary>
        /// <typeparam name="T">The fact type to join.</typeparam>
        /// <param name="name">The name to assign to the fact within the rule.</param>
        /// <param name="joinCondition">A join predicate invoked with the current <see cref="Token"/> and a fact of type <typeparamref name="T"/>.</param>
        /// <param name="debugLabel">An optional debug label for diagnostics.</param>
        /// <returns>The current <see cref="IConnectionBuilder"/> to continue building connections.</returns>
        public IConnectionBuilder And<T>(string name, Func<Token, T, bool> joinCondition, [CallerArgumentExpression(nameof(joinCondition))] string? debugLabel = null)
        {
            _builder.And(name, joinCondition, debugLabel);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Or that adds an OR branch for a named fact with optional multiple conditions.
        /// </summary>
        /// <typeparam name="T">The fact type to evaluate in the OR branch.</typeparam>
        /// <param name="name">The name to assign to the fact within the OR branch.</param>
        /// <param name="debugLabel">An optional debug label for diagnostics.</param>
        /// <param name="orConditions">Optional join predicates; if provided the OR branch will succeed when any predicate succeeds.</param>
        /// <returns>The current <see cref="IConnectionBuilder"/> to continue building connections.</returns>
        public IConnectionBuilder Or<T>(string name, [CallerArgumentExpression(nameof(orConditions))] string? debugLabel = null, params Func<Token, T, bool>[] orConditions)
        {
            _builder.Or(name, debugLabel, orConditions);
            return this;
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.Then that registers the action to execute when the rule fires.
        /// </summary>
        /// <param name="action">The action to execute when the rule is activated; receives the matching <see cref="Token"/>.</param>
        /// <param name="salience">An optional salience (priority) modifier for the rule's activation.</param>
        public void Then(Action<Token> action, int salience = 0)
        {
            _builder.Then(action, salience);
        }

        /// <summary>
        /// A wrapper for <see cref="ReteBuilder<TInitial>"/>.CtxThen that registers the action to execute when the rule fires,
        /// providing access to the <see cref="RuleExecutionContext"/>.
        /// </summary>
        /// <param name="action">The action to execute when the rule is activated; receives the <see cref="RuleExecutionContext"/>.</param>
        /// <param name="salience">An optional salience (priority) modifier for the rule's activation.</param>
        public void CtxThen(Action<RuleExecutionContext> action, int salience = 0)
        {
            _builder.CtxThen(action, salience);
        }


    }
}
