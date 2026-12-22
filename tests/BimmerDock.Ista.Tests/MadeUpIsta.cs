using System.Buffers.Binary;
using Microsoft.Data.Sqlite;

namespace BimmerDock.Ista.Tests;

/// <summary>A tiny ISTA on disk, with the tables the package reads but with made-up content: no BMW data belongs into the repository.</summary>
public sealed class MadeUpIsta : IDisposable
{
    public const long Chassis = IstaCars.ChassisProperty, Engine = IstaCars.EngineProperty, Steer = IstaCars.SteeringProperty, Sales = 63826443;
    public const long E87 = 11, E84 = 12, F30 = 13, E30 = 14, N52 = 21, N43 = 22, N20 = 23, M20 = 24, Left = 31, Right = 32;
    public const long Xenon = 51, Heater = 52, Ihka = 61, Phone = 71;
    public const long Page = 900, Text = 901, CommonText = 902;

    public static readonly byte[] Film = "not really a film"u8.ToArray();

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "bimmerdock-ista-" + Guid.NewGuid().ToString("N"));

    public string Root => Path.Combine(Folder, "BMW", "ISPI", "TRIC", "ISTA");

    public string FileOf(string database) => Path.Combine(Root, "SQLiteDBs", database + ".sqlite");

    public IstaSource Source => IstaSource.TryOpen(Root)!;

    public MadeUpIsta()
    {
        SQLitePCL.Batteries_V2.Init();
        Directory.CreateDirectory(Path.Combine(Root, "SQLiteDBs"));
        using var index = Create(IstaSource.Index, """
            CREATE TABLE RG_VERSION (SUBSYSTEM TEXT, VERSION TEXT, CREATIONDATE TEXT);
            CREATE TABLE XEP_CHARACTERISTICS (ID INTEGER, PARENTID INTEGER, NAME TEXT, TITLE_ENGB TEXT);
            CREATE TABLE XEP_VEHICLES (TYPEKEYID INTEGER, CHARACTERISTICID INTEGER);
            CREATE TABLE VINRANGES (VINBANDFROM TEXT, VINBANDTO TEXT, TYPSCHLUESSEL TEXT, PRODUCTIONDATEYEAR TEXT, PRODUCTIONDATEMONTH TEXT, GEARBOX_TYPE TEXT, VIN17_4_7 TEXT);
            CREATE TABLE VINRANGES_CKDALL (VINBANDFROM TEXT, VINBANDTO TEXT, TYPSCHLUESSEL TEXT, PACKAGINGDATEYEAR TEXT, PACKAGINGDATEMONTH TEXT, GEARBOX_TYPE TEXT, VIN17_4_7 TEXT);
            CREATE TABLE XEP_SALAPAS (ID INTEGER, NAME TEXT, TITLE_ENGB TEXT);
            CREATE TABLE XEP_ECUCLIQUES (ID INTEGER, CLIQUENKURZBEZEICHNUNG TEXT, TITLE_ENGB TEXT);
            CREATE TABLE XEP_EQUIPMENT (ID INTEGER, NAME TEXT, TITLE_ENGB TEXT);
            CREATE TABLE STD_TYPEKEY_SA_LINK (VEHICLETYPE_ID INTEGER, SALAPA_OID INTEGER, VERB TEXT, VBA_SOP TEXT, VBA_EOP TEXT);
            CREATE TABLE XEP_INFOSEGMENTS (ID INTEGER, CONTENT_ENGB INTEGER, INFORMATIONSFORMAT TEXT);
            CREATE TABLE XEP_REFINFOSEGMENTS (ID INTEGER, LINKID TEXT, BAUSTEINID INTEGER);
            CREATE TABLE XEP_RULES_INCLUDE (ID INTEGER NOT NULL, INCLUDED_VALIDITY INTEGER NOT NULL, RULE BLOB, PRIMARY KEY (ID, INCLUDED_VALIDITY));
            INSERT INTO RG_VERSION VALUES ('DATABASE', '4.10.10', '2020-07-01');
            INSERT INTO XEP_SALAPAS VALUES (51, '522', 'Xenon light'), (52, '536', 'Auxiliary heating'), (54, '999', 'Not in any rule');
            INSERT INTO XEP_ECUCLIQUES VALUES (61, 'ihka', 'Automatic air conditioning');
            INSERT INTO XEP_EQUIPMENT VALUES (71, 'phone a', 'Telephone connection available?');
            INSERT INTO XEP_INFOSEGMENTS VALUES (801, 811, 'PIX-PIX-PNG-1'), (802, 812, 'GRA-MP4-MP4-1'), (803, 813, 'SOMETHING-ELSE');
            INSERT INTO XEP_REFINFOSEGMENTS VALUES (900, 'G1,G5, G6', 801), (900, 'G2', 802), (900, 'G3', 803), (900, 'G4', NULL), (999, 'G1', 801);
            """);
        foreach (var (id, property, name) in new[]
        {
            (E87, Chassis, "E87"), (E84, Chassis, "E84"), (F30, Chassis, "F30"), (E30, Chassis, "E30"), (N52, Engine, "N52"), (N43, Engine, "N43"),
            (N20, Engine, "N20"), (M20, Engine, "M20"), (Left, Steer, "LL"), (Right, Steer, "RL"), (41, Sales, "130I"),
        })
            Run(index, "INSERT INTO XEP_CHARACTERISTICS VALUES ($0, $1, $2, NULL)", id, property, name);
        for (int i = 0; i < Types.Length; i++)
        {
            var (type, chassis, engine, steering, from, to) = Types[i];
            Run(index, "INSERT INTO XEP_CHARACTERISTICS VALUES ($0, 1, $1, NULL)", 100 + i, type);
            foreach (long value in new[] { chassis, engine, steering })
                Run(index, "INSERT INTO XEP_VEHICLES VALUES ($0, $1)", 100 + i, value);
            foreach (int month in new[] { from, to })
                Numbers("VINRANGES", null, null, type, month, null, null);
        }
        Run(index, "INSERT INTO XEP_VEHICLES VALUES (100, 41)");
        Run(index, "INSERT INTO XEP_RULES_INCLUDE VALUES (1, 7, $0), (1, 8, $1), (1, 9, $2), (2, 7, $0), (3, 7, NULL)", Is(Engine, N52), Is(Engine, N43), new byte[] { 1, 2 });
        // The last seven characters; the car with the AA19 in its number is of the type AA12, as with cars for the USA
        Numbers("VINRANGES", "VA10000", "VA10999", "AA11", 200503, "M", "AA11");
        Numbers("VINRANGES", "VA11000", "VA11000", "AA12", 200703, "A", "AA19");
        Numbers("VINRANGES", "VF10000", "VF10999", "AA15", 201301, "A", "AA15");
        Numbers("VINRANGES", "0010000", "0010999", "AA16", 198605, "M", "AA16");
        Numbers("VINRANGES_CKDALL", "VA10000", "VA10999", "AA11", 200504, "M", "AA11");
        Numbers("VINRANGES_CKDALL", "VK10000", "VK10999", "AA13", 200801, "M", "AA13");
        // Later than any other of its type
        Numbers("VINRANGES_CKDALL", "VK20000", "VK20999", "AA16", 199109, "M", "AA16");
        foreach (var (type, option, from) in new[] { (100, Xenon, "2006-03"), (101, Xenon, "2007-03"), (101, Heater, "2007-09"), (101, 54, "2007-03") })
            Run(index, "INSERT INTO STD_TYPEKEY_SA_LINK VALUES ($0, $1, 'O', $2, '2011-06-30 00:00:00')", type, option, from + "-01 00:00:00");

        using var texts = Create(IstaSource.Texts, "CREATE VIRTUAL TABLE xmlvalueprimitive USING fts5 (id, data);");
        Run(texts, "INSERT INTO xmlvalueprimitive VALUES ($0, $1)", $"{Text}", "\uFEFF<PAGE>In English</PAGE>");
        using var common = Create(IstaSource.CommonTexts, "CREATE VIRTUAL TABLE xmlvalueprimitive USING fts5 (id, data);");
        Run(common, "INSERT INTO xmlvalueprimitive VALUES ($0, $1)", $"{CommonText}", "<PAGE>For all</PAGE>");
        using var streams = Create(IstaSource.Pictures, "CREATE TABLE streamdataprimitive (id INTEGER PRIMARY KEY, stream BLOB);");
        Run(streams, "INSERT INTO streamdataprimitive VALUES (812, $0)", Film);

        void Numbers(string table, string? first, string? last, string type, int month, string? gearbox, string? vin) =>
            Run(index, $"INSERT INTO {table} VALUES ($0, $1, $2, $3, $4, $5, $6)", first, last, type, $"{month / 100}", $"{month % 100:00}", gearbox, vin);
    }

    /// <summary>Every kind of car here is a type of its own.</summary>
    public static readonly (string Type, long Chassis, long Engine, long Steering, int From, int To)[] Types =
    [
        ("AA11", E87, N52, Left, 200409, 200702),
        ("AA12", E87, N43, Left, 200703, 201106),
        ("AA13", E87, N43, Right, 200703, 201106),
        ("AA14", E84, N20, Left, 200910, 201506),
        ("AA15", F30, N20, Left, 201201, 201801),
        ("AA16", E30, M20, Left, 198509, 199104),
    ];

    public void Dispose() => Directory.Delete(Folder, recursive: true);

    // ---- Rules ---------------------------------------------------------------------------------------------------

    public static byte[] Is(long property, long value) => [0x11, .. Number(property), .. Number(value)];

    public static byte[] Built(bool from, int month) => [4, (byte)(from ? 3 : 5), .. Number(month)];

    public static byte[] BuiltOn(bool from, DateTime day) => [0x13, (byte)(from ? 3 : 5), .. Number(day.Ticks)];

    public static byte[] All(params byte[][] parts) => [1, .. Number(parts.Length)[..4], .. parts.SelectMany(p => p)];

    public static byte[] Any(params byte[][] parts) => [2, .. Number(parts.Length)[..4], .. parts.SelectMany(p => p)];

    public static byte[] Not(byte[] part) => [3, .. part];

    public static byte[] Option(long id) => [0x0E, .. Number(id)];

    public static byte[] Unit(long id) => [0x0C, .. Number(id)];

    public static byte[] Other(long id) => [0x0D, .. Number(id)];

    static byte[] Number(long value)
    {
        byte[] data = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(data, value);
        return data;
    }

    // ---- The databases -------------------------------------------------------------------------------------------

    SqliteConnection Create(string name, string schema)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = FileOf(name), Pooling = false }.ToString());
        connection.Open();
        Run(connection, schema);
        return connection;
    }

    static void Run(SqliteConnection connection, string sql, params object?[] values)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        for (int i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue($"${i}", values[i] ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
