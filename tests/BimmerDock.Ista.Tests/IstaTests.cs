using static BimmerDock.Ista.Tests.MadeUpIsta;

namespace BimmerDock.Ista.Tests;

public sealed class IstaTests : IDisposable
{
    static readonly HashSet<string> ESeries = ["E30", "E84", "E87"];

    readonly MadeUpIsta ista = new();

    public void Dispose() => ista.Dispose();

    IstaCars Cars(IReadOnlyCollection<IstaRule> rules)
    {
        using var index = ista.Source.Open(IstaSource.Index);
        return IstaCars.Read(ista.Source, ESeries, rules, IstaEquipment.Read(index, rules).Codes, default);
    }

    CarFit? Fit(byte[] data)
    {
        var rule = IstaRule.Parse(data)!;
        return Cars([rule]).Fit(rule);
    }

    // ---- On disk -------------------------------------------------------------------------------------------------

    [Fact]
    public void Finds_an_ista_below_a_folder()
    {
        var source = Assert.Single(IstaSource.Find(ista.Folder, 2));
        Assert.Equal((ista.Root, "4.10.10", "07/2020", true), (source.Root, source.Version, source.Date, source.IsComplete));
        // The folder with the databases is as good
        Assert.Equal(ista.Root, IstaSource.TryOpen(Path.Combine(ista.Root, "SQLiteDBs"))!.Root);

        File.Delete(ista.FileOf(IstaSource.Pictures));
        Assert.Equal([IstaSource.Pictures], IstaSource.TryOpen(ista.Root)!.Missing);
        File.WriteAllText(ista.FileOf(IstaSource.Index), "SQLite format 3 it is not");
        Assert.Contains(IstaSource.Index, IstaSource.TryOpen(ista.Root)!.Missing);
        Assert.Null(IstaSource.TryOpen(ista.Folder));
    }

    [Fact]
    public void A_database_in_pieces_is_read_as_one()
    {
        // At places that are not the borders of a page
        string file = ista.FileOf(IstaSource.Texts);
        byte[] data = File.ReadAllBytes(file);
        File.WriteAllBytes(file, data[..5001]);
        File.WriteAllBytes(file + "_xzw_1", data[5001..9003]);
        File.WriteAllBytes(file + "_xzw_2", data[9003..]);
        using var contents = new IstaContents(ista.Source);
        Assert.Equal("<PAGE>In English</PAGE>", contents.ReadText(Text));
    }

    [Fact]
    public void Reads_texts_and_pictures()
    {
        using var contents = new IstaContents(ista.Source);
        Assert.Equal("<PAGE>In English</PAGE>", contents.ReadText(Text));
        Assert.Equal("<PAGE>For all</PAGE>", contents.ReadText(CommonText));
        Assert.Null(contents.ReadText(5));
        Assert.Null(contents.ReadStream(5));

        var pictures = IstaPictures.Read(ista.Source, new HashSet<long> { Page }, default);
        // The first picture is there three times
        Assert.Equal([new("G1", 811, ""), new("G5", 811, ""), new("G6", 811, ""), new("G2", 812, ".mp4")], pictures[Page]);
        Assert.Empty(pictures[999]);
        Assert.Equal(Film, contents.ReadStream(812));
    }

    [Fact]
    public void Nothing_is_written_into_the_folder()
    {
        var before = State();
        A_chassis_number_leads_to_a_type();
        Reads_texts_and_pictures();
        Assert.Equal(before, State());

        List<(string, long, DateTime)> State() => new DirectoryInfo(ista.Folder).EnumerateFiles("*", SearchOption.AllDirectories)
            .Select(f => (f.FullName, f.Length, f.LastWriteTimeUtc)).Order().ToList();
    }

    // ---- Cars ----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_rule_becomes_the_cars_it_is_for()
    {
        Assert.Null(Fit(All()));
        // True for all of them
        Assert.Null(Fit(Not(Is(Chassis, F30))));
        Assert.Empty(Fit(Is(Chassis, F30))!.Entries);
        Assert.Equal([new FitEntry("E30", "M20", Steering.Left, FitEntry.Months(198509) - 1, FitEntry.Months(199109) + 1)], Fit(Is(Chassis, E30))!.Entries);
        var facelift = Fit(All(Is(Engine, N43), Is(Steer, Right), Built(true, 200903)))!;
        Assert.Equal([new FitEntry("E87", "N43", Steering.Right, FitEntry.Months(200903), FitEntry.Months(201106) + 1)], facelift.Entries);
        Assert.Equal(FitEntry.Months(200902), Assert.Single(Fit(All(Is(Engine, N43), Is(Steer, Right), Built(false, 200902)))!.Entries).To);
        // Up to the very month in which the type was first built
        Assert.Equal(FitEntry.Months(200703), Assert.Single(Fit(All(Is(Engine, N43), Is(Steer, Right), Built(false, 200703)))!.Entries).To);
    }

