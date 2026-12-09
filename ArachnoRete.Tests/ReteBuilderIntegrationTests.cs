//-----------------------------------------------------------------------
// <copyright file="ReteBuilderIntegrationTests.cs">
//     Copyright (c) Steven Orton. All rights reserved.
//     Licensed under the GNU Lesser General Public License v2.1.
//     See LICENSE file in the ArachnoRete project root for full license
//     information.
// </copyright>
//-----------------------------------------------------------------------
using ArachnoRete.Core;
using ArachnoRete.Engine;
using System;
using System.Net.NetworkInformation;
using Xunit;
using static ArachnoRete.Core.Activation;

namespace ArachnoRete.Tests
{
    public class ReteBuilderIntegrationTests
    {
        [Fact]
        public void SimpleRule_Fires_When_Condition_Met()
        {
            var engine = new ReteEngine();

            bool fired = false;

            engine.Begin("SimpleRule")
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fired = true, salience: 0);

            var status = new SystemStatus { Name = "S1", IsActive = true };
            engine.Assert(status);

            engine.FireAll();

            Assert.True(fired);
        }

        [Fact]
        public void JoinRule_Fires_When_BothFactsPresent()
        {
            var engine = new ReteEngine();

            bool fired = false;

            engine.Begin("JoinRule")
                .Where<SystemStatus>("sys", s => s.IsActive)
                .And<Sensor>("sensor-join", (token, sensor) => sensor.IsTriggered)
                .Then(token => fired = true);

            var status = new SystemStatus { Name = "S2", IsActive = true };
            var sensor = new Sensor { Id = Guid.NewGuid(), IsTriggered = true, Type = "Generic" };

            engine.Assert(status);
            engine.Assert(sensor);

            engine.FireAll();

            Assert.True(fired);
        }
        [Fact]

        public void SimpleUpdateRule_Fires_When_Fact_Changes()
        {
            var engine = new ReteEngine();

            bool fired = false;

            engine.Begin("SimpleUpdateRule")
                .Where<SystemStatus>("sys", s => s.IsActive)
                .And<Sensor>("sensor", (token, sensor) => sensor.IsTriggered)
                .Then(token => fired = true);

            var status = new SystemStatus { Name = "S2", IsActive = true };
            var sensor = new Sensor { Id = Guid.NewGuid(), IsTriggered = false, Type = "Generic" };

            engine.Assert(status);
            engine.Assert(sensor);

            engine.FireAll();
            // IsTriggered is false, so the rule should not fire yet
            Assert.False(fired);

            // Now update the sensor to trigger the rule.
            // Update is not required because the triggered field is a
            // PropertyNotify property.
            sensor.IsTriggered = true;
            engine.FireAll();

            Assert.True(fired);
        }

        [Fact]
        public void NotRule_Prevents_Firing_When_NegatedFact_Present()
        {
            var engine = new ReteEngine();

            bool fired = false;

            engine.Begin("NotRule")
                .Where<SystemStatus>("sys", s => s.IsActive)
                // This rule is saying: "I want sensors that are not triggered"
                .Not<Sensor>("sensor-not", (token, sensor) => sensor.IsTriggered)
                .Then(token => fired = true);

            // Status is active, but the sensor is triggered, so the rule should not fire
            var status = new SystemStatus { Name = "S3", IsActive = true };
            var sensor = new Sensor { Id = Guid.NewGuid(), IsTriggered = true, Type = "Blocking" };

            engine.Assert(status);
            engine.Assert(sensor);

            engine.FireAll();

            Assert.False(fired);
        }

        [Fact]
        public void ExistsRule_Fires_When_MatchingFactExists()
        {
            var engine = new ReteEngine();

            bool fired = false;

            engine.Begin("ExistsRule")
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Exists<Sensor>("sensor-exists", (token, sensor) => sensor.Type == "Temperature")
                .Then(token => fired = true);

            var status = new SystemStatus { Name = "S4", IsActive = true };
            var sensor = new Sensor { Id = Guid.NewGuid(), IsTriggered = false, Type = "Temperature" };

            engine.Assert(status);
            engine.Assert(sensor);

            engine.FireAll();

            Assert.True(fired);
        }

