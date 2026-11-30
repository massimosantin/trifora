namespace Trifora.Core.Tests;

public class SvgIconTests
{
    [Fact]
    public void Reads_the_shapes_of_a_Lucide_icon_as_paths_drawn_with_lines()
    {
        var icon = SvgIcon.Parse("""
            <!-- @license lucide-static v1.84.0 - ISC -->
            <svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24" fill="none"
                 stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
              <path d="M12 10v6" />
              <circle cx="12" cy="12" r="10" />
              <line x1="2" y1="3" x2="22" y2="21" />
              <rect width="18" height="11" x="3" y="11" rx="2" />
              <rect width="4" height="4" x="1" y="1" />
              <polyline points="9 18 15 12 9 6" />
              <polygon points="1,1 5,1 3,4" />
            </svg>
            """);

        Assert.Equal(24, icon.Size);
        Assert.True(icon.Stroked);
        Assert.Equal(2, icon.StrokeWidth);
        Assert.Equal(
        [
            "M12 10v6",
            "M2 12A10 10 0 1 0 22 12A10 10 0 1 0 2 12Z",
            "M2 3L22 21",
            "M5 11H19A2 2 0 0 1 21 13V20A2 2 0 0 1 19 22H5A2 2 0 0 1 3 20V13A2 2 0 0 1 5 11Z",
            "M1 1H5V5H1Z",
            "M9 18L15 12L9 6",
            "M1 1L5 1L3 4Z",
        ], icon.Paths);
    }

    [Fact]
    public void Leaves_out_what_draws_nothing_and_reads_filled_icons()
    {
        // Tabler frames its icons with an invisible square; Phosphor fills its own, behind a transparent one.
        var lines = SvgIcon.Parse("""<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5"><path stroke="none" d="M0 0h24v24H0z" fill="none"/><path d="M5 12l-2 0"/></svg>""");
        Assert.Equal(["M5 12l-2 0"], lines.Paths);
        Assert.Equal(1.5, lines.StrokeWidth);

        var filled = SvgIcon.Parse("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 256 256" fill="currentColor"><rect width="256" height="256" fill="none"/><path d="M219.31,108.68Z"/></svg>""");
        Assert.False(filled.Stroked);
        Assert.Equal(256, filled.Size);
        Assert.Equal(["M219.31,108.68Z"], filled.Paths);
    }
}
