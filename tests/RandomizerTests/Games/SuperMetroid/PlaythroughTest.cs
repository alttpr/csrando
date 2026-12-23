namespace RandomizerTests.Games.SuperMetroid;

using System.Text.Json;
using Randomizer.Games;
using Randomizer.Games.SuperMetroid;
using Randomizer.Games.SuperMetroid.Model;
using Randomizer.Graph;
using World = Randomizer.Games.SuperMetroid.World;

[TestClass]
public sealed class PlaythroughTest
{
    private static readonly string[] MajorBossFlags =
    [
        "f_DefeatedKraid",
        "f_DefeatedPhantoon",
        "f_DefeatedDraygon",
        "f_DefeatedRidley",
    ];

    [TestMethod]
    public void Standalone_ProducesStatefulStrategyRoutes()
    {
        var config = new WorldConfig
        {
            SuperMetroid = new Randomizer.Games.SuperMetroid.Config(),
        };
        var randomizer = new Randomizer.Games.SuperMetroid.GameRandomizer(
            [config], new PRNG(4321));
        randomizer.Randomize();

        using var playthrough = JsonDocument.Parse(
            randomizer.SpoilerLog!.Spoiler["playthrough"]["data"]);
        var root = playthrough.RootElement;
        var pickups = root.GetProperty("spheres").EnumerateArray()
            .SelectMany(sphere => sphere.GetProperty("pickups").EnumerateArray())
            .ToList();
        var steps = pickups.SelectMany(pickup => pickup.GetProperty("path").EnumerateArray())
            .ToList();

        Assert.IsTrue(root.GetProperty("complete").GetBoolean(),
            $"Spheres: {root.GetProperty("spheres").GetArrayLength()}; pickups: " +
            string.Join(", ", pickups.Select(pickup =>
                pickup.GetProperty("item").GetProperty("name").GetString())));
        Assert.IsGreaterThan(1, root.GetProperty("spheres").GetArrayLength());
        Assert.IsGreaterThan(1, pickups.Count);
        Assert.Contains(pickup =>
            pickup.GetProperty("item").GetProperty("name").GetString() ==
            "f_DefeatedMotherBrain", pickups);
        Assert.DoesNotContain(item =>
            item.GetProperty("name").GetString() == "f_TourianOpen", root.GetProperty("startingItems").EnumerateArray());
        var motherBrain = pickups.Single(pickup =>
            pickup.GetProperty("item").GetProperty("name").GetString() ==
            "f_DefeatedMotherBrain");
        var motherBrainRequirements = motherBrain.GetProperty("requiredItems").EnumerateArray()
            .Select(item => item.GetProperty("name").GetString())
            .ToList();
        CollectionAssert.IsSubsetOf(MajorBossFlags, motherBrainRequirements);
        Assert.Contains(step => step.GetProperty("game").GetString() == "sm"
                && step.TryGetProperty("strategy", out var strategy)
                && !string.IsNullOrWhiteSpace(strategy.GetString()), steps);
        Assert.Contains(step => step.GetProperty("resourcesSpent").EnumerateArray()
            .Any(resource => resource.GetProperty("amount").GetInt32() > 0), steps);
        string[] ammoItems = ["Missile", "Super", "PowerBomb"];
        Assert.DoesNotContain(item => ammoItems.Contains(
                    item.GetProperty("name").GetString())
                && item.GetProperty("count").GetInt32() > 100, steps.SelectMany(step =>
                step.GetProperty("requirements").EnumerateArray()),
            "Scripted ammo drains must not become expansion requirements.");
        Assert.Contains(pickup => pickup.GetProperty("meta").GetBoolean(), pickups);
        Assert.Contains(pickup => !pickup.GetProperty("meta").GetBoolean(), pickups);
        var selfDependentPickups = pickups.Where(pickup =>
        {
            string? item = pickup.GetProperty("item").GetProperty("name").GetString();
            return item!.StartsWith("f_", StringComparison.Ordinal)
                && pickup.GetProperty("path").EnumerateArray()
                .SelectMany(step => step.GetProperty("requirements").EnumerateArray())
                .Any(requirement =>
                    requirement.GetProperty("name").GetString() == item);
        })
            .Select(pickup => pickup.GetProperty("item").GetProperty("name").GetString())
            .ToList();
        Assert.IsEmpty(selfDependentPickups,
            "A pickup route cannot require the pickup being acquired: " +
            string.Join(", ", selfDependentPickups));
        Assert.AreEqual(0, root.GetProperty("warnings").GetArrayLength());
    }

