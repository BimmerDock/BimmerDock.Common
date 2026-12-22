using static BimmerDock.Ista.Tests.MadeUpIsta;

namespace BimmerDock.Ista.Tests;

public class RuleTests
{
    static readonly VehicleFilter E87Car = new() { Chassis = ["E87"] };

    static Dictionary<long, long[]> CarWith(params (long Property, long Value)[] values) => values.ToDictionary(v => v.Property, v => new[] { v.Value });

    [Fact]
    public void A_rule_answers_yes_no_or_unknown()
    {
        var rule = IstaRule.Parse(All(Is(1, 10), Any(Is(2, 20), Built(true, 200703)), Not(Is(3, 30))))!;
        Assert.True(rule.Evaluate(CarWith((1, 10), (2, 20), (3, 31)), 200501));
        Assert.True(rule.Evaluate(CarWith((1, 10), (2, 21), (3, 31)), 200703));
        Assert.False(rule.Evaluate(CarWith((1, 10), (2, 21), (3, 31)), 200702));
        Assert.False(rule.Evaluate(CarWith((1, 11), (2, 20)), 200501));
        // "Up to" a month is with that month
        var until = IstaRule.Parse(Built(false, 200712))!;
        Assert.Equal([true, true, false], new[] { 200711, 200712, 200801 }.Select(m => until.Evaluate(CarWith(), m)));
        // Nothing is known of property 3
        Assert.Null(rule.Evaluate(CarWith((1, 10), (2, 20)), 200501));
    }

    [Fact]
    public void A_damaged_rule_is_no_rule()
    {
        byte[] good = All(Is(1, 10), Built(false, 200703));
        Assert.NotNull(IstaRule.Parse(good));
        Assert.Null(IstaRule.Parse(good[..^1]));
        Assert.Null(IstaRule.Parse([.. good, 0]));
        Assert.Null(IstaRule.Parse([1, 255, 255, 255, 127]));
        Assert.Null(IstaRule.Parse([]));
        Assert.Null(IstaRule.Parse(Enumerable.Repeat((byte)3, 5000).ToArray()));
    }