    [Fact]
    public void A_fit_says_the_same_as_its_rule()
    {
        long[] chassis = [E87, E84, F30, E30], engines = [N52, N43, N20, M20], steering = [Left, Right];
        var random = new Random(5);
        var rules = Enumerable.Range(0, 400).Select(_ => IstaRule.Parse(RuleTests.Random(random, 3, () => random.Next(3) switch
        {
            0 => Is(Chassis, chassis[random.Next(4)]),
            1 => Is(Engine, engines[random.Next(4)]),
            _ => Is(Steer, steering[random.Next(2)]),
        }))!).ToList();
        var cars = Cars(rules);
        string[] names = ["E87", "E87", "E87", "E84", "", "E30"], families = ["N52", "N43", "N43", "N20", "", "M20"];
        int shown = 0, hidden = 0;
        foreach (var rule in rules)
        {
            var fit = cars.Fit(rule);
            for (int i = 0; i < Types.Length; i++)
            {
                var type = Types[i];
                if (type.Chassis == F30)
                    continue;
                var car = new Dictionary<long, long[]> { [Chassis] = [type.Chassis], [Engine] = [type.Engine], [Steer] = [type.Steering] };
                var filter = new VehicleFilter { Chassis = [names[i]], Engine = families[i], Steering = type.Steering == Left ? Steering.Left : Steering.Right };
                var last = new DateOnly(type.To / 100, type.To % 100, 1);
                for (var month = new DateOnly(type.From / 100, type.From % 100, 1); month <= last; month = month.AddMonths(1))
                {
                    bool expected = rule.Evaluate(car, month.Year * 100 + month.Month) != false;
                    Assert.Equal(expected, fit == null || fit.Applies(filter with { BuildMonth = month }));
                    _ = expected ? shown++ : hidden++;
                }
            }
        }
        Assert.True(shown > 10_000 && hidden > 10_000);
    }

    [Fact]
    public void What_a_document_needs_is_said()
    {
        Assert.Equal("S522", Fit(All(Is(Chassis, E84), Option(Xenon)))!.Entries.Single().Need!.ToString());
        Assert.Equal("!S522", Fit(All(Is(Chassis, E84), Not(Option(Xenon))))!.Entries.Single().Need!.ToString());
        Assert.Equal("|(Cihka,Ephone_a)", Fit(All(Is(Chassis, E84), Any(Unit(Ihka), Other(Phone))))!.Entries.Single().Need!.ToString());
        // With it after the change, for all before it
        Assert.Equal([null, "S522"], Fit(All(Is(Chassis, E84), Any(Built(false, 201203), Option(Xenon))))!.Entries.Select(e => e.Need?.ToString()));
    }

    [Fact]
    public void Parts_of_a_page_have_rules_of_their_own()
    {
        var parts = IstaParts.Read(ista.Source, [1, 3, 4], default);
        // Not the damaged one, nor the documents without any
        Assert.Equal([1], parts.Keys);
        Assert.Equal([7, 8], parts[1].Keys.Order());
        var cars = Cars(parts[1].Values.ToList());
        Assert.Equal(["N52"], cars.Fit(parts[1][7])!.Entries.Select(e => e.Engine));
        Assert.Equal(["N43", "N43"], cars.Fit(parts[1][8])!.Entries.Select(e => e.Engine));
    }

    [Fact]
    public void A_rule_the_cars_were_not_read_with_is_refused()
    {
        var cars = Cars([IstaRule.Parse(Is(Engine, N52))!]);
        Assert.NotNull(cars.Fit(IstaRule.Parse(Not(Is(Engine, N52)))!));
        Assert.Throws<ArgumentException>(() => cars.Fit(IstaRule.Parse(Is(Engine, N43))!));
    }

    [Fact]
    public void Knows_what_a_type_could_be_ordered_with()
    {
        IstaRule[] rules = [IstaRule.Parse(Any(Option(Xenon), Option(Heater)))!];
        using var index = ista.Source.Open(IstaSource.Index);
        var equipment = IstaEquipment.Read(index, rules);
        Assert.Equal("Xenon light", equipment.Names[(NeedKind.Option, "522")]);
        var types = equipment.ReadTypes(ista.Source, default);
        // Only those that some rule asks for
        Assert.Equal(["522", "536"], types["AA12"].Codes.Order());
        Assert.Equal(200703, types["AA12"].From);
        Assert.False(types.ContainsKey("AA14"));
    }

    [Fact]
    public void Knows_when_the_cars_were_built()
    {
        var cars = Cars([]);
        Assert.Equal(["E30", "E84", "E87"], cars.Chassis.Keys.Order());
        Assert.Equal((200409, 201106), cars.Chassis["E87"]);
    }

    [Fact]
    public void A_chassis_number_leads_to_a_type()
    {
        var ranges = IstaVins.Read(ista.Source, default);
        // Those of the F30 are not there, and the E87 that is in both tables only once
        Assert.Equal(["0010000", "VA10000", "VA11000", "VK10000", "VK20000"], ranges.Select(r => r.First));
        Assert.Equal((new IstaVins.CarType("AA11", "AA11", "M", "E87", "N52", Steering.Left, "130I"), 200503), (ranges[1].Type, ranges[1].Month));
        Assert.Equal(("AA12", "AA19", "A"), (ranges[2].Type.Code, ranges[2].Type.Vin, ranges[2].Type.Gearbox));
        Assert.Equal(Steering.Right, ranges[3].Type.Steering);
    }

    [Fact]
    public void Reading_can_be_cancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => IstaVins.Read(ista.Source, cancel.Token));
    }
}
