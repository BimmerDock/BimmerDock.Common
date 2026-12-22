using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace BimmerDock.Ista;

/// <summary>The cars of ISTA, reduced to the kinds its rules can tell apart.</summary>
public sealed class IstaCars
{
    // The properties of a car, as the rules refer to them
    public const long ChassisProperty = 53088651, EngineProperty = 53363595, SteeringProperty = 53508235;

    sealed record Kind(string Chassis, string Engine, Steering Steering, int From, int To, IReadOnlyDictionary<long, long[]> Properties);

    readonly IReadOnlyList<Kind> kinds;
    readonly IReadOnlyDictionary<(NeedKind, long), string> codes;

    readonly IReadOnlySet<(long Property, long Value)> asked;

    IstaCars(IReadOnlyList<Kind> kinds, IReadOnlyDictionary<(NeedKind, long), string> codes, IReadOnlySet<(long, long)> asked) => (this.kinds, this.codes, this.asked) = (kinds, codes, asked);

    /// <param name="chassis">The chassis that are wanted (E90…).</param>
    /// <param name="rules">All rules that will be asked: cars they cannot tell apart become one kind.</param>
    /// <param name="codes">What the options and control units in the rules are called.</param>
    public static IstaCars Read(IstaSource source, IReadOnlySet<string> chassis, IEnumerable<IstaRule> rules, IReadOnlyDictionary<(NeedKind, long), string> codes, CancellationToken cancel)
    {
        using var index = source.Open(IstaSource.Index);
        var asked = rules.SelectMany(r => r.Flatten()).OfType<IstaRule.Has>().Select(h => (h.Property, h.Value)).ToHashSet();
        var properties = asked.Select(a => a.Property).ToHashSet();

        var values = new Dictionary<long, (long Property, string Name)>();
        foreach (var row in index.Rows("SELECT ID, PARENTID, COALESCE(NAME, TITLE_ENGB, '') FROM XEP_CHARACTERISTICS WHERE PARENTID IS NOT NULL"))
            values[row.Long(0)] = (row.Long(1), row.Text(2));
        cancel.ThrowIfCancellationRequested();

        var cars = new Dictionary<long, List<long>>();
        foreach (var row in index.Rows("SELECT TYPEKEYID, CHARACTERISTICID FROM XEP_VEHICLES"))
        {
            if (!cars.TryGetValue(row.Long(0), out var list))
                cars[row.Long(0)] = list = [];
            list.Add(row.Long(1));
        }

        // The months in which the cars of a type were built
        var built = ProductionOf(source, "VINRANGES", "PRODUCTIONDATE", cancel);
        // Some of those that were put together in other countries are from later months; a type that is only there stays without a period
        if (index.HasTable("VINRANGES_CKDALL"))
        {
            foreach (var (type, (from, to)) in ProductionOf(source, "VINRANGES_CKDALL", "PACKAGINGDATE", cancel))
            {
                if (built.ContainsKey(type))
                    Extend(built, type, from, to);
            }
        }

        var kinds = new Dictionary<string, Kind>();
        foreach (var (type, list) in cars)
        {
            var own = list.Append(type).Distinct().Where(values.ContainsKey).Select(v => (Value: v, values[v].Property, values[v].Name)).ToList();
            string body = NameOf(ChassisProperty);
            if (!chassis.Contains(body))
                continue;
            string engine = Engines.FamilyOf(NameOf(EngineProperty)) ?? "";
            var steering = SteeringOf(NameOf(SteeringProperty));
            var months = values.TryGetValue(type, out var key) && built.TryGetValue(key.Name, out var range) ? range : (From: 0, To: 0);
            // Of a value no rule asks for it only matters that it is another one (0)
            var known = own.Where(v => properties.Contains(v.Property)).GroupBy(v => v.Property)
                .ToDictionary(g => g.Key, g => g.Select(v => asked.Contains((g.Key, v.Value)) ? v.Value : 0).Distinct().Order().ToArray());
            string signature = $"{body} {engine} {steering} {months} " + string.Join(' ', known.OrderBy(k => k.Key).Select(k => $"{k.Key}={string.Join(',', k.Value)}"));
            kinds.TryAdd(signature, new Kind(body, engine, steering, months.From, months.To, known));

            string NameOf(long property) => own.FirstOrDefault(v => v.Property == property).Name ?? "";
        }
        return new IstaCars(kinds.Values.ToList(), codes, asked);
    }