    [Theory]
    [InlineData(true, "2017-03-01", false, true, true)]
    [InlineData(false, "2017-03-01", true, null, false)]
    // The last day of a month is all of it
    [InlineData(false, "2017-03-31", true, true, false)]
    // In the middle of the month: it may be either
    [InlineData(true, "2017-03-15", false, null, true)]
    [InlineData(false, "2017-03-15", true, null, false)]
    [InlineData(false, "0001-01-02", null, null, null)]
    public void A_rule_may_name_a_day(bool from, string day, bool? before, bool? inMonth, bool? after)
    {
        var rule = IstaRule.Parse(BuiltOn(from, DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture)))!;
        Assert.Equal([before, inMonth, after], new[] { 201702, 201703, 201704 }.Select(m => rule.Evaluate(CarWith(), m)));
    }

    [Fact]
    public void The_quicker_form_of_a_rule_gives_the_same_answers()
    {
        var random = new Random(7);
        var codes = new Dictionary<(NeedKind, long), string> { [(NeedKind.Option, Xenon)] = "522", [(NeedKind.ControlUnit, Ihka)] = "ihka" };
        int joined = 0;
        for (int i = 0; i < 3000; i++)
        {
            var rule = IstaRule.Parse(Random(random, 3, () => Is(random.Next(1, 4), random.Next(1, 5)), equipment: true))!;
            var quick = rule.Simplify();
            joined += quick.Flatten().OfType<IstaRule.HasAny>().Count();
            // Some properties are not known, others have several values
            var car = Enumerable.Range(1, 3).Where(_ => random.Next(5) > 0)
                .ToDictionary(p => (long)p, _ => Enumerable.Range(0, random.Next(1, 3)).Select(_ => (long)random.Next(0, 5)).Distinct().ToArray());
            foreach (int month in new[] { 200501, 200703, 201001 })
            {
                Assert.Equal(rule.Evaluate(car, month), quick.Evaluate(car, month));
                Assert.Equal(rule.Reduce(car, month, codes).ToString(), quick.Reduce(car, month, codes).ToString());
            }
        }
        Assert.True(joined > 500);
    }

    /// <summary>A rule by chance.</summary>
    internal static byte[] Random(Random random, int depth, Func<byte[]> has, bool equipment = false) => random.Next(depth == 0 ? 3 : 7) switch
    {
        0 or 1 => has(),
        2 => equipment && random.Next(2) == 0 ? random.Next(2) == 0 ? Option(Xenon) : Unit(Ihka) : Built(random.Next(2) == 0, random.Next(2004, 2012) * 100 + random.Next(1, 13)),
        3 => Not(Random(random, depth - 1, has, equipment)),
        4 => All(Enumerable.Range(0, random.Next(1, 4)).Select(_ => Random(random, depth - 1, has, equipment)).ToArray()),
        _ => Any(Enumerable.Range(0, random.Next(1, 6)).Select(_ => Random(random, depth - 1, has, equipment)).ToArray()),
    };

    // ---- Fits ----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_fit_survives_being_stored()
    {
        var fit = new CarFit([
            new FitEntry("E90", "N52", Steering.Left, FitEntry.Months(200503), FitEntry.Months(200703)),
            new FitEntry("E91", "N52", Steering.Left, FitEntry.Months(200503), FitEntry.Months(200703)),
            new FitEntry("E91", "", Steering.Unknown, 0, CarFit.Always)]);
        Assert.Equal(fit.Entries.ToHashSet(), CarFit.Read(fit.Write()).Entries.ToHashSet());

        VehicleFilter e90 = new() { Chassis = ["E90"] }, e91 = new() { Chassis = ["E91"] };
        Assert.True(fit.Applies(new VehicleFilter()));
        Assert.True(fit.Applies(e90 with { BuildMonth = new DateOnly(2007, 3, 1) }));
        Assert.False(fit.Applies(e90 with { BuildMonth = new DateOnly(2007, 4, 1) }));
        Assert.False(fit.Applies(e90 with { Steering = Steering.Right }));
        Assert.False(fit.Applies(e90 with { Engine = "N43" }));
        // Where ISTA says nothing about the engine, nothing is hidden
        Assert.True(fit.Applies(e91 with { Engine = "N43", Steering = Steering.Right }));
        Assert.False(fit.Applies(new VehicleFilter { Chassis = ["E92"] }));
    }

    [Fact]
    public void A_fit_with_needs_survives_being_stored()
    {
        Need xenon = Need.Parse("S522"), heater = Need.Parse("&(Cihka,S536)");
        var fit = new CarFit([new("E87", "N52", Steering.Left, 10, 20, xenon), new("E87", "N43", Steering.Left, 10, 20, heater), new("E87", "N43", Steering.Right, 10, 20, xenon), new("E87", "N20", Steering.Left, 10, 20)]);
        var read = CarFit.Read(fit.Write());
        Assert.Equal(fit.Entries.Select(e => (e.Engine, e.Steering, e.Need?.ToString())).Order(), read.Entries.Select(e => (e.Engine, e.Steering, e.Need?.ToString())).Order());
        Assert.Equal("S522", read.NeedOf(E87Car with { Engine = "N52" })!.ToString());
        Assert.Equal("|(&(Cihka,S536),S522)", read.NeedOf(E87Car with { Engine = "N43" })!.ToString());
        // Some of the cars need nothing
        Assert.Null(read.NeedOf(E87Car));
        HashSet<string> noXenon = ["522"];
        Assert.False(read.Applies(E87Car with { Engine = "N52" }, noXenon));
        Assert.True(read.Applies(E87Car with { Engine = "N43" }, noXenon));
        Assert.True(read.Applies(E87Car with { Engine = "N52" }));
    }

    // ---- Needs ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("S522")]
    [InlineData("!S522")]
    [InlineData("&(!S522,|(Ccicmr,Ccicr))")]
    [InlineData("|(&(Cses,S677),Eahm3p)")]
    public void A_need_survives_being_stored(string text) => Assert.Equal(text, Need.Parse(text).ToString());

    [Fact]
    public void Needs_are_simplified()
    {
        Need a = Need.Parse("S522"), not = Need.Parse("!S522"), b = Need.Parse("S536");
        Assert.Equal("&(S522,S536)", Need.AllOf([b, a, Need.None, a]).ToString());
        Assert.Same(Need.Impossible, Need.AllOf([a, b, Need.Impossible]));
        Assert.Same(Need.Impossible, Need.AllOf([a, b, not]));
        Assert.Same(Need.None, Need.AnyOf([a, b, not]));
        Assert.Same(Need.None, Need.AllOf([]));
        Assert.Same(Need.Impossible, Need.AnyOf([]));
        // With xenon light, or with xenon light and a heater
        Assert.Equal("S522", Need.AnyOf([a, Need.AllOf([a, b])]).ToString());
        foreach (string damaged in new[] { "", "!", "X1", "S", "S522)" })
            Assert.Throws<FormatException>(() => Need.Parse(damaged));
    }

    [Fact]
    public void Option_codes_are_read_the_way_others_write_them() =>
        Assert.Equal(["205", "522", "6FL", "609", "XE3"], OptionCodes.Parse("S205A, $522; 6fl 0609 and the XE3, 522 pcs 12345"));

    // ---- Chassis numbers and engines -----------------------------------------------------------------------------

    [Theory]
    [InlineData("va1 0500", "VA10500")]
    [InlineData("VAI-O5OO", "VA10500")]
    [InlineData("WBAAA11000VA10500", "WBAAA11000VA10500")]
    [InlineData(" wbaAA1100VA10500 ", null)]
    [InlineData("battery", null)]
    [InlineData("A10500", null)]
    [InlineData("", null)]
    public void A_chassis_number_is_recognized(string text, string? number) => Assert.Equal(number, Vin.Parse(text));

    [Theory]
    [InlineData("M57/TU2TOP engine", "M57")]
    [InlineData("M20", "M20")]
    [InlineData("S10 telephone", null)]
    [InlineData("-", null)]
    public void An_engine_family_is_recognized(string text, string? family) => Assert.Equal(family, Engines.FamilyOf(text));
}
