using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class BlueprintScreenTests
{
    [Fact]
    public void A_selection_is_kept()
    {
        var screen = BlueprintScreen.Selected("Rover");

        Assert.Equal(BlueprintScreenState.Selected, screen.State);
        Assert.Equal("Rover", screen.Selection);
    }

    [Fact]
    public void A_null_selection_means_nothing_is_selected()
    {
        var screen = BlueprintScreen.Selected<string>(null);

        Assert.Equal(BlueprintScreenState.NothingSelected, screen.State);
        Assert.Null(screen.Selection);
    }
}
