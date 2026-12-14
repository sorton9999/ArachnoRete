```text
    \   |   /        _                   _                 ____      _       
  '. \  |  / .'     / \   _ __ __ _  ___| |__  _ __   ___ |  _ \ ___| |_ ___ 
--- (  (o)  ) ---  / _ \ | '__/ _` |/ __| '_ \| '_ \ / _ \| |_) / _ \ __/ _ \
  .' /  |  \ '.   / ___ \| | | (_| | (__| | | | | | | (_) |  _ <  __/ ||  __/
    /   |   \    /_/   \_\_|  \__,_|\___|_| |_|_| |_|\___/|_| \_\___|\__\___|
```

# ArachnoRete

A forward-chaining **Rete rule engine for .NET** featuring Beta-node sharing, a built-in **Truth Maintenance System (TMS)**, reactive property tracking, live aggregations, and structured network telemetry.

---

## Features

- **Fluent C# Rule Builder:** Express multi-fact joins, negated conditions (`Not`), existential checks, salience priorities, and agenda groups (`AgendaGroup` / `AutoFocus`) in strongly typed C#.
- **Beta-Node & Alpha-Node Sharing:** Automatically deduplicates shared condition prefixes across rules via `BetaNodeRegistry` with built-in cache hit/miss statistics.
- **Truth Maintenance System (TMS):** Support logical assertions (`InsertLogical`) that automatically retract derived facts when their supporting premises change or disappear.
- **Reactive Working Memory:** Implements `INotifyPropertyChanged` tracking (`Fact` / `SetField`) to incrementally refresh affected Alpha and Beta memories without re-evaluating unrelated rules.
- **Live Aggregations:** Built-in `Group` and `GroupBy` nodes supporting `Count`, `Sum`, `Average`, `Min`, `Max`, and `Having` predicates.
- **Telemetry & Graph Exporters:** Built-in activity sinks (`QueuedActivitySink`, `RingBufferActivitySink`, `ComposedDetailsSink`, `ThrottlingSink`, `BatchingSink`), cooperative `NetworkSnapshot` capture, and exporters for **DOT**, **Mermaid**, **JSON**, and standalone **HTML**.

---

## Packages

| Package                  | Description                                                                            | License  |
| :---                     | :---                                                                                   | :---     |
| **`ArachnoRete.Core`**   | Rete discrimination network nodes, TMS, graph walker, exporters, and telemetry sinks   | LGPL-2.1 |
| **`ArachnoRete.Engine`** | Fluent rule DSL, `ReteEngine`, `Agenda`, `BetaNodeRegistry`, and cooperative snapshots | LGPL-2.1 |

---

## Quick Start

### 1. Install via NuGet

```bash
dotnet add package ArachnoRete.Engine
```

### 2. Define Reactive Facts

```csharp
using ArachnoRete.Core;

public sealed class WeatherAlert : Fact
{
    private string _sector = string.Empty;
    private string _severity = "Clear";

    public string Sector
    {
        get => _sector;
        set => SetField(ref _sector, value, nameof(Sector));
    }

    public string Severity
    {
        get => _severity;
        set => SetField(ref _severity, value, nameof(Severity));
    }

    public override IFact Snapshot() => new WeatherAlert
    {
        Id = Id,
        Sector = Sector,
        Severity = Severity
    };
}

public sealed record GroundStopDirective(string Sector, string Reason);
```

### 3. Build Rules with Truth Maintenance (`InsertLogical`)

```csharp
using ArachnoRete.Engine;

var engine = new ReteEngine();

// Automatically assert a GroundStopDirective while Severity == "Severe",
// and automatically retract it via TMS the moment Severity returns to "Clear".
engine.Begin("SevereWeatherGroundStop")
    .Where<WeatherAlert>("WX", w => w.Severity == "Severe")
    .CtxThen(ctx =>
    {
        var wx = ctx.Match.Get<WeatherAlert>("WX");
        ctx.InsertLogical(new GroundStopDirective(wx.Sector, "Severe weather hold"));
		ctx.Publish();
    });

engine.Begin("LogGroundStop")
    .Where<GroundStopDirective>("STOP", _ => true)
    .Then(tok =>
    {
        var stop = tok.Get<GroundStopDirective>("STOP");
        Console.WriteLine($"[HOLD ACTIVE] {stop.Sector}: {stop.Reason}");
    });

var alert = new WeatherAlert { Sector = "Sector-A", Severity = "Severe" };
engine.Assert(alert);
engine.FireAll(); // -> [HOLD ACTIVE] Sector-A: Severe weather hold

// Updating the reactive property triggers incremental refresh and TMS retraction:
alert.Severity = "Clear";
engine.FireAll(); // -> GroundStopDirective is automatically retracted!
```

---

## Network Visualization & Telemetry

`ArachnoRete` includes built-in graph exporters and streaming telemetry primitives:

```csharp
var engine = new ReteEngine(new ReteEngineOptions
{
    EnableLiveActivityTracking = true,
    EnableSnapshots = true
});

// Export network topology as Mermaid, Graphviz DOT, or JSON
string mermaid = engine.ExportNetworkToMermaid();
string dot = engine.ExportNetworkToDot();

// Capture a thread-safe cooperative snapshot of graph topology, node memories, and recent events
NetworkSnapshot snapshot = await engine.RequestSnapshotAsync();
```

## Documentation

See full doxygen documentation of ArachnoRete at `https://sorton9999.github.io/ArachnoRete/`.

### ArachnoRete.LiveViz (Companion App)

**Coming Soon:**  For real-time browser-based debugging—featuring live token pulses, causal path trails, `JoinMiss` branch highlighting, multi-engine switching, and interactive working-memory snapshots—check out **ArachnoRete.LiveViz**.

---

## License

`ArachnoRete.Core` and `ArachnoRete.Engine` are licensed under the **GNU Lesser General Public License v2.1 (`LGPL-2.1-only`)**. See the [LICENSE](LICENSE) file for full details.
