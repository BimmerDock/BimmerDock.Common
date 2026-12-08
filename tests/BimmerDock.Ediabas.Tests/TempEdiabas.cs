using System.Text;

namespace BimmerDock.Ediabas.Tests;

/// <summary>The library keeps its folders in static properties: these tests must not run side by side.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class StaticState
{
    public const string Name = "Static state";
}

/// <summary>A throw-away EDIABAS\BIN with the lines the apps change, in the spelling of a real install.</summary>
public sealed class TempEdiabas : IDisposable
{
    public const string EdiabasIni =
        "; EDIABAS.INI\r\n" +
        "[Configuration]\r\n" +
        "LoadWin64        = 0\r\n" +
        "; Interface      = STD:OBD\r\n" +
        "Interface        = NUL\r\n" +
        "\r\n" +
        "[XEthernet]\r\n" +
        "RemoteHost = Autodetect\r\n" +
        "; RemoteHost       = 169.254.1.1\r\n" +
        "ControlPort  = 6811\r\n" +
        "DiagnosticPort = 6801\r\n";

    public const string RplusIni =
        "[ICOM]\r\n" +
        "REMOTEHOST = 0.0.0.0\r\n" +
        "\r\n" +
        "[ICOM_P]\r\n" +
        "REMOTEHOST = 0.0.0.0\r\n" +
        "Port                   = 6801\r\n";

    public const string ObdIni = "[OBD]\r\nPort=Com1\r\nHardware=USB\r\n";

    public TempEdiabas()
    {
        Root = Path.Combine(Path.GetTempPath(), "BimmerDock.Ediabas.Tests", Guid.NewGuid().ToString("N"));
        Bin = Path.Combine(Root, "EDIABAS", "BIN");
        Backups = Path.Combine(Root, "Backups");
        Directory.CreateDirectory(Bin);
        File.WriteAllBytes(Path.Combine(Bin, "EDIABAS.INI"), Encoding.Latin1.GetBytes(EdiabasIni));
        File.WriteAllBytes(Path.Combine(Bin, "Rplus.ini"), Encoding.Latin1.GetBytes(RplusIni));
        File.WriteAllBytes(Path.Combine(Bin, "obd.ini"), Encoding.Latin1.GetBytes(ObdIni));
        EdiabasEnvironment.UseFolder(Bin);
        IniFile.BackupDirectory = Backups;
    }

    public string Root { get; }

    public string Bin { get; }

    public string Backups { get; }

    public string Text(string file) => Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(Bin, file)));

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
