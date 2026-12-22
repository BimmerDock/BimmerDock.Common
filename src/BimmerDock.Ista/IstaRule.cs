using System.Buffers.Binary;

namespace BimmerDock.Ista;

/// <summary>The condition under which a document or folder of ISTA is meant for a car.</summary>
public abstract record IstaRule
{
    public sealed record All(IReadOnlyList<IstaRule> Parts) : IstaRule;

    public sealed record Any(IReadOnlyList<IstaRule> Parts) : IstaRule;

    public sealed record Not(IstaRule Part) : IstaRule;

    /// <summary>Built from this month on (yyyyMM), or before it.</summary>
    public sealed record Built(bool From, int Month) : IstaRule;

    /// <summary>A property of the car (chassis, engine, steering…) has this value.</summary>
    public sealed record Has(long Property, long Value) : IstaRule;

    /// <summary>
    /// "One of these values", in one step instead of one by one; the answer is the same. Only <see cref="Simplify"/>
    /// makes it: rules list hundreds of types.
    /// </summary>
    internal sealed record HasAny(long Property, IReadOnlySet<long> Values) : IstaRule;

    /// <summary>The car has an option, a control unit or other equipment, by the number ISTA has for it.</summary>
    public sealed record Fitted(NeedKind Kind, long Id) : IstaRule;

    /// <summary>Software, country and the like: neither the type of the car nor the user tells.</summary>
    public sealed record Unknown : IstaRule;

    static readonly Unknown Open = new();

    /// <summary>Null when the data does not follow the format: such a rule must not hide anything.</summary>
    public static IstaRule? Parse(ReadOnlySpan<byte> data)
    {
        int position = 0;
        var rule = Read(data, ref position, 0);
        return position == data.Length ? rule : null;
    }

    static IstaRule? Read(ReadOnlySpan<byte> data, ref int position, int depth)
    {
        if (position >= data.Length || depth > 60)
            return null;
        byte type = data[position++];
        int size = type switch { 1 or 2 => 4, 3 => 0, 4 or 0x13 => 9, 0x11 => 16, 0x14 => 10, _ => 8 };
        if (position + size > data.Length)
            return null;
        var body = data.Slice(position, size);
        position += size;
        switch (type)
        {
            case 1 or 2:
                int count = BinaryPrimitives.ReadInt32LittleEndian(body);
                if (count < 0 || count > data.Length)
                    return null;
                var parts = new IstaRule[count];
                for (int i = 0; i < count; i++)
                {
                    if (Read(data, ref position, depth + 1) is not { } part)
                        return null;
                    parts[i] = part;
                }
                return type == 1 ? new All(parts) : new Any(parts);
            case 3:
                return Read(data, ref position, depth + 1) is { } inner ? new Not(inner) : null;
            case 4:
                // 3 is "from this month on", 5 is "up to and including this month"
                long month = BinaryPrimitives.ReadInt64LittleEndian(body[1..]);
                return body[0] is 3 or 5 && month is > 190000 and < 210000 ? body[0] == 3 ? new Built(true, (int)month) : new Built(false, Next((int)month)) : Open;
            case 0x13:
                return body[0] is 3 or 5 ? BuiltOn(body[0] == 3, BinaryPrimitives.ReadInt64LittleEndian(body[1..])) : Open;
            case 0x11:
                return new Has(BinaryPrimitives.ReadInt64LittleEndian(body), BinaryPrimitives.ReadInt64LittleEndian(body[8..]));
            case 0x0C or 0x0D or 0x0E:
                return new Fitted(type switch { 0x0C => NeedKind.ControlUnit, 0x0D => NeedKind.Other, _ => NeedKind.Option }, BinaryPrimitives.ReadInt64LittleEndian(body));
            default:
                return Open;
        }
    }

    /// <summary>200712 → 200801</summary>
    static int Next(int month) => month % 100 >= 12 ? (month / 100 + 1) * 100 + 1 : month + 1;

