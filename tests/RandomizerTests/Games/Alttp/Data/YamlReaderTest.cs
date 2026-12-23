namespace RandomizerTests.Games.Alttp.Data;

using Randomizer.Games.Alttp;

[TestClass]
public class YamlReaderTest
{
    [TestMethod]
    public void LoadEntrancesTest()
    {
        // TODO: Add more entrance types when they're done.
        var result = YamlReader.LoadEntrances("vanilla");
        Assert.IsNotEmpty(result.Fixed);
    }

    [TestMethod]
    public void LoadEdgesTest()
    {
        foreach (var name in new string[] { "base", "inverted", "normal" })
        {
            var result = YamlReader.LoadEdges(name);
            Assert.IsNotEmpty(result);
        }
    }

    [TestMethod]
    public void LoadTechEdgesTest()
    {
        // TODO: Add more tech types when they're done.
        foreach (var name in new string[] { "fake_flippers" })
        {
            var result = YamlReader.LoadEdgesFromTech(name);
            Assert.IsNotEmpty(result);
        }
    }

    [TestMethod]
    public void LoadVerticesTest()
    {
        var result = YamlReader.LoadVertices();
    }

    [TestMethod]
    public void LoadItemsTest()
    {
        var result = YamlReader.LoadItems();
        Assert.IsNotEmpty(result);
    }

    [TestMethod]
    public void LoadEnemiesTest()
    {
        var result = YamlReader.LoadEnemies();
        Assert.IsNotEmpty(result);
    }
}
