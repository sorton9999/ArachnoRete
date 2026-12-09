//-----------------------------------------------------------------------
// <copyright file="TerminalNode.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using ArachnoRete.Core.Telemetry;

namespace ArachnoRete.Core
{
    /// <summary>
    /// Represents a terminal node in a Rete network that schedules rule activations when matching facts are asserted.
    /// </summary>
    /// <remarks>A TerminalNode is the endpoint of a Rete rule network. When a fact matching the rule
    /// conditions reaches this node, it creates an activation and adds it to the agenda for later execution.
    /// TerminalNode instances are typically associated with a specific rule and action. No successor nodes should be
    /// added after a TerminalNode.</remarks>
    public class TerminalNode : IReteNode
    {
        /// <summary>
        /// Am event emtted by a Fact retraction.  The Token to retract is given along with the Rule Name.
        /// </summary>
        public event Action<string, Token>? TokenRetracted;
        /// <summary>
        /// The name of the rule associated with this terminal node. This is used for identification and debugging purposes when activations are 
        /// created and added to the agenda.
        /// This is part of the rule metadata.
        /// </summary>
        private readonly string _ruleName;
        /// <summary>
        /// The action to execute when an activation is fired for this terminal node. This action will be called with the token that triggered the activation, 
        /// allowing it to access the matched facts and perform the desired operations when the rule fires.
        /// This is part of the rule metadata.
        /// </summary>
        private readonly Action<Token>? _action;
        /// <summary>
        /// The agenda to which activations created by this terminal node will be added. The agenda is responsible for managing the execution of activations 
        /// based on their salience and other factors.
        /// </summary>
        private readonly Agenda _agenda;
        /// <summary>
        /// An integer representing the rule level priority of activations created by this terminal node. Higher priority values indicate that the rule will 
        /// fire before lower priority ones when multiple activations are pending.
        /// This is part of the rule metadata.
        /// This is a part of the rule metadata. 
        /// </summary>
        private readonly int _priority;
        /// <summary>
        /// An integer representing the condition level priority or salience of activations created by this terminal node. Higher salience values indicate higher 
        /// priority for execution when multiple activations are pending in the agenda. 
        /// This is a part of the rule metadata.
        /// </summary>
        private readonly int _salience;
        /// <summary>
        /// A list of global guard functions that are evaluated before adding an activation to the agenda. If any global guard returns false, the activation will 
        /// not be added.  
        /// This is a part of the rule metadata.
        /// </summary>
        private readonly List<Func<bool>> _globalGuards;
        /// <summary>
        /// A list of late filters that are evaluated at the time of activation, just before adding the activation to the agenda. Each late filter checks a specific 
        /// fact in the token against a predicate function. If any late filter returns false, the activation will not be added to the agenda. 
        /// This is a part of the rule metadata.
        /// </summary>
        private readonly List<LateFilter> _lateFilters;
        /// <summary>
        /// The metadata for the rule associated with this terminal node. This includes the rule name, action, agenda, global guards, late filters, priority, 
        /// and salience.
        /// </summary>
        private readonly RuleMetadata _ruleMetadata;
        /// <summary>
        /// A flag indicating the rule was set to Auto Focus mode.
        /// </summary>
        private bool _autoFocus;

        /// <summary>
        /// Initializes a new instance of the TerminalNode class with the specified rule metadata.
        /// </summary>
        /// <param name="metaData">The metadata for the rule associated with this terminal node. Cannot be null.</param>
        public TerminalNode(RuleMetadata metaData)
        {
            _ruleMetadata = metaData;
            _ruleName = metaData.Name;
            _action = metaData.Action;
            _agenda = metaData.Agenda;
            _globalGuards = metaData.GlobalGuards;
            _lateFilters = metaData.LateFilters;
            _priority = metaData.Priority;
            _salience = metaData.Salience;
            _autoFocus = metaData.AutoFocus;
        }

        /// <summary>
        /// Accesses the metadata associated with the rule for this terminal node. This includes the rule name, action, agenda, global guards, 
        /// late filters, priority, and salience.
        /// </summary>
        public RuleMetadata RuleMetadata { get { return _ruleMetadata; } }

        /// <summary>
        /// Returns an empty enumerable of successor nodes. Terminal nodes do not have any successors, as they are the endpoint 
        /// of a Rete rule network.
        /// </summary>
        public IEnumerable<IReteNode> Successors => Enumerable.Empty<IReteNode>();

        /// <summary>
        /// The parent node in the Rete network. This property allows for navigation back up the network from this node.
        /// </summary>
        public IReteNode? Parent { get; set; }

        /// <summary>
        /// Prevents adding a successor node to this terminal node.
        /// </summary>
        /// <remarks>Terminal nodes do not support successors. Calling this method has no effect other
        /// than logging a message.</remarks>
        /// <param name="node">The node that would be added as a successor. This parameter is ignored.</param>
        public void AddSuccessor(IReteNode node) { node.Parent = this; Console.WriteLine("[TerminalNode]: Nothing should come after this node."); }