    // SQLite would have to sort the millions of rows to group them by type
    static Dictionary<string, (int From, int To)> ProductionOf(IstaSource source, string table, string date, CancellationToken cancel)
    {
        var result = new Dictionary<string, (int From, int To)>();
        foreach (var part in source.InParts(table, ReadPart, cancel))
        {
            foreach (var (type, (from, to)) in part)
                Extend(result, type, from, to);
        }
        return result;

        Dictionary<string, (int From, int To)> ReadPart(SqliteConnection connection, string where)
        {
            var part = new Dictionary<string, (int From, int To)>();
            int count = 0;
            foreach (var row in connection.Rows($"SELECT TYPSCHLUESSEL, CAST({date}YEAR AS INT) * 100 + CAST({date}MONTH AS INT) FROM {table} WHERE {where} AND CAST({date}YEAR AS INT) > 1980"))
            {
                if (++count % 100_000 == 0)
                    cancel.ThrowIfCancellationRequested();
                int month = (int)row.Long(1);
                Extend(part, row.Text(0), month, month);
            }
            return part;
        }
    }

    static void Extend(Dictionary<string, (int From, int To)> months, string type, int from, int to) =>
        months[type] = months.TryGetValue(type, out var known) ? (Math.Min(known.From, from), Math.Max(known.To, to)) : (from, to);

    public static Steering SteeringOf(string name) => name switch { "LL" => Steering.Left, "RL" => Steering.Right, _ => Steering.Unknown };

    public int Count => kinds.Count;

    /// <summary>The chassis with the months they were built in (yyyyMM; 0 when ISTA does not say).</summary>
    public IReadOnlyDictionary<string, (int From, int To)> Chassis => kinds.GroupBy(k => k.Chassis)
        .ToDictionary(g => g.Key, g => (g.Where(k => k.From > 0).Select(k => k.From).DefaultIfEmpty().Min(), g.Max(k => k.To)));

    /// <summary>The months in which each kind of car was built, as <see cref="Fit"/> counts them.</summary>
    public IReadOnlyDictionary<(string Chassis, string Engine, Steering Steering), (int From, int To)> Production =>
        kinds.GroupBy(k => (k.Chassis, k.Engine, k.Steering)).ToDictionary(g => g.Key, g => (g.Min(k => First(k.From, k.To)), g.Max(k => Last(k.To))));

    static int First(int from, int to) => to > 0 ? FitEntry.Months(from) - 1 : 0;

    static int Last(int to) => to > 0 ? FitEntry.Months(to) + 1 : CarFit.Always;

    /// <summary>Cars that have the same answer to a rule, since they are the same in all the properties it asks for.</summary>
    sealed record Group(IReadOnlyDictionary<long, long[]> Properties, IReadOnlyList<Member> Members);

    readonly record struct Member(string Chassis, string Engine, Steering Steering, int From, int To);

    // By the properties a rule asks for: thousands of rules ask for the same few
    readonly ConcurrentDictionary<string, IReadOnlyList<Group>> groups = [];

    IReadOnlyList<Group> GroupsFor(long[] properties) => groups.GetOrAdd(string.Join(' ', properties), _ =>
        kinds.GroupBy(k => string.Join(' ', properties.Select(p => k.Properties.TryGetValue(p, out long[]? values) ? string.Join(',', values) : "-")))
            .Select(g => new Group(g.First().Properties, g.Select(k => new Member(k.Chassis, k.Engine, k.Steering, k.From, k.To)).Distinct().ToList())).ToList());

