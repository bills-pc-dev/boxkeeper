using PKHeX.Core;
using Vault.Core;

namespace Vault.Tests;

/// <summary>GBA cartridge saves in the shapes Pocket, EverDrive, MiSTer and emulators leave them.</summary>
public class CartTests
{
    private static byte[] FireRedFlash() => TestSaves.FireRed([TestSaves.Mon(4, 1059, [10, 45, 52], nick: "BLAZE")], [TestSaves.Mon(25, 135, [84])]);

    private static OpenedSave OpenAs(byte[] bytes, string name)
    {
        var path = Path.Combine(TestSaves.TempDir(), name);
        File.WriteAllBytes(path, bytes);
        return SaveOpener.Open(path);
    }

    private static void AssertFireRed(OpenedSave s)
    {
        Assert.Equal("BEN", s.Trainer);
        Assert.Equal((ushort)Species.Charmander, Assert.Single(s.Party).Species);
        Assert.Equal((ushort)Species.Pikachu, s.Boxes[0].Slots[0]!.Species);
    }

    [Theory]
    [InlineData("Pokemon - FireRed Version (USA).sav")]   // Analogue Pocket openFPGA, EverDrive GBA X5
    [InlineData("Pokemon - FireRed Version (USA).srm")]   // RetroArch
    public void RawCartSave(string name)
    {
        var s = OpenAs(FireRedFlash(), name);
        Assert.Equal("fr", s.Game);
        AssertFireRed(s);
        Assert.Equal(CartShape.Raw, s.Cart!.Shape);
    }

    [Fact]
    public void RtcTrailerIsKeptAndIgnored()
    {
        var rtc = Enumerable.Range(1, 16).Select(i => (byte)i).ToArray();
        var s = OpenAs([.. FireRedFlash(), .. rtc], "emerald-mister.sav");
        AssertFireRed(s);
        Assert.Equal(CartShape.Rtc, s.Cart!.Shape);
        Assert.Equal(rtc, s.Cart.Trailer);
        Assert.Equal(0x20010, s.Cart.Rebuild(s.Cart.Flash).Length);
    }

    [Fact]
    public void PaddedTo256KbReadsTheFirst128()
    {
        var padded = new byte[0x40000];
        Array.Fill(padded, (byte)0xFF);
        FireRedFlash().CopyTo(padded, 0);
        var s = OpenAs(padded, "fr.sav");
        AssertFireRed(s);
        Assert.Equal(CartShape.Padded, s.Cart!.Shape);
        Assert.Equal(padded, s.Cart.Rebuild(s.Cart.Flash));
    }

    [Fact]
    public void HalfSizeSaveKeepsSlotOne()
    {
        var s = OpenAs(FireRedFlash()[..0x10000], "fr.sav");
        AssertFireRed(s);
        Assert.Equal(CartShape.Half, s.Cart!.Shape);
        Assert.Contains(s.Notes, n => n.Contains("64 KB", StringComparison.Ordinal));
        Assert.Equal(0x10000, s.Cart.Rebuild(s.Cart.Flash).Length);
    }

    [Fact]
    public void BlankSaveSaysSo()
    {
        var blank = new byte[0x20000];
        Array.Fill(blank, (byte)0xFF);
        var e = Assert.Throws<InvalidDataException>(() => OpenAs(blank, "new cart.sav"));
        Assert.Contains("blank", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PortSaveWithTrailerStillOpens()
    {
        var s = OpenAs([.. FireRedFlash(), .. new byte[64]], "firered3ds.sav");
        Assert.Equal(GameId.FireRed3ds, s.Game);
        AssertFireRed(s);
    }
}
