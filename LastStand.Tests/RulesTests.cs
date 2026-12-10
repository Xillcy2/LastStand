using System.Numerics;
using LastStand;
using Meitou.Simulation.Bodies;

namespace LastStand.Tests;

public class OrderTests
{
    static Destination D(string key, float km, PlaceKind kind = PlaceKind.Town, bool bar = true, bool known = true) =>
        new(key, key, Vector3.Zero, km * 1000 * Destinations.UnitsPerMetre, kind, bar, known, "Faction");

    [Fact]
    public void Nearest_first_and_chosen_by_default()
    {
        var (places, chosen) = Destinations.Order([D("far", 9), D("near", 2), D("mid", 5)], WakePlace.Nearest, false, 0);
        Assert.Equal(["near", "mid", "far"], places.Select(p => p.Key));
        Assert.Equal(0, chosen);
    }

    [Fact]
    public void A_place_without_a_bar_counts_as_half_as_far_again()
    {
        var (places, _) = Destinations.Order([D("barless", 2, bar: false), D("bar", 2.5f)], WakePlace.Nearest, false, 0);
        Assert.Equal("bar", places[0].Key);   // 2 x 1.5 = 3 > 2.5
    }

    [Fact]
    public void Places_too_close_to_the_fall_are_left_out_while_there_is_a_farther_one()
    {
        var (places, _) = Destinations.Order([D("same town", 0.01f), D("next town", 3)], WakePlace.Nearest, false, 0);
        Assert.Equal(["next town"], places.Select(p => p.Key));
        var (only, _) = Destinations.Order([D("same town", 0.01f)], WakePlace.Nearest, false, 0);
        Assert.Single(only);   // nothing farther: better than nowhere
    }

    [Fact]
    public void Known_places_only_while_there_is_one()
    {
        var (places, _) = Destinations.Order([D("unknown", 2, known: false), D("known", 8)], WakePlace.Nearest, true, 0);
        Assert.Equal(["known"], places.Select(p => p.Key));
        var (all, _) = Destinations.Order([D("unknown", 2, known: false)], WakePlace.Nearest, true, 0);
        Assert.Single(all);
        var (off, _) = Destinations.Order([D("unknown", 2, known: false), D("known", 8)], WakePlace.Nearest, false, 0);
        Assert.Equal(2, off.Count);
    }

    [Fact]
    public void Outpost_first_only_when_asked()
    {
        var safe = new[] { D("town", 2), D("base", 9, PlaceKind.Outpost) };
        Assert.Equal("town", Destinations.Order(safe, WakePlace.Nearest, true, 0).Places[0].Key);
        var (places, chosen) = Destinations.Order(safe, WakePlace.Outpost, true, 0);
        Assert.Equal("base", places[chosen].Key);
        // No outpost: the nearest town.
        Assert.Equal("town", Destinations.Order([D("town", 2)], WakePlace.Outpost, true, 0).Places[0].Key);
    }

    [Fact]
    public void Random_picks_a_town_by_the_roll_and_never_the_outpost()
    {
        var safe = new[] { D("a", 2), D("b", 3), D("base", 1.5f, PlaceKind.Outpost), D("c", 4) };
        var picks = new HashSet<string>();
        for (ulong roll = 0; roll < 50; roll++)
        {
            var (places, chosen) = Destinations.Order(safe, WakePlace.Random, true, roll);
            Assert.NotEqual(PlaceKind.Outpost, places[chosen].Kind);
            picks.Add(places[chosen].Key);
        }
        Assert.Equal(3, picks.Count);
        var (p1, c1) = Destinations.Order(safe, WakePlace.Random, true, 7);
        var (p2, c2) = Destinations.Order(safe, WakePlace.Random, true, 7);
        Assert.Equal(p1[c1].Key, p2[c2].Key);   // same roll, same town (deterministic)
    }

    [Fact]
    public void No_place_at_all()
    {
        var (places, chosen) = Destinations.Order([], WakePlace.Nearest, true, 0);
        Assert.Empty(places);
        Assert.Equal(-1, chosen);
    }

    [Fact]
    public void The_note_says_what_how_far_and_whose()
    {
        Assert.Equal("town with a bar, 2.0 km, Faction", D("x", 2).Note);
        Assert.Equal("village, 500 m, Faction", D("x", 0.5f, PlaceKind.Village, bar: false).Note);
        Assert.Equal("your outpost, 3.0 km", D("x", 3, PlaceKind.Outpost).Note);
    }
}

public class TextsTests
{
    [Theory]
    [InlineData(DeathCause.BloodLoss, "Bleeding out.")]
    [InlineData(DeathCause.Starvation, "Starving to death.")]
    [InlineData(DeathCause.Eaten, "Being eaten alive.")]
    [InlineData(DeathCause.VitalPart, "Mortally wounded.")]
    [InlineData(DeathCause.None, "Mortally wounded.")]
    public void Cause_lines(DeathCause cause, string text) => Assert.Equal(text, Texts.Cause(cause));