    [TestMethod]
    public void Standalone_RecordsReturnRoutesForItemPickups()
    {
        var config = new WorldConfig
        {
            SuperMetroid = new Randomizer.Games.SuperMetroid.Config(),
        };
        var randomizer = new Randomizer.Games.SuperMetroid.GameRandomizer(
            [config], new PRNG(4321));
        randomizer.Randomize();
        var world = (World)randomizer.Worlds[0];
        var start = (Randomizer.Games.SuperMetroid.Vertex)world.Start!;
        string startName = start.LogicalName ?? start.Name;

        using var playthrough = JsonDocument.Parse(
            randomizer.SpoilerLog!.Spoiler["playthrough"]["data"]);
        var pickups = playthrough.RootElement.GetProperty("spheres").EnumerateArray()
            .SelectMany(sphere => sphere.GetProperty("pickups").EnumerateArray())
            .ToList();
        var itemPickups = pickups.Where(pickup => !pickup.GetProperty("meta").GetBoolean()).ToList();
        Assert.IsNotEmpty(itemPickups);

        // Flags and other logic events are not places a player stands, so they carry no route back.
        Assert.IsTrue(pickups.Where(pickup => pickup.GetProperty("meta").GetBoolean())
            .All(pickup => !pickup.TryGetProperty("returnPath", out _)));

        int routed = 0;
        foreach (var pickup in itemPickups)
        {
            string location = pickup.GetProperty("location").GetProperty("name").GetString()!;
            Assert.IsTrue(pickup.TryGetProperty("returnPath", out var returnPath),
                $"{location}: item pickups record a return route");
            var steps = returnPath.EnumerateArray().ToList();
            if (steps.Count == 0)
                continue;
            routed++;

            // The route leaves from the pickup, is contiguous, and ends at the ship (the only
            // start a standalone seed has).
            Assert.AreEqual(location, steps[0].GetProperty("from").GetProperty("name").GetString());
            for (int i = 1; i < steps.Count; i++)
            {
                Assert.AreEqual(steps[i - 1].GetProperty("to").GetProperty("name").GetString(),
                    steps[i].GetProperty("from").GetProperty("name").GetString(),
                    $"{location}: return route is contiguous");
            }

            Assert.AreEqual(startName, steps[^1].GetProperty("to").GetProperty("name").GetString(),
                $"{location}: return route ends at the start");
        }

        Assert.IsGreaterThan(0, routed, "at least one pickup has a route back to the ship");
    }

