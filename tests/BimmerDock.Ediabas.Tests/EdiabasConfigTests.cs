namespace BimmerDock.Ediabas.Tests;

[Collection(StaticState.Name)]
public class EdiabasConfigTests
{
    [Theory]
    [InlineData("RPLUS:ICOM_P", InterfaceKind.Icom)]
    [InlineData(" enet ", InterfaceKind.Enet)]
    [InlineData("STD:OBD", InterfaceKind.KDcan)]
    [InlineData("NUL", InterfaceKind.Offline)]
    [InlineData("REMOTE:OBD_ab625", InterfaceKind.Other)]
    [InlineData(null, InterfaceKind.Other)]
    public void Classifies_the_interface(string? value, InterfaceKind expected) =>
        Assert.Equal(expected, EdiabasConfig.Classify(value));

    [Fact]
    public void Icom_needs_the_64_bit_ediabas()
    {
        using var ediabas = new TempEdiabas();
        EdiabasConfig.SetInterface(InterfaceKind.Icom);
        Assert.Equal("RPLUS:ICOM_P", EdiabasConfig.ReadInterface());
        Assert.Equal("1", EdiabasConfig.ReadLoadWin64());
        Assert.True(EdiabasConfig.IsIcomActive());

        EdiabasConfig.SetInterface(InterfaceKind.KDcan);
        Assert.Equal("0", EdiabasConfig.ReadLoadWin64());
    }

    [Theory]
    [InlineData(InterfaceKind.Icom)]
    [InlineData(InterfaceKind.Enet)]
    public void Offline_goes_back_to_the_32_bit_default(InterfaceKind from)
    {
        using var ediabas = new TempEdiabas();
        EdiabasConfig.SetInterface(from);
        Assert.Equal("1", EdiabasConfig.ReadLoadWin64());

        EdiabasConfig.SetInterface(InterfaceKind.Offline);
        Assert.Equal("NUL", EdiabasConfig.ReadInterface());
        Assert.Equal("0", EdiabasConfig.ReadLoadWin64());
        // Back to exactly the original file
        Assert.Equal(TempEdiabas.EdiabasIni, ediabas.Text("EDIABAS.INI"));
    }

    [Fact]
    public void Icom_address_goes_to_rplus_ini()
    {
        using var ediabas = new TempEdiabas();
        Assert.Equal("0.0.0.0", EdiabasConfig.ReadIcomHost());
        EdiabasConfig.SetIcomHost("169.254.5.120");
        Assert.Equal("169.254.5.120", EdiabasConfig.ReadIcomHost());
        // Only [ICOM_P]: the [ICOM] section of the old ICOM is left alone
        Assert.Contains("[ICOM]\r\nREMOTEHOST = 0.0.0.0", ediabas.Text("Rplus.ini"));
    }

    [Fact]
    public void Enet_variant_follows_the_ports()
    {
        using var ediabas = new TempEdiabas();
        Assert.Equal(EnetVariant.Cable, EdiabasConfig.ReadEnetVariant(out _, out _));
        EdiabasConfig.SetEnetVariant(EnetVariant.Icom);
        Assert.Equal(EnetVariant.Icom, EdiabasConfig.ReadEnetVariant(out var control, out var diagnostic));
        Assert.Equal(("50161", "50160"), (control, diagnostic));
    }

    [Theory]
    [InlineData("com3", "Com3")]
    [InlineData("COM 12", "Com12")]
    [InlineData("4", "Com4")]
    [InlineData("com0", null)]
    [InlineData("lpt1", null)]
    public void Normalizes_com_ports(string input, string? expected) =>
        Assert.Equal(expected, EdiabasConfig.NormalizeComPort(input));

    [Theory]
    [InlineData("169.254.5.120", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("169.254.5", false)]
    [InlineData("Autodetect", false)]
    [InlineData(null, false)]
    public void Checks_ipv4_addresses(string? value, bool expected) =>
        Assert.Equal(expected, EdiabasConfig.IsIPv4(value));
}
