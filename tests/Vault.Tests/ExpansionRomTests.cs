using Vault.Core;

namespace Vault.Tests;

public class ExpansionRomTests
{
    // Lazarus's SetBagItemsPointers and its neighbours (ROM 0x15c540-0x15c600): code only, no game data.
    private const string LazarusCode =
        "0ad02868a300c0183100023012f00cfb2b790134a342f4d80835bd42edd1f0bc01bc0047d8b00002f0b50c4d2f00060028372b790024002b0ad02868a300c0183100023012f0f0fa2b7901349c42f4d30835af42edd1f0bc01bc0047d8b00002ac21114b1a68c900104b5118196032211971c521c90051181e20196224215854d421c9005118996014211973de21c900511819614621197505498c4662449a612e221a777047c04664360003d8b000020808000002000800d6211204142300b5";

    [Fact]
    public void LazarusPocketsAreReadFromItsSetupCode()
    {
        var rom = new byte[0x200000];
        Convert.FromHexString(LazarusCode).CopyTo(rom, 0x15c540);
        var p = ExpansionRom.Pockets(rom);
        Assert.NotNull(p);
        Assert.Equal([(0x560, 50), (0x628, 30), (0x6A0, 20), (0x6F0, 70), (0x808, 46)], p);
    }
}