    [TestMethod]
    public void RunwayEntranceConditions_AreOnlyReachableThroughMatchedArrivalStates()
    {
        var graph = new Randomizer.Graph.Graph();
        var world = new World(0, new WorldConfig
        {
            SuperMetroid = new Config(),
        }, graph, new PRNG(1234));
        graph.SetVertexIds();

        var aqueductDoor = (Randomizer.Games.SuperMetroid.Vertex)world.GetLocation(
            "Maridia - Aqueduct - Bottom Left Door");
        var aqueductItem = (Randomizer.Games.SuperMetroid.Vertex)world.GetLocation(
            "Maridia - Aqueduct - Top Right Left Item");

        Assert.DoesNotContain(strat => strat.Name == "Suitless Shinespark", aqueductDoor.Edges
            .OfType<Randomizer.Games.SuperMetroid.Edge>()
            .Where(edge => ReferenceEquals(edge.To, aqueductItem))
            .SelectMany(edge => edge.Strats ?? []),
            "A normal or internally reached door state must not expose comeInRunning.");

        var suitlessArrival = graph.GetVertices()
            .OfType<Randomizer.Games.SuperMetroid.Vertex>()
            .Single(vertex => vertex.LogicalName == aqueductDoor.Name
                && vertex.Edges.OfType<Randomizer.Games.SuperMetroid.Edge>()
                    .Where(edge => ReferenceEquals(edge.To, aqueductItem))
                    .SelectMany(edge => edge.Strats ?? [])
                    .Any(strat => strat.Name == "Suitless Shinespark"));

        var incomingSuitlessEdges = graph.GetVertices().SelectMany(vertex => vertex.Edges)
            .OfType<Randomizer.Games.SuperMetroid.Edge>()
            .Where(edge => ReferenceEquals(edge.To, suitlessArrival))
            .ToList();
        Assert.IsNotEmpty(incomingSuitlessEdges,
            "The Aqueduct conditioned arrival must have an incoming runway match.");
        Assert.IsTrue(incomingSuitlessEdges.All(edge => edge.Strats!.All(strat =>
                strat.ExitCondition is ExitCondition.LeaveWithRunway)),
            "A conditioned arrival state must only be entered from a matching runway exit.");
        Assert.Contains(strat => strat.Requires is not Requirement.Never, incomingSuitlessEdges.SelectMany(edge => edge.Strats!),
            "At least one Aqueduct runway must actually satisfy comeInRunning.");

        Type[] supportedConditions =
        [
            typeof(EntranceCondition.ComeInRunning),
            typeof(EntranceCondition.ComeInJumping),
            typeof(EntranceCondition.ComeInSpinning),
        ];
        var conditionedEdges = graph.GetVertices()
            .OfType<Randomizer.Games.SuperMetroid.Vertex>()
            .Where(vertex => vertex.LogicalName != null)
            .SelectMany(vertex => vertex.Edges
                .OfType<Randomizer.Games.SuperMetroid.Edge>()
                .SelectMany(edge => edge.Strats ?? []))
            .Where(strat => strat.EntranceCondition != null)
            .ToList();

        foreach (Type conditionType in supportedConditions)
        {
            Assert.Contains(strat =>
                    strat.EntranceCondition!.GetType() == conditionType, conditionedEdges,
                $"Expected an arrival-state edge for {conditionType.Name}.");
        }

        Assert.DoesNotContain(strat => strat.EntranceCondition != null
                && supportedConditions.Contains(strat.EntranceCondition.GetType()), graph.GetVertices()
            .OfType<Randomizer.Games.SuperMetroid.Vertex>()
            .Where(vertex => vertex.LogicalName == null)
            .SelectMany(vertex => vertex.Edges
                .OfType<Randomizer.Games.SuperMetroid.Edge>()
                .SelectMany(edge => edge.Strats ?? [])),
            "Supported entrance-conditioned strats leaked onto an ordinary node.");
    }

    [TestMethod]
    [DoNotParallelize]
    [DataRow(MapRandomizerSetting.None)]
    [DataRow(MapRandomizerSetting.Standard)]
    public void BossCount_GatesTourianOrMotherBrain(MapRandomizerSetting mapRandomizer)
    {
        var graph = new Randomizer.Graph.Graph();
        var worldConfig = new WorldConfig
        {
            SuperMetroid = new Config
            {
                Bosses = "2",
                MapRandomizer = mapRandomizer,
            },
        };
        string oldDataRoot = Randomizer.Games.SuperMetroid.Model.JsonReader.DataRoot;
        if (mapRandomizer == MapRandomizerSetting.Standard)
        {
            string sourceDataRoot = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                "../../../../../src/Randomizer/Games/SuperMetroid/data"));
            string mapCorpus = Path.Combine(sourceDataRoot, "maps");
            if (!Directory.Exists(mapCorpus)
                || !Directory.EnumerateFiles(
                    mapCorpus, "*.avro", SearchOption.AllDirectories).Any())
            {
                Assert.Inconclusive("Requires the local SM map-rando Avro corpus.");
            }

