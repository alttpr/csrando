namespace RandomizerTests.Games.SuperMetroid;

using Randomizer.Games;
using Randomizer.Games.SuperMetroid;
using Randomizer.Graph;
using World = Randomizer.Games.SuperMetroid.World;

[TestClass]
public sealed class StatefulSearcherTest
{
    /// <summary>
    /// Regression for a stalled playthrough (seed gDrCGVD9L4g6na7o): when several strats
    /// on one edge succeed, the searcher used to keep only the resource-best state. A free
    /// strat and one that spends ammo to clear blocks are incomparable (obstacle state is
    /// part of dominance), so the clearing state was dropped whenever a free strat also
    /// worked, and everything behind those blocks became unreachable for the rest of the
    /// search. Ice Beam Gate Room shows it: with Bombs the free "Base" strat gets below
    /// the crumble blocks, but only the Power Bomb strats clear obstacle C, which gates the
    /// junction that leads on to Crumble Shaft.
    /// </summary>
    [TestMethod]
    public void EdgeStrats_ExploreObstacleClearingStratEvenWhenAFreeStratSucceeds()
    {
        var world = new World(0, new WorldConfig { SuperMetroid = new Config() }, new Graph(), new PRNG(1));
        world.Graph.SetVertexIds();
        var door = (Randomizer.Games.SuperMetroid.Vertex)world.GetLocation("Norfair - Ice Beam Gate Room - Middle Left Door");
        var junction = world.GetLocation("Norfair - Ice Beam Gate Room - Junction Below Power Bomb Blocks");

        var inventory = new Inventory([.. new[] { "fixed", "Morph", "Bombs", "PowerBomb", "SpeedBooster", "Varia" }
            .Select(world.GetItem)]);
        var searcher = new StatefulSearcher(world.Graph, door, inventory);

        Assert.IsTrue(searcher.HasVisited(junction),
            "Power Bomb the Blocks must be explored even though Speed Booster offers a free way down.");
    }
}
