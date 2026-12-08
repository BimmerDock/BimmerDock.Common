using System.Text;

namespace BimmerDock.Ediabas.Tests;

[Collection(StaticState.Name)]
public class IniFileTests
{
    [Fact]
    public void Reads_values_and_skips_comments()
    {
        using var ediabas = new TempEdiabas();
        var ini = Path.Combine(ediabas.Bin, "EDIABAS.INI");
        Assert.Equal("NUL", IniFile.Read(ini, "Configuration", "Interface"));
        Assert.Equal("Autodetect", IniFile.Read(ini, "XEthernet", "RemoteHost"));
        Assert.Equal("0", IniFile.Read(ini, "configuration", "loadwin64"));
        Assert.Null(IniFile.Read(ini, "Configuration", "Missing"));
        Assert.Null(IniFile.Read(ini, "Missing", "Interface"));
        Assert.Null(IniFile.Read(Path.Combine(ediabas.Bin, "none.ini"), "A", "B"));
    }

    [Fact]
    public void Changes_only_the_value_and_keeps_the_spacing()
    {
        using var ediabas = new TempEdiabas();
        var ini = Path.Combine(ediabas.Bin, "EDIABAS.INI");
        IniFile.Write(ini, "Configuration", "Interface", "RPLUS:ICOM_P");
        Assert.Equal(TempEdiabas.EdiabasIni.Replace("Interface        = NUL", "Interface        = RPLUS:ICOM_P"), ediabas.Text("EDIABAS.INI"));
    }

    [Fact]
    public void Keeps_every_other_byte()
    {
        using var ediabas = new TempEdiabas();
        var ini = Path.Combine(ediabas.Bin, "odd.ini");
        // Latin1 accents, a tab, a comment after the value and Unix line endings
        var text = "[Ä]\n\tKey =  old ; comment é\nOther=x\n";
        File.WriteAllBytes(ini, Encoding.Latin1.GetBytes(text));
        IniFile.Write(ini, "Ä", "Key", "new");
        Assert.Equal("[Ä]\n\tKey =  new ; comment é\nOther=x\n", Encoding.Latin1.GetString(File.ReadAllBytes(ini)));
        IniFile.Write(ini, "Ä", "Key", "");
        Assert.Equal("[Ä]\n\tKey = ; comment é\nOther=x\n", Encoding.Latin1.GetString(File.ReadAllBytes(ini)));
    }

    [Fact]
    public void A_missing_line_is_never_added()
    {
        using var ediabas = new TempEdiabas();
        var ini = Path.Combine(ediabas.Bin, "EDIABAS.INI");
        var ex = Assert.Throws<IniKeyMissingException>(() => IniFile.Write(ini, "Configuration", "Missing", "1"));
        Assert.Equal(("Configuration", "Missing"), (ex.Section, ex.Key));
        Assert.Equal(TempEdiabas.EdiabasIni, ediabas.Text("EDIABAS.INI"));
    }

    [Fact]
    public void Saves_the_original_before_writing()
    {
        using var ediabas = new TempEdiabas();
        var ini = Path.Combine(ediabas.Bin, "EDIABAS.INI");
        IniFile.Write(ini, "Configuration", "Interface", "ENET");
        IniFile.Write(ini, "Configuration", "LoadWin64", "1");
        var backup = Assert.Single(Directory.GetFiles(ediabas.Backups, "EDIABAS_*.INI"));
        Assert.Equal(TempEdiabas.EdiabasIni, Encoding.Latin1.GetString(File.ReadAllBytes(backup)));
    }

    [Fact]
    public async Task Waits_for_another_program_holding_the_file()
    {
        using var ediabas = new TempEdiabas();
        var ini = Path.Combine(ediabas.Bin, "EDIABAS.INI");
        var held = new FileStream(ini, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var release = Task.Delay(300).ContinueWith(_ => held.Dispose());
        IniFile.Write(ini, "Configuration", "Interface", "ENET");
        await release;
        Assert.Equal("ENET", IniFile.Read(ini, "Configuration", "Interface"));
    }

    [Fact]
    public void Two_writers_do_not_lose_each_other()
    {
        using var ediabas = new TempEdiabas();
        var ini = Path.Combine(ediabas.Bin, "EDIABAS.INI");
        Parallel.For(0, 20, i => IniFile.Write(ini, i % 2 == 0 ? "Configuration" : "XEthernet",
            i % 2 == 0 ? "Interface" : "RemoteHost", i % 2 == 0 ? "ENET" : "169.254.5.120"));
        Assert.Equal("ENET", IniFile.Read(ini, "Configuration", "Interface"));
        Assert.Equal("169.254.5.120", IniFile.Read(ini, "XEthernet", "RemoteHost"));
        Assert.Equal("6811", IniFile.Read(ini, "XEthernet", "ControlPort"));
    }
}