            Randomizer.Games.SuperMetroid.Model.JsonReader.DataRoot = sourceDataRoot;
        }

        World world;
        try
        {
            world = new World(0, worldConfig, graph, new PRNG(1234));
            graph.SetVertexIds();
        }
        finally
        {
            Randomizer.Games.SuperMetroid.Model.JsonReader.DataRoot = oldDataRoot;
        }

        Assert.AreEqual(mapRandomizer == MapRandomizerSetting.Standard,
            world.StartingItems.Has(world.GetItem("f_TourianOpen")));

        IReadOnlyList<Requirement> gates;
        if (mapRandomizer == MapRandomizerSetting.None)
        {
            gates = world.JsonData.Rooms.First(room => room.Name == "Statues Room").Strats
                .Where(strat => strat.Name == "Statues Cutscene")
                .Select(strat => strat.Requires)
                .ToList();
            Assert.HasCount(2, gates);
        }
        else
        {
            var motherBrainDoor = (Randomizer.Games.SuperMetroid.Vertex)world.GetLocation(
                "Tourian - Mother Brain Room - Right Door");
            gates = graph.GetVertices().SelectMany(vertex => vertex.Edges)
                .OfType<Randomizer.Games.SuperMetroid.Edge>()
                .Where(edge => ReferenceEquals(edge.To, motherBrainDoor)
                    && ((Randomizer.Games.SuperMetroid.Vertex)edge.From).RoomId
                        != motherBrainDoor.RoomId)
                .SelectMany(edge => edge.Strats ?? [])
                .Select(strat => strat.Requires)
                .Take(1)
                .ToList();

            var motherBrainLeftDoor = (Randomizer.Games.SuperMetroid.Vertex)world.GetLocation(
                "Tourian - Mother Brain Room - Left Blast Door");
            var blockedEdges = graph.GetVertices().SelectMany(vertex => vertex.Edges)
                .OfType<Randomizer.Games.SuperMetroid.Edge>()
                .Where(edge => (((Randomizer.Games.SuperMetroid.Vertex)edge.From).RoomId
                            == motherBrainLeftDoor.RoomId
                        && ((Randomizer.Games.SuperMetroid.Vertex)edge.From).NodeId
                            == motherBrainLeftDoor.NodeId
                        || ((Randomizer.Games.SuperMetroid.Vertex)edge.To).RoomId
                            == motherBrainLeftDoor.RoomId
                        && ((Randomizer.Games.SuperMetroid.Vertex)edge.To).NodeId
                            == motherBrainLeftDoor.NodeId)
                    && ((Randomizer.Games.SuperMetroid.Vertex)edge.From).RoomId
                        != ((Randomizer.Games.SuperMetroid.Vertex)edge.To).RoomId)
                .ToList();
            Assert.IsNotEmpty(blockedEdges);
            Assert.IsTrue(blockedEdges.SelectMany(edge => edge.Strats ?? [])
                .All(strat => strat.Requires is Requirement.Never));
        }

        Assert.HasCount(mapRandomizer == MapRandomizerSetting.None ? 2 : 1, gates);
        var inventory = world.StartingItems.Clone();
        inventory.AddItem(world.GetItem(MajorBossFlags[0]));
        var state = new VisitedState { Energy = 99 };

        foreach (var gate in gates)
        {
            Assert.IsFalse(world.RequirementHandler.HandleRequirement(
                gate, state, inventory, world, []).Met);
        }

        inventory.AddItem(world.GetItem(MajorBossFlags[1]));
        foreach (var gate in gates)
        {
            var result = world.RequirementHandler.HandleRequirement(
                gate, state, inventory, world, []);
            Assert.IsTrue(result.Met);
            Assert.AreEqual(2, result.UsedItems!.Keys.Count(MajorBossFlags.Contains));
        }
    }

    [TestMethod]
    public void ResourceCapacity_ConvertsResourceUnitsToExpansionCounts()
    {
        var graph = new Randomizer.Graph.Graph();
        var world = new World(0, new WorldConfig
        {
            SuperMetroid = new Config(),
        }, graph, new PRNG(1234));
        graph.SetVertexIds();
        var inventory = new Inventory();
        inventory.AddItem(world.GetItem("Missile"), 3);
        inventory.AddItem(world.GetItem("ETank"));
        inventory.AddItem(world.GetItem("ReserveTank"));
        var requirement = new Requirement.ResourceCapacity(
        [
            new ResourceTypeCount("Missile", 15),
            new ResourceTypeCount("RegularEnergy", 199),
            new ResourceTypeCount("ReserveEnergy", 100),
        ]);

        var result = world.RequirementHandler.HandleRequirement(
            requirement, new VisitedState { Energy = 99 }, inventory, world, []);

        Assert.IsTrue(result.Met);
        Assert.AreEqual(3, result.UsedItems!["Missile"]);
        Assert.AreEqual(1, result.UsedItems["ETank"]);
        Assert.AreEqual(1, result.UsedItems["ReserveTank"]);
    }

    [TestMethod]
    public void RequirementCostOr_UsesEachOperandsPowerBombCount()
    {
        var powerBombCost = new RequirementCost { PowerBombs = 2 };
        var missileCost = new RequirementCost { Missiles = 1 };

        Assert.AreEqual(missileCost, powerBombCost | missileCost);
    }
}