    /// <summary>The cars a rule allows. Null: all of them, at any time. Safe to call from several threads.</summary>
    /// <param name="rule">One of those that <see cref="Read"/> was told.</param>
    /// <exception cref="ArgumentException">
    /// The rule asks for something that no rule given to <see cref="Read"/> did: the cars are not told apart by it, and
    /// the answer would be wrong.
    /// </exception>
    public CarFit? Fit(IstaRule rule)
    {
        if (rule is IstaRule.All { Parts.Count: 0 } or IstaRule.Unknown)
            return null;
        var parts = rule.Flatten().ToList();
        if (parts.OfType<IstaRule.Has>().Any(h => !asked.Contains((h.Property, h.Value))))
            throw new ArgumentException("The rule was not among those the cars were read with", nameof(rule));
        int[] changes = parts.OfType<IstaRule.Built>().Select(b => b.Month).Distinct().Order().ToArray();
        long[] properties = parts.OfType<IstaRule.Has>().Select(h => h.Property).Distinct().Order().ToArray();
        bool everything = true, asksMore = parts.OfType<IstaRule.Fitted>().Any();
        rule = rule.Simplify();

        var ranges = new Dictionary<(string Chassis, string Engine, Steering Steering), HashSet<(int From, int To, Need Need)>>();
        // Between two changes the answer is the same: one for each of these periods, worked out when a car needs it
        var needs = new Need?[changes.Length + 1];
        foreach (var group in GroupsFor(properties))
        {
            Array.Clear(needs);
            foreach (var car in group.Members)
            {
                bool known = car.To > 0;
                int first = known ? car.From : 190001, last = known ? car.To : 209912;
                int begin = changes.Count(c => c <= first), end = Math.Max(begin, changes.Count(c => c <= last));
                for (int i = begin; i <= end; i++)
                {
                    var need = needs[i] ??= NeedIn(group, i == 0 ? 190001 : changes[i - 1]);
                    everything &= need == Need.None;
                    if (need == Need.Impossible)
                        continue;
                    // A month more before the first and after the last car that ISTA knows of
                    int from = i > begin ? FitEntry.Months(changes[i - 1]) : First(car.From, car.To);
                    int to = i < end ? FitEntry.Months(changes[i]) - 1 : Last(car.To);
                    var key = (car.Chassis, car.Engine, car.Steering);
                    if (!ranges.TryGetValue(key, out var list))
                        ranges[key] = list = [];
                    list.Add((from, to, need));
                }
            }
        }
        return everything ? null : new CarFit(ranges.OrderBy(r => r.Key).SelectMany(r => Merge(r.Value.ToList())
            .Select(p => new FitEntry(r.Key.Chassis, r.Key.Engine, r.Key.Steering, p.From, p.To, p.Need == Need.None ? null : p.Need))).ToList());

        // Most rules are only about the type and the month, and that is quicker to find out
        Need NeedIn(Group group, int month) =>
            rule.Evaluate(group.Properties, month) == false ? Need.Impossible : asksMore ? rule.Reduce(group.Properties, month, codes) : Need.None;
    }

    /// <summary>The same cars, whatever they must have besides.</summary>
    public static CarFit WithoutNeeds(CarFit fit) => new(fit.Entries.GroupBy(e => (e.Chassis, e.Engine, e.Steering)).OrderBy(g => g.Key)
        .SelectMany(g => Join(g.Select(e => (e.From, e.To)).ToList()).Select(p => new FitEntry(g.Key.Chassis, g.Key.Engine, g.Key.Steering, p.From, p.To))).ToList());

    /// <summary>
    /// Cars of other countries or bodies may need something else, but count as the same cars here: at any time there is
    /// one need that is enough for any of them.
    /// </summary>
    static IEnumerable<(int From, int To, Need Need)> Merge(List<(int From, int To, Need Need)> periods)
    {
        if (periods.All(p => p.Need.ToString() == periods[0].Need.ToString()))
            return Join(periods.Select(p => (p.From, p.To)).ToList()).Select(p => (p.From, p.To, periods[0].Need));
        var result = new List<(int From, int To, Need Need)>();
        int[] starts = periods.SelectMany(p => new[] { p.From, p.To + 1 }).Distinct().Order().ToArray();
        for (int i = 0; i < starts.Length - 1; i++)
        {
            var now = periods.Where(p => p.From <= starts[i] && p.To >= starts[i]).Select(p => p.Need).ToList();
            if (now.Count == 0)
                continue;
            var need = Need.AnyOf(now);
            if (result.Count > 0 && result[^1].To == starts[i] - 1 && result[^1].Need.ToString() == need.ToString())
                result[^1] = result[^1] with { To = starts[i + 1] - 1 };
            else
                result.Add((starts[i], starts[i + 1] - 1, need));
        }
        return result;
    }

    static IEnumerable<(int From, int To)> Join(List<(int From, int To)> periods)
    {
        periods.Sort();
        var open = periods[0];
        foreach (var next in periods.Skip(1))
        {
            if (next.From <= open.To + 1)
            {
                open.To = Math.Max(open.To, next.To);
                continue;
            }
            yield return open;
            open = next;
        }
        yield return open;
    }
}