    [Theory]
    [InlineData(5, "10 m")]
    [InlineData(1234, "120 m")]
    [InlineData(9940, "990 m")]
    [InlineData(9960, "1.0 km")]
    [InlineData(123456, "12.3 km")]
    public void Distances(float units, string text) => Assert.Equal(text, Texts.Distance(units));

    [Fact]
    public void Respawns_left()
    {
        Assert.Null(Texts.RespawnsLeft(null));
        Assert.Equal("This is the last respawn.", Texts.RespawnsLeft(1));
        Assert.Equal("3 respawns left.", Texts.RespawnsLeft(3));
    }

    [Fact]
    public void Price_line()
    {
        Assert.Null(Texts.Price(0, false));
        Assert.Equal("Price: the medic keeps 250 cats.", Texts.Price(250, false));
        Assert.Equal("Price: the medic keeps 250 cats, and what they carry stays where they fell.", Texts.Price(250, true));
    }

    [Fact]
    public void Wake_up_message_lists_what_happened()
    {
        string m = Texts.WokeUp("Ann", "Squin", DeathCause.Starvation, 120, 3, 1, 2);
        Assert.Equal("A stranger found Ann starving, fed them and carried them to Squin. The medic kept 120 cats. 3 things they carried stay where they fell. "
            + "Their animal followed them. 2 respawns left.", m);
        Assert.Equal("A stranger found Ann half-dead and carried them to Squin.", Texts.WokeUp("Ann", "Squin", DeathCause.VitalPart, 0, 0, 0, null));
        Assert.EndsWith("That was the last respawn.", Texts.WokeUp("Ann", "Squin", DeathCause.VitalPart, 0, 0, 0, 0));
        Assert.EndsWith(" 1 respawn left.", Texts.WokeUp("Ann", "Squin", DeathCause.VitalPart, 0, 0, 0, 1));
    }

    [Fact]
    public void Rescuer_variants_name_the_person_and_the_town()
    {
        for (int v = -2; v < 8; v++)
        {
            string m = Texts.WokeUp("Ann", "Squin", DeathCause.VitalPart, 0, 0, 0, null, v);
            Assert.Contains("Ann", m);
            Assert.Contains("Squin", m);
        }
        Assert.Equal(4, Enumerable.Range(0, 4).Select(v => Texts.WokeUp("Ann", "Squin", DeathCause.BloodLoss, 0, 0, 0, null, v)).Distinct().Count());
    }

    [Fact]
    public void Every_text_is_plain_ascii()
    {
        var all = new[]
        {
            Texts.Cause(DeathCause.Eaten), Texts.Fallen("A"), Texts.Price(10, true)!, Texts.WokeUp("A", "B", DeathCause.Eaten, 1, 2, 3, 4),
            Texts.Died("A"), Texts.PulledThrough("A"), Texts.HealedInPlace("A"), Texts.NoTown("A"), Texts.RespawnsLeft(0)!,
        };
        Assert.All(all, t => Assert.True(t.All(ch => ch is >= ' ' and <= '~'), t));
    }
}

public class OptionsTests
{
    [Fact]
    public void The_page_maps_onto_the_options()
    {
        var page = new SettingsPage { WhenFallen = SettingsPage.WhenChoices[1], WakeUpIn = SettingsPage.WakeChoices[2], MedicFee = 25, Pause = false };
        var o = page.ToOptions();
        Assert.True(o.AutoRespawn);
        Assert.Equal(WakePlace.Outpost, o.WakeUpIn);
        Assert.Equal(25, o.MedicFee);
        Assert.False(o.Pause);
        Assert.Equal(new Options(), new SettingsPage().ToOptions());   // the page's defaults are the mod's defaults
    }

    [Fact]
    public void Describe_names_the_choices()
    {
        Assert.Equal("off", new Options { Enabled = false }.Describe());
        Assert.Contains("asks (pausing)", new Options().Describe());
        Assert.Contains("medic takes 25% of your cats", new Options { MedicFee = 25 }.Describe());
    }
}

public class CauseRankTests
{
    [Fact]
    public void Eaten_tells_more_than_starving_more_than_a_mortal_wound_more_than_bleeding()
    {
        Assert.True(LastStandSystem.Rank(DeathCause.Eaten) > LastStandSystem.Rank(DeathCause.Starvation));
        Assert.True(LastStandSystem.Rank(DeathCause.Starvation) > LastStandSystem.Rank(DeathCause.VitalPart));
        Assert.True(LastStandSystem.Rank(DeathCause.VitalPart) > LastStandSystem.Rank(DeathCause.BloodLoss));
    }
}
