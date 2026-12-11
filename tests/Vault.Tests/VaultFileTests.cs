using Vault.Core;
using Xunit;

namespace Vault.Tests;

public class VaultFileTests
{
    [Fact]
    public void AVaultFileCarriesPokemonAndRemovalsBetweenDevices()
    {
        var dir = TestSaves.TempDir();
        var save = Path.Combine(dir, "fr.sav");
        File.WriteAllBytes(save, TestSaves.FireRed([], [TestSaves.Mon(25, 135, [84, 45], pid: 0xCAFEBABE), TestSaves.Mon(1, 136, [33], pid: 0x12345678)]));
        var mons = SaveOpener.Open(save).Boxes[0].Slots;
        var mac = VaultStore.Open(Path.Combine(dir, "mac"));
        var phone = VaultStore.Open(Path.Combine(dir, "phone"));
        var file = Path.Combine(dir, "icloud", VaultFile.Name);

        mac.Add(mons[0]!);
        VaultFile.SyncFile(mac, file);                       // Mac writes its Pikachu into the file
        phone.Add(mons[1]!);
        VaultFile.SyncFile(phone, file);                     // phone gets Pikachu, adds its Bulbasaur
        Assert.Equal(2, phone.Occupied().Count());
        VaultFile.SyncFile(mac, file);
        Assert.Equal(2, mac.Occupied().Count());

        // Taken out on the phone: gone from the Mac too, and not copied back.
        var (b, s, _) = phone.Occupied().First(x => phone.Get(x.Uid).Species == 25);
        Thread.Sleep(20);
        phone.Remove(b, s);
        VaultFile.SyncFile(phone, file);
        VaultFile.SyncFile(mac, file);
        Assert.Equal([1], mac.Occupied().Select(x => (int)mac.Get(x.Uid).Species));
        Assert.Null(VaultFile.SyncFile(mac, file));          // in step: nothing to change, file not rewritten
    }
}