        /// <summary>
        /// Adds a fact to the Rete network and, if it matches the rule conditions, creates an activation and adds it to the agenda.
        /// </summary>
        /// <param name="fact">The fact to assert. Must be a non-null object of type Token to be considered for activation.</param>
        public void Assert(object fact)
        {
            if (fact is Token finalMatch && ActivationConditionsPass(finalMatch))
            {
                if (NetworkActivity.Enabled) NetworkActivity.Publish(NetworkActivityKind.RuleFired, this, finalMatch);
                // If a context action is defined, create a RuleExecutionContext and invoke the context action.
                if (_ruleMetadata.ContextAction is Action<RuleExecutionContext> contextAction)
                {
                    if (_ruleMetadata.PublishChanges == null)
                    {
                        throw new InvalidOperationException("A staged rule action requires a publication callback.");
                    }
                    _agenda.Add(new Activation(
                        _ruleName,
                        contextAction,
                        _ruleMetadata.PublishChanges,
                        _ruleMetadata.PublishSideEffects,
                        finalMatch,
                        _priority,
                        _salience,
                        _autoFocus,
                        _ruleMetadata.AgendaGroupName));
                }
                // If a standard action is defined, create an activation with the action and add it to the agenda.
                else if (_action is Action<Token> action)
                {
                    _agenda.Add(new Activation(
                        _ruleName,
                        action,
                        finalMatch,
                        _priority,
                        _salience,
                        _autoFocus,
                        _ruleMetadata.AgendaGroupName));
                }
                // If neither action is defined, throw an exception indicating that the rule metadata must define an action.
                else
                {
                    throw new InvalidOperationException("Rule metadata must define an action.");
                }
            }
        }

        /// <summary>
        /// Cancels activations for a retracted match and clears its fired/refraction tracking for later re-entry.
        /// </summary>
        /// <param name="fact">The fact object to retract. Cannot be null.</param>
        public void Retract(object fact)
        {
            if (fact is Token token)
            {
                if (NetworkActivity.Enabled) NetworkActivity.Publish(NetworkActivityKind.Retract, this, token);
                if (_agenda.RemoveByRuleAndMatch(_ruleName, token, _ruleMetadata.AgendaGroupName) > 0 && _agenda.EnableConsoleTraceLogging)
                {
                    Console.WriteLine($"[RETRACT] Pending activation for rule '{_ruleName}' cancelled.");
                }
                _ruleMetadata.Agenda.ForgetActivation(_ruleName, token, _ruleMetadata.AgendaGroupName);
                // Emit a retraction event to remove any related tokens
                TokenRetracted?.Invoke(_ruleName, token);
            }
            else if (_agenda.RemoveByRuleAndFact(_ruleName, fact, _ruleMetadata.AgendaGroupName) > 0 && _agenda.EnableConsoleTraceLogging)
            {
                Console.WriteLine($"[RETRACT] Pending activation for rule '{_ruleName}' cancelled.");
            }
        }

        /// <summary>
        /// Rechecks terminal filters and offers an eligible tuple to the agenda for the current fact revision.
        /// </summary>
        /// <param name="fact">The fact object to refresh in the working memory. Cannot be null.</param>
        /// <param name="propertyName">The name of the property on the fact that has changed. Cannot be null or empty.</param>
        public void Refresh(object fact, string propertyName)
        {
            if (fact is not Token token) return;

            if (!ActivationConditionsPass(token))
            {
                Retract(token);
                return;
            }

            Assert(token);
        }

        /// <summary>
        /// Detects whether the activation conditions for this terminal node pass for the given token.
        /// This includes checking all global guards and late filters.
        /// </summary>
        /// <param name="match">The token to evaluate against the activation conditions.</param>
        /// <returns>True if all activation conditions pass; otherwise, false.</returns>
        private bool ActivationConditionsPass(Token match)
        {
            if (!_globalGuards.All(guard => guard())) return false;

            return _lateFilters.All(filter =>
            {
                var factToCheck = match.Get<object>(filter.Alias);
                return factToCheck != null && filter.Predicate(factToCheck);
            });
        }

        /// <summary>
        /// This would remove a successor node from this terminal node, but since terminal nodes do not have successors, this 
        /// method has no effect. It is included to satisfy the IReteNode interface contract, but it does not perform any 
        /// operations on the internal state of the terminal node. Calling this method will simply do nothing, as there are no 
        /// successors to remove.
        /// </summary>
        /// <param name="successor">The successor node to remove. Cannot be null.</param>
        public void RemoveSuccessor(IReteNode successor)
        {
            Successors?.ToList().Remove(successor);
        }

        /// <summary>
        /// A convenience method to remove this terminal node from its parent node. This is used when the terminal node is no longer needed or 
        /// when the structure of the Rete network changes. When this method is called, it checks if the terminal node has a parent node and, 
        /// if so, it calls the RemoveSuccessor method on the parent node to remove this terminal node from the list of successors. This 
        /// effectively disconnects the terminal node from the Rete network and prevents it from receiving any further tokens or participating 
        /// in rule activations. 
        /// </summary>
        public void RemoveFromParentNode()
        {
            this.Parent?.RemoveSuccessor(this);
        }

        /// <summary>
        /// Writes a formatted debug message to the console that includes the rule name and the specified fact, indented
        /// according to the given level.
        /// </summary>
        /// <param name="fact">The fact object to include in the debug output. This object is converted to a string using its ToString
        /// method.</param>
        /// <param name="level">The indentation level for the output. Each level increases the indentation by two spaces. The default is 0.</param>
        public void DebugPrint(object fact, int level = 0)
        {
            string indent = new string(' ', level * 2);
            Console.WriteLine($"{indent}TerminalNode:{_ruleName}:{fact}");
        }
    }
}