        [Fact]
        public void StartWith_And_JoinWith_Rules_Fire_When_Both_AlphaFactsPresent()
        {
            var engine = new ReteEngine();

            bool fired = false;

            var alphaProduct = engine.GetAlphaMemory<Product>("product");
            var alphaInventory = engine.GetAlphaMemory<Inventory>("inventory");

            engine.Begin("StartJoinRule")
                .StartWith<Product>(alphaProduct, "productFact")
                .JoinWith<Inventory>(alphaInventory, (token, inv) => inv.ProductId == 1)
                .Then(token => fired = true);

            var product = new Product { ProductId = 1, Name = "Widget" };
            var inventory = new Inventory { ProductId = 1, Count = 10 };

            // StartWith/JoinWith use alpha memories, but assertions should still push facts into the engine
            engine.Assert(product);
            engine.Assert(inventory);

            engine.FireAll();

            Assert.True(fired);
        }

        [Fact]
        public void OrRule_Fires_When_Any_Alternate_Predicate_Matches()
        {
            var engine = new ReteEngine();

            bool firedBySensor = false;
            bool firedByStatus = false;

            // First rule: fires if SystemStatus.IsActive OR a Sensor.Type == "Temperature"
            engine.Begin("OrRule")
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Or<Sensor>("sensor-or", "orDbg",
                    (token, sensor) => sensor.Type == "Temperature")
                .Then(token => firedBySensor = true);

            // Second rule: separate rule that only depends on Where to ensure an OR can be bypassed by the other branch
            var engine2 = new ReteEngine();
            engine2.Begin("OrStatusRule")
                .Where<SystemStatus>("sys2", s => s.Name == "OrTrigger")
                .Then(token => firedByStatus = true);

            // Provide only a sensor that matches the OR predicate
            var status = new SystemStatus { Name = "S5", IsActive = true };
            var status2 = new SystemStatus { Name = "OrTrigger", IsActive = false };
            var sensor = new Sensor { Id = Guid.NewGuid(), IsTriggered = false, Type = "Temperature" };
            engine.Assert(status);
            engine2.Assert(status2);
            engine.Assert(sensor);

            engine.FireAll();

            Assert.True(firedBySensor);
            Assert.False(firedByStatus);
        }

        [Fact]
        public void IfRule_Fires_When_Global_Condition_Matches()
        {
            var engine = new ReteEngine();

            bool firedByStatus = false;
            bool globalCondition = true;

            // First rule: fires if SystemStatus.IsActive OR a Sensor.Type == "Temperature"
            engine.Begin("IfRule")
                .If("if", () => globalCondition == true)
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => firedByStatus = true);

            // Provide only a sensor that matches the OR predicate
            var status = new SystemStatus { Name = "S5", IsActive = true };
            var status2 = new SystemStatus { Name = "OrTrigger", IsActive = false };
            engine.Assert(status);

            engine.FireAll();