    /// <summary>
    /// The same as <see cref="Built"/>, but with a day. Of a car only the month is known: in the month of a day in the
    /// middle of it the answer stays open.
    /// </summary>
    /// <param name="ticks">As <see cref="DateTime.Ticks"/>.</param>
    static IstaRule BuiltOn(bool from, long ticks)
    {
        if (ticks < new DateTime(1901, 1, 1).Ticks || ticks >= new DateTime(2099, 1, 1).Ticks)
            return Open;
        var day = new DateTime(ticks);
        int month = day.Year * 100 + day.Month, next = Next(month);
        if (from)
            return day.Day == 1 ? new Built(true, month) : new All([new Built(true, month), new Any([new Built(true, next), Open])]);
        // "Until 31 March" is all of March
        return day.Day == DateTime.DaysInMonth(day.Year, day.Month) ? new Built(false, next) : new Any([new Built(false, month), new All([new Built(false, next), Open])]);
    }

    /// <summary>What a car must have besides, when everything that its type and month tell is settled.</summary>
    /// <param name="codes">What the things are called; what is not in it is not asked for.</param>
    public Need Reduce(IReadOnlyDictionary<long, long[]> car, int month, IReadOnlyDictionary<(NeedKind, long), string> codes, bool without = false) => this switch
    {
        All all when !without => Need.AllOf(all.Parts.Select(p => p.Reduce(car, month, codes))),
        All all => Need.AnyOf(all.Parts.Select(p => p.Reduce(car, month, codes, true))),
        Any any when !without => Need.AnyOf(any.Parts.Select(p => p.Reduce(car, month, codes))),
        Any any => Need.AllOf(any.Parts.Select(p => p.Reduce(car, month, codes, true))),
        Not not => not.Part.Reduce(car, month, codes, !without),
        Fitted fitted => codes.TryGetValue((fitted.Kind, fitted.Id), out string? code) ? new Need.One(fitted.Kind, code, without) : Need.None,
        _ => Evaluate(car, month) == without ? Need.Impossible : Need.None,
    };

    /// <summary>The same rule, quicker to evaluate.</summary>
    internal IstaRule Simplify()
    {
        switch (this)
        {
            case All all:
                return new All(all.Parts.Select(p => p.Simplify()).ToArray());
            case Not not:
                return new Not(not.Part.Simplify());
            case Any any:
            {
                var values = any.Parts.OfType<Has>().GroupBy(h => h.Property).Where(g => g.Count() > 1).Select(IstaRule (g) => new HasAny(g.Key, g.Select(h => h.Value).ToHashSet())).ToList();
                var joined = values.Cast<HasAny>().Select(v => v.Property).ToHashSet();
                return new Any([.. values, .. any.Parts.Where(p => p is not Has h || !joined.Contains(h.Property)).Select(p => p.Simplify())]);
            }
            default:
                return this;
        }
    }

    /// <summary>This rule and everything in it.</summary>
    public IEnumerable<IstaRule> Flatten()
    {
        IEnumerable<IstaRule> below = this switch { All a => a.Parts, Any a => a.Parts, Not n => [n.Part], _ => [] };
        return below.SelectMany(b => b.Flatten()).Prepend(this);
    }

    /// <summary>True, false or (null) not to be told from what is known of the car.</summary>
    /// <param name="month">Month of production as yyyyMM.</param>
    public bool? Evaluate(IReadOnlyDictionary<long, long[]> car, int month)
    {
        switch (this)
        {
            case All all:
            {
                bool? result = true;
                foreach (var part in all.Parts)
                {
                    bool? value = part.Evaluate(car, month);
                    if (value == false)
                        return false;
                    if (value == null)
                        result = null;
                }
                return result;
            }
            case Any any:
            {
                bool? result = false;
                foreach (var part in any.Parts)
                {
                    bool? value = part.Evaluate(car, month);
                    if (value == true)
                        return true;
                    if (value == null)
                        result = null;
                }
                return result;
            }
            case Not not:
                return !not.Part.Evaluate(car, month);
            case Built built:
                return built.From ? month >= built.Month : month < built.Month;
            case Has has:
                // A property with several values (a type key for more than one body, for example) leaves it open
                return !car.TryGetValue(has.Property, out long[]? values) ? null : !values.Contains(has.Value) ? false : values.Length == 1 ? true : null;
            case HasAny has:
                return !car.TryGetValue(has.Property, out long[]? own) ? null : !own.Any(has.Values.Contains) ? false : own.Length == 1 ? true : null;
            default:
                return null;
        }
    }
}
