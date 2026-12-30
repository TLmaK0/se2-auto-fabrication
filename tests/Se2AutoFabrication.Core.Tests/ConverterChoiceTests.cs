using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class ConverterChoiceTests
{
    private static readonly HashSet<string> Ores = ["IronOre", "NickelOre", "CopperOre"];

    private static bool IsOre(string item) => Ores.Contains(item);

    private static Recipe R(string input, string output, int perRun = 1) =>
        new(new Dictionary<string, int> { [input] = 1 }, new Dictionary<string, int> { [output] = perRun });

    // Shapes seen in game 4.1.1.97: the smelter turns ores into basic components, the assembler turns
    // components into advanced ones.
    private static readonly Dictionary<string, Recipe> Smelter = new()
    {
        ["SmeltSteelPlate"] = R("IronOre", "SteelPlate"),
        ["SmeltMotor"] = R("NickelOre", "Motor"),
        ["SmeltWire"] = R("CopperOre", "Wire"),
    };

    private static readonly Dictionary<string, Recipe> Assembler = new()
    {
        ["AssembleCompressor"] = R("Motor", "Compressor"),
        ["AssembleHeavyPlate"] = R("SteelPlate", "HeavyPlate"),
    };

    [Fact]
    public void Converter_that_consumes_raw_materials_is_not_an_assembler()
    {
        Assert.False(ConverterChoice.IsAssembler(Smelter, IsOre));
        Assert.True(ConverterChoice.IsAssembler(Assembler, IsOre));
    }

    [Fact]
    public void Converter_without_recipes_is_not_an_assembler()
    {
        Assert.False(ConverterChoice.IsAssembler(new Dictionary<string, Recipe>(), IsOre));
    }

    [Fact]
    public void Item_both_can_make_goes_to_the_assembler()
    {
        var smelterToo = new Dictionary<string, Recipe>(Smelter) { ["SmeltCompressor"] = R("IronOre", "Compressor") };

        var result = ConverterChoice.Assign(
            new Dictionary<string, int> { ["Compressor"] = 3 }, [smelterToo, Assembler], IsOre);

        Assert.Empty(result.ItemsPerConverter[0]);
        Assert.Equal(new Dictionary<string, int> { ["Compressor"] = 3 }, result.ItemsPerConverter[1]);
        Assert.Empty(result.Unmakeable);
    }

    [Fact]
    public void Items_are_split_by_who_can_make_them()
    {
        var result = ConverterChoice.Assign(
            new Dictionary<string, int> { ["SteelPlate"] = 10, ["Motor"] = 2, ["Compressor"] = 1 },
            [Smelter, Assembler], IsOre);

        Assert.Equal(new Dictionary<string, int> { ["SteelPlate"] = 10, ["Motor"] = 2 }, result.ItemsPerConverter[0]);
        Assert.Equal(new Dictionary<string, int> { ["Compressor"] = 1 }, result.ItemsPerConverter[1]);
    }

    [Fact]
    public void Items_nobody_can_make_are_reported_with_their_amount()
    {
        var result = ConverterChoice.Assign(
            new Dictionary<string, int> { ["SteelPlate"] = 1, ["GravityCore"] = 4 }, [Smelter, Assembler], IsOre);

        Assert.Equal(new Dictionary<string, int> { ["GravityCore"] = 4 }, result.Unmakeable);
        Assert.Equal(new Dictionary<string, int> { ["SteelPlate"] = 1 }, result.ItemsPerConverter[0]);
    }

    [Fact]
    public void No_converters_means_everything_is_unmakeable()
    {
        var result = ConverterChoice.Assign(new Dictionary<string, int> { ["Wire"] = 5 }, [], IsOre);

        Assert.Empty(result.ItemsPerConverter);
        Assert.Equal(new Dictionary<string, int> { ["Wire"] = 5 }, result.Unmakeable);
    }

    [Fact]
    public void Among_equal_kinds_the_converter_that_makes_more_of_the_order_wins()
    {
        var small = new Dictionary<string, Recipe> { ["A1"] = R("Motor", "Compressor") };

        var result = ConverterChoice.Assign(
            new Dictionary<string, int> { ["Compressor"] = 1, ["HeavyPlate"] = 1 }, [small, Assembler], IsOre);

        Assert.Empty(result.ItemsPerConverter[0]);
        Assert.Equal(2, result.ItemsPerConverter[1].Count);
    }

    [Fact]
    public void A_tie_goes_to_the_first_converter()
    {
        var result = ConverterChoice.Assign(
            new Dictionary<string, int> { ["Compressor"] = 1 }, [Assembler, Assembler], IsOre);

        Assert.Single(result.ItemsPerConverter[0]);
        Assert.Empty(result.ItemsPerConverter[1]);
    }

    [Fact]
    public void Non_positive_amounts_are_ignored()
    {
        var result = ConverterChoice.Assign(
            new Dictionary<string, int> { ["SteelPlate"] = 0, ["GravityCore"] = -1 }, [Smelter], IsOre);

        Assert.Empty(result.ItemsPerConverter[0]);
        Assert.Empty(result.Unmakeable);
    }
}