            Assert.True(firedByStatus);
        }

        [Fact]
        public void LateFilterRule_Fires_When_LateCondition_Matches()
        {
            // Create an engine with no beta sharing since we are assuming use
            // of late rules.
            var engine = new ReteEngine();
            bool firedByStatus = false;
            // Fires if SystemStatus.IsActive and a Sensor.Type == "Temperature",
            // but only if the sensor is triggered at the time of firing (late condition)
            engine.Begin("LateFilterRule")
                .Where<SystemStatus>("sys", s => s.IsActive)
                .And<Sensor>("sensor", (token, sensor) => sensor.Type == "Temperature")
                .If<Sensor>("sensor", (sensor) => sensor.IsTriggered)
                .Then(token => firedByStatus = true);
            // Provide both facts, but the sensor will only match the late condition, so the rule should still fire
            var status = new SystemStatus { Name = "LateStatus", Id = Guid.NewGuid(), IsActive = true };
            var sensor = new Sensor { Name = "Sensor", Id = Guid.NewGuid(), IsTriggered = true, Type = "Temperature" };
            engine.Assert(status);
            engine.Assert(sensor);
            engine.FireAll();
            Assert.True(firedByStatus);
        }

        [Fact]
        public void PriorityRule_Simple_Fire_Order()
        {
            var engine = new ReteEngine();
            string fireOrder = "";
            engine.Begin("PriorityRule1")
                .Priority(100)
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "A");
            engine.Begin("PriorityRule2")
                .Priority(200)
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "B");
            var status = new SystemStatus { Name = "S6", IsActive = true };
            engine.Assert(status);
            engine.FireAll();
            Assert.Equal("BA", fireOrder); // Rule with higher salience (B) should fire before A
        }
        [Fact]
        public void PriorityRule_First_Before_Next()
        {
            var engine = new ReteEngine();
            string fireOrder = "";
            engine.Begin("PriorityRule1")
                .Next()
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "A");
            engine.Begin("PriorityRule2")
                .First()
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "B");
            var status = new SystemStatus { Name = "S7", IsActive = true };
            engine.Assert(status);
            // Fire first activation (B), then check that the next activation is A
            engine.FireAll();
            Assert.Equal("BA", fireOrder);
        }
        [Fact]
        public void SalienceRule_First_Before_Next()
        {
            var engine = new ReteEngine();
            string fireOrder = "";
            engine.Begin("SalienceRule1")
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "A", 100);
            engine.Begin("SalienceRule2")
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "B", 200);
            var status = new SystemStatus { Name = "S8", IsActive = true };
            engine.Assert(status);
            // Fire first activation (B), then check that the next activation is A
            engine.FireAll();
            Assert.Equal("BA", fireOrder);
        }

        [Fact]
        public void PriorityAndSalience_Rules_Fire_In_Correct_Order()
        {
            var engine = new ReteEngine();
            string fireOrder = "";
            engine.Begin("ComplexPriorityRule1")
                .Priority(100)
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "A", 200);
            engine.Begin("ComplexPriorityRule2")
                .First()
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "B", 200);
            engine.Begin("TimeOrderPriorityRule3")
                .Priority(100)
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "C", 200);
            engine.Begin("ComplexPriorityRule4")
                .Priority(100)
                .Where<SystemStatus>("sys", s => s.IsActive)
                .Then(token => fireOrder += "D", 150);
            var status = new SystemStatus { Name = "S9", IsActive = true };
            engine.Assert(status);
            // Expected order: B (highest priority and salience), then C (time order, last seen first fires), then A (next in order), then D
            engine.FireAll();
            Assert.Equal("BCAD", fireOrder);
        }

        [Fact]
        public void TruthMaintenance_Retract_PreventsLowerPriorityRule()
        {
            // Arrange
            var engine = new ReteEngine();
            int fireCount = 0;
            var order = new Order { Text = "Test Order", IsProcessed = false };

            // Rule 1: High Priority - Retracts the order
            engine.Begin("HighPriority_Retract")
                .Priority(100)
                .Where<Order>("O", o => !o.IsProcessed)
                .Then(t => {
                    fireCount++;
                    var fact = t.Get<Order>("O");
                    engine.Retract(fact); // This should invalidate the next rule
                });

            // Rule 2: Low Priority - Should be cancelled by TM
            engine.Begin("LowPriority_ShouldNotFire")
                .Priority(50)
                .Where<Order>("O", o => !o.IsProcessed)
                .Then(t => {
                    fireCount++; // If this runs, TM failed
                });

            // Act
            engine.Assert(order);
            engine.FireAll();

            // Assert
            // If Truth Maintenance works, only Rule 1 fired.
            Assert.Equal(1, fireCount);
        }

        [Fact]
        public void RetractBeforeFireAll_CancelsOnlyTheRetractedFactMatch()
        {
            var engine = new ReteEngine();
            var firedFactIds = new Guid[2];
            var fireCount = 0;

            engine.Begin("ProcessCell")
                .Where<Fact>("Cell", _ => true)
                .Then(token => firedFactIds[fireCount++] = token.Get<Fact>("Cell").Id);

            var cell1 = new Fact { Id = Guid.NewGuid(), Name = "Cell1", Value = 100 };
            var cell2 = new Fact { Id = Guid.NewGuid(), Name = "Cell2", Value = 200 };

            engine.Assert(cell1, cell2);
            Assert.Equal(2, engine.Agenda.Activations.Count(activation => activation.State == ActivationStateEnum.Pending));

            engine.Retract(cell2);
            Assert.Single(engine.Agenda.Activations.Where(activation => activation.State == ActivationStateEnum.Pending));

            engine.FireAll();

            Assert.Equal(1, fireCount);
            Assert.Equal(cell1.Id, firedFactIds[0]);
        }

        [Fact]
        public void AutoRetraction_WhenConditionFails_DerivedFactIsRemoved()
        {
            var engine = new ReteEngine();
            int discountActiveCount = 0;

            var order = new Inventory { Id = Guid.NewGuid(), Count = 1500 };

            // Rule 1: High Value Order -> Logic Assert a Discount
            engine.Begin("HighValueDiscount")
                .Where<Inventory>("IHi", o => o.Count >= 1000 && !o.HasDiscount)
                .CtxThen(t => {
                    var inv = t.Match.Get<Inventory>("IHi");
                    inv.HasDiscount = true;
                    t.Update(inv, null);
                    t.Publish();
                    Console.WriteLine($"High value order detected (Count: {inv.Count}), applying discount.");
                });

            // Rule 2: Track if Discount is in memory
            engine.Begin("TrackDiscount")
                .Where<Inventory>("IDisc", o => o.HasDiscount)
                .Then(t => {
                    discountActiveCount++;
                });

            // Initial Assertion (Order is $1500)
            engine.Assert(order);
            engine.FireAll();
            Assert.True(
                discountActiveCount == 1,
                $"After the initial FireAll, expected one discount activation for order count {order.Count}, but got {discountActiveCount}.");
            // The Auto-Retraction Event
            // We update the order so it no longer meets the >= 1000 criteria
            order.Count = 500;
            engine.FireAll();

            // Verify the "TrackDiscount" rule didn't fire again 
            // Discount should have been retracted, so count should not increase
            Assert.True(
                discountActiveCount == 1,
                $"After updating the order count, expected one discount activation for order count {order.Count}, but got {discountActiveCount}.");
        }

        [Fact]
        public void ForwardChaining_EmergentFact_TriggersSubsequentRule()
        {
            var engine = new ReteEngine();
            string statusResult = "";

            // Detect a shipment request -> Assert Emergent Fact (Shipment)
            engine.Begin("DetectShipment")
                .First()
                .Where<Inventory>("O", o => o.Count > 1000)
                .Then(t => {
                    var order = t.Get<Inventory>("O");
                    // Assert the new Shipment fact
                    engine.Assert(new Shipment { Id = Guid.NewGuid(), ProductId = order.ProductId });
                });

            // React to the Emergent Fact
            engine.Begin("ApplyShipment")
                .Where<Shipment>("S")
                .Then(t => {
                    statusResult = "Shipped";
                });

            var order = new Inventory { Id = Guid.NewGuid(), Count = 1500 };

            // Start the chain going by asserting the initial fact that triggers the first rule
            engine.Assert(order);

            // FireAll must loop until no more rules are satisfied. 
            // This allows Rule 1 to fire, then Rule 2 to react to Rule 1's output.
            engine.FireAll();

            // If Forward Chaining works, Rule 2 fired because Rule 1 created the Shipment.
            Assert.Equal("Shipped", statusResult);
        }

        [Fact]
        public void FromAllAggregator_Fires_When_SumExceedsThreshold()
        {
            // This test validates both branches in the ReteBuilder.All predicate:
            // 1) When the late-filter receives a strongly-typed IEnumerable<T> (e.g. List<LineItem>)
            // 2) When the late-filter receives a non-generic IEnumerable (e.g. ReadOnlyCollection<object>)
            //
            // We implement two small rule scenarios to exercise each branch.

            var engine = new ReteEngine();

            // (1) -- Rule creating a non-generic IEnumerable created by the AllNode aggregator
            bool firedNonGeneric = false;

            engine.Begin("AggregateRule_NonGeneric")
                .Where<Order>("order", o => true)
                // The AllNode aggregator
                .And()
                .From<LineItem>("lineitems", (token, li) =>
                {
                    // Join line items to the current order by OrderId == Order.Id
                    var ord = token.Get<Order>("order");
                    return li.OrderId == ord.Id;
                })
                // From the aggregation created in the .From call, note the common name 'lineitems'
                .All<LineItem>(items => items.Sum(i => i.Amount) > 500m)
                .Then(token => firedNonGeneric = true);

            var orderA = new Order { Id = Guid.NewGuid() };
            var itemA1 = new LineItem { OrderId = orderA.Id, Amount = 300m };
            var itemA2 = new LineItem { OrderId = orderA.Id, Amount = 300m };

            engine.Assert(orderA);
            engine.Assert(itemA1);
            engine.Assert(itemA2);

            engine.FireAll();

            Assert.True(firedNonGeneric, "Aggregate (non-generic IEnumerable produced by AllNode) should fire when sum > 500.");

            // (2) -- Rule for strongly-typed IEnumerable<T> path (alpha fact is List<LineItem>) ---
            bool firedGeneric = false;

            // Build a new rule that receives a List<LineItem> directly from an alpha memory in an .And call
            engine.Begin("AggregateRule_Generic")
                .Where<Order>("order", o => true)
                // Introduce a strongly-typed IEnumerable<LineItem>
                .And<IEnumerable<LineItem>>("lineitemsGen", (token, items) =>
                {
                    // Just let everything through
                    return true;
                })
                // This is just to name the aggregate for the .All that follows)
                .From<LineItem>("lineitemsGen")
                .All<LineItem>(items => items.Sum(i => i.Amount) > 500m)
                .Then(token => firedGeneric = true);

            var orderB = new Order { Id = Guid.NewGuid() };
            // Create the aggregate IEnumerable<LineItem> as a List
            var itemList = new List<LineItem>
            {
                new LineItem { OrderId = orderB.Id, Amount = 300m },
                new LineItem { OrderId = orderB.Id, Amount = 300m }
            };

            engine.Assert(orderB);
            // Assert the strongly-typed list as a single alpha fact.
            engine.Assert(itemList);

            engine.FireAll();

            Assert.True(firedGeneric, "Aggregate (strongly-typed IEnumerable<LineItem> alpha fact) should fire when sum > 500.");
        }

        [Fact]
        public void DynamicRule_WhenAddedAtRuntime_MatchesExistingFacts()
        {
            // Setup engine and assert facts FIRST
            var engine = new ReteEngine();
            int fireCount = 0;

            var existingOrder = new Inventory { Id = Guid.NewGuid(), Count = 5000, ProductId = 20 };
            engine.Assert(existingOrder);

            // Define a rule AFTER the data is already in the system
            engine.Begin("RuntimeDiscountRule")
                .Where<Inventory>("O", o => o.Count > 1000)
                .Then(t => {
                    fireCount++;
                });

            // This should catch the match even though the Fact was asserted earlier
            engine.FireAll();

            // Assert
            Assert.Equal(1, fireCount);
        }

        [Fact]
        public void UpdateRule_WhenFactNoLongerMatches_RetractsPendingActivation()
        {
            // Arrange
            var engine = new ReteEngine();
            int fireCount = 0;

            // Only process orders that are NOT processed
            engine.Begin("ProcessNewOrders")
                .Where<Order>("O", o => !o.IsProcessed)
                .Then(t =>
                {
                    fireCount++;
                });

            var order = new Order { Id = Guid.NewGuid(), IsProcessed = false };

            // Assert the fact. It matches, so an activation goes to the Agenda.
            engine.Assert(order);

            // THE UPDATE TRIGGER
            // Change the state so it should NO LONGER match, then notify the engine.
            order.IsProcessed = true;
            engine.Update(order);

            // Act
            engine.FireAll();

            // If Truth Maintenance via Update works, the activation was removed and fireCount is 0.
            Assert.Equal(0, fireCount);
        }

        [Fact]
        public void SimpleRemoveRule_PreventsRuleFromFiring()
        {
            var engine = new ReteEngine();
            int fireCount = 0;

            engine.Begin("TemporaryRule")
                .Where<Order>("O", order => !order.IsProcessed)
                .And<Order>("O", (token, o) => o.Value as int? == 55)
                .Then(t => fireCount++);

            engine.Assert(new Order() { Id = Guid.NewGuid(), IsProcessed = false, Value = 55 });

            // Remove it before calling FireAll
            engine.RemoveRule("TemporaryRule");
            engine.FireAll();

            // It should never have fired
            Assert.Equal(0, fireCount);
        }

        [Fact]
        public void Refresh_ShouldPropagateExistingFacts_ToRulesAddedAfterAssertion()
        {
            var engine = new ReteEngine();
            string statusResult = "Pending";
            bool lateRuleFired = false;

            // Create initial test data
            var highStockInventory = new Inventory { Id = Guid.NewGuid(), ProductId = 101, Count = 1500 };

            // Define the first two baseline forward-chaining rules
            engine.Begin("DetectShipment")
                .First()
                .Where<Inventory>("O", o => o.Count > 1000)
                .Then(t => {
                    var order = t.Get<Inventory>("O");
                    // Assert the emergent Shipment fact
                    engine.Assert(new Shipment { Id = Guid.NewGuid(), ProductId = order.ProductId });
                });

            engine.Begin("ApplyShipment")
                .Next()
                .Where<Shipment>("S")
                .Then(t => {
                    statusResult = "Shipped";
                });

            // (1) -- Assert initial data and execute baseline network
            engine.Assert(highStockInventory);
            engine.FireAll();

            // Sanity Check: Baseline forward-chaining worked
            Assert.Equal("Shipped", statusResult);

            // (2) -- Define a NEW rule LATE (Facts are already inside the engine)
            engine.Begin("LateAuditRule")
                .Where<Inventory>("I", i => i.Count > 1000)
                // This joins the existing facts
                .Where<Shipment>("L")
                .Then(t => {
                    // If this fires, our late rule successfully matched both facts
                    lateRuleFired = true;
                });

            // At this specific moment, 'lateRuleFired' is still FALSE because 
            // the facts already passed the entry nodes before this rule existed.
            Assert.False(lateRuleFired);

            // (3) -- Trigger the Refresh to push facts back through
            engine.Refresh(highStockInventory, "I");
            engine.FireAll();

            Assert.True(lateRuleFired, "The late rule failed to fire after calling Refresh().");
        }

        [Fact]
        public void FireAll_ShouldRetainActivationsInList_AndMarkThemAsFired()
        {
            var engine = new ReteEngine();
            bool ruleFired = false;

            // Register a basic rule
            engine.Begin("SimpleVerificationRule")
                .Where<Inventory>("I", i => i.Count > 10)
                .Then(t => {
                    ruleFired = true;
                });

            // Fire the rule
            engine.Assert(new Inventory { ProductId = 999, Count = 50 });
            engine.FireAll();

            Assert.True(ruleFired, "The rule should have fired.");

            // Grabbing the historical activations from the Agenda after firing
            var historicalActivations = engine.Agenda.Activations;

            // Verify it still exists in the collection
            Assert.Single(historicalActivations);

            // Verify its exact state transition
            // The activation should have been changed to Fired, but not removed from the list.
            var loggedActivation = historicalActivations.First();
            Assert.Equal("SimpleVerificationRule", loggedActivation.RuleName);
            Assert.Equal(ActivationStateEnum.Fired, loggedActivation.State);
        }


        // Mock classes matching your domain entities
        public class GProduct
        {
            public int ProductId { get; set; }
            public string Name { get; set; } = "";
            public string Category { get; set; } = "";
        }

        public class GInventory
        {
            public int ProductId { get; set; }
            public int Quantity { get; set; }
        }

        [Fact]
        public void Group_ShouldBeIndependentOfAssertionOrder_WhenRightAssertedFirstOrLeftAssertedFirst()
        {
            // Arrange
            var engine = new ReteEngine();
            int ruleExecutionCount = 0;
            int finalRecordedCount = -1;

            engine.Begin("OrderIndependenceTest")
                .Where<GProduct>("P", p => p.Category == "Electronics")
                .Group<GInventory>("Products")
                    .Where<GInventory>((t, i) => i.ProductId == t.Get<GProduct>("P").ProductId)
                    .Sum<GInventory>(i => i.Quantity, "InventoryCount")
                .Then(t => {
                    ruleExecutionCount++;
                    finalRecordedCount = t.Get<int>("InventoryCount");
                });

            var tvProduct = new GProduct { ProductId = 12345, Name = "4K TV", Category = "Electronics" };
            var tvInventory = new GInventory { ProductId = 12345, Quantity = 5 };

            // Act & Assert Part A: Assert Right Side (Inventory) BEFORE Left Side (Product)
            engine.Assert(tvInventory);
            engine.Assert(tvProduct);
            engine.FireAll();

            Assert.Equal(1, ruleExecutionCount);
            Assert.Equal(5, finalRecordedCount);

            // Reset tracking variables for Part B
            ruleExecutionCount = 0;
            finalRecordedCount = -1;
            var engineSecondRun = new ReteEngine();

            engineSecondRun.Begin("OrderIndependenceTest_PartB")
                .Where<GProduct>("P", p => p.Category == "Electronics")
                .Group<GInventory>("Products")
                    .Where<GInventory>((t, i) => i.ProductId == t.Get<GProduct>("P").ProductId)
                    .Sum<GInventory>(i => i.Quantity, "InventoryCount")
                .Then(t => {
                    ruleExecutionCount++;
                    finalRecordedCount = t.Get<int>("InventoryCount");
                });

            // Act & Assert Part B: Assert Left Side (Product) BEFORE Right Side (Inventory)
            // This validates that your new UpdateAndPropagate Retract/Assert loop pushes updates
            engineSecondRun.Assert(tvProduct);   // Hits node first, initial count is 0
            engineSecondRun.Assert(tvInventory); // Hits node second, increments count to 5
            engineSecondRun.FireAll();

            // Downstream memories should cleanly retract the 0-count token, 
            // leaving exactly ONE final match activation with a count of 5.
            Assert.Equal(5, finalRecordedCount);
        }

        [Fact]
        public void Group_ShouldProduceZero_WhenNoMatchingInventoryExists()
        {
            // Arrange
            var engine = new ReteEngine();
            int finalRecordedCount = -1;

            engine.Begin("ZeroCountSafetyTest")
                .Where<GProduct>("P", p => p.Category == "Electronics")
                .Group<GInventory>("Products")
                    .Where<GInventory>((t, i) => i.ProductId == t.Get<GProduct>("P").ProductId)
                    .Sum<GInventory>(i => i.Quantity, "InventoryCount")
                .Then(t => {
                    finalRecordedCount = t.Get<int>("InventoryCount");
                });

            var tvProduct = new GProduct { ProductId = 99999, Name = "Isolated TV", Category = "Electronics" };

            // Act: Assert a product that has absolutely zero inventory facts available
            engine.Assert(tvProduct);
            engine.FireAll();

            // Assert: The fallback should cleanly register 0 instead of crashing or skipping evaluation
            Assert.Equal(0, finalRecordedCount);
        }

        [Fact]
        public void Group_ShouldDynamicallyUpdateDownstream_WhenInventoryQuantityChanges()
        {
            // Arrange
            var engine = new ReteEngine();
            int finalRecordedCount = -1;

            engine.Begin("DynamicRefreshTest")
                .Where<GProduct>("P", p => p.Category == "Electronics")
                .Group<GInventory>("Products")
                    .Where<GInventory>((t, i) => i.ProductId == t.Get<GProduct>("P").ProductId)
                    .Sum<GInventory>(i => i.Quantity, "InventoryCount")
                .Then(t => {
                    finalRecordedCount = t.Get<int>("InventoryCount");
                });

            var tvProduct = new GProduct { ProductId = 555, Name = "Smart Hub", Category = "Electronics" };
            var tvInventory = new GInventory { ProductId = 555, Quantity = 10 };

            engine.Assert(tvInventory);
            engine.Assert(tvProduct);
            engine.FireAll();

            Assert.Equal(10, finalRecordedCount); // Initial verification

            // Act: Modify the entity property and fire your Rete engine's Refresh pipeline
            tvInventory.Quantity = 15;
            engine.Refresh(tvInventory, "Products");
            engine.FireAll();

            // Assert: The network node must have intercepted the refresh, calculated 15,
            // retracted the 10-count token, and updated the activation reference smoothly.
            Assert.Equal(15, finalRecordedCount);
        }


        [Fact]
        public void DownstreamRule_ShouldFireAndUnFire_WhenChildGroupingSumChanges()
        {
            // Arrange
            var engine = new ReteEngine();
            int ruleExecutionCount = 0;

            // Compile a rule that requires a threshold of EXACTLY 10 or more total items
            engine.Begin("ThresholdDefensiveRule")
                .Where<GProduct>("P", p => p.Category == "Electronics")
                .Group<GInventory>("Products")
                    .Where<GInventory>((t, i) => i.ProductId == t.Get<GProduct>("P").ProductId)
                    .Sum<GInventory>(i => i.Quantity, "InventoryCount")
                .And<GProduct>("P", (token, product) => token.Get<int>("InventoryCount") >= 10) // Downstream constraint
                .Then(t => {
                    ruleExecutionCount++;
                });

            var tvProduct = new GProduct { ProductId = 777, Name = "Control Console", Category = "Electronics" };
            var warehouseA = new GInventory { ProductId = 777, Quantity = 6 };
            var warehouseB = new GInventory { ProductId = 777, Quantity = 6 }; // Total = 12

            // Act Step 1: Assert items so the sum is 12 (Above the >= 10 threshold)
            engine.Assert(tvProduct);
            engine.Assert(warehouseA);
            engine.Assert(warehouseB);

            // At this point, an activation SHOULD be sitting on your Agenda 
            // because 12 >= 10. Do NOT call FireAllRules yet so we can test un-firing.

            // Mutate a child fact to push the sum BELOW the threshold (6 + 2 = 8)
            warehouseB.Quantity = 2;
            engine.Refresh(warehouseB);

            // The child update (12 -> 8) cascaded through the GroupingNode.
            // It should have issued a Retract down to the trailing BetaMemory.
            // The rule condition (8 >= 10) is now false, so the activation must be UN-FIRED (removed from the Agenda).
            engine.FireAll();

            // The rule should NOT have executed because it was retracted before firing!
            Assert.Equal(0, ruleExecutionCount);

            // Mutate the child fact to push the sum back ABOVE the threshold (6 + 9 = 15)
            warehouseB.Quantity = 9;
            engine.Refresh(warehouseB);

            // The update (8 -> 15) cascades down. 15 >= 10 is true.
            // The rule should re-fire and put a brand new activation back onto the Agenda.
            engine.FireAll();

            // The rule should have executed exactly once now.
            Assert.Equal(1, ruleExecutionCount);
        }
    }


}