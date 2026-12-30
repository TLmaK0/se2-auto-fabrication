using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class ProjectionAimTests
{
    [Fact]
    public void First_ghost_block_along_the_ray_is_found()
    {
        // Ghost blocks occupy 5.2 m to 6 m along the ray.
        var hit = ProjectionAim.FirstOccupied(2.6, 14.8, 0.1, t => t is >= 5.2 and <= 6.0);

        Assert.NotNull(hit);
        Assert.InRange(hit.Value, 5.2, 5.3);
    }

    [Fact]
    public void No_hit_when_the_ray_crosses_only_empty_cells_of_the_projection()
    {
        Assert.Null(ProjectionAim.FirstOccupied(2.6, 14.8, 0.1, _ => false));
    }

    [Fact]
    public void The_exit_point_itself_is_tested()
    {
        var hit = ProjectionAim.FirstOccupied(1.0, 1.05, 0.1, t => t >= 1.05);

        Assert.Equal(1.05, hit);
    }

    [Fact]
    public void A_ray_that_misses_the_box_has_no_hit()
    {
        Assert.Null(ProjectionAim.FirstOccupied(3.0, 2.0, 0.1, _ => true));
    }

    [Fact]
    public void Nearest_ghost_hit_wins()
    {
        var aimed = ProjectionAim.Choose([("Far", 12.0), ("Near", 5.3)], realHit: null);

        Assert.Equal("Near", aimed);
    }

    [Fact]
    public void Nothing_is_aimed_without_ghost_hits()
    {
        Assert.Null(ProjectionAim.Choose(Array.Empty<(string, double)>(), realHit: 4.0));
    }

    [Fact]
    public void A_real_block_in_front_of_the_ghost_hides_it()
    {
        // The player aims at a real block 2 m away; the ghost behind it is not what they aim at.
        Assert.Null(ProjectionAim.Choose([("Ghost", 5.3)], realHit: 2.0));
    }

    [Fact]
    public void A_real_block_behind_the_ghost_does_not_hide_it()
    {
        Assert.Equal("Ghost", ProjectionAim.Choose([("Ghost", 5.3)], realHit: 9.0));
    }
}

public class ProjectionLabelTests
{
    [Fact]
    public void Named_projection_attached_to_a_grid()
    {
        Assert.Equal("'Rover' (projection you are aiming at, attached to 'Base')", ProjectionLabel.Describe("Rover", "Base"));
    }

    [Fact]
    public void Named_free_projection()
    {
        Assert.Equal("'Rover' (projection you are aiming at)", ProjectionLabel.Describe("Rover", null));
    }

    [Fact]
    public void Unnamed_projection_attached_to_a_grid_is_never_called_by_the_grid_name()
    {
        Assert.Equal("the projection you are aiming at (attached to 'Base')", ProjectionLabel.Describe(" ", "Base"));
    }

    [Fact]
    public void Unnamed_free_projection()
    {
        Assert.Equal("the projection you are aiming at", ProjectionLabel.Describe(null, null));
    }
}
