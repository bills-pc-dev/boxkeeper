using System.Xml.Linq;

namespace Vault.Handheld;

/// <summary>
/// Keeps Boxkeeper's entry in the Ports menu tidy on Knulli/Batocera: the launcher named Boxkeeper.sh (replacing the
/// old "Pokemon Vault.sh"), and artwork plus a description in roms/ports/gamelist.xml. Runs at each start, changes
/// only what is missing, and never touches saves. The menu shows it after "Update gamelists" or a restart.
/// </summary>
internal static class PortsEntry
{
    private const string Launcher = "Boxkeeper.sh", OldLauncher = "Pokemon Vault.sh";

    public static string Run(string programDir)
    {
        var ports = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(programDir));
        if (ports == null || !Directory.Exists(ports) || Path.GetFileName(ports) != "ports")
            return "not in a ports folder";
        var log = new List<string>();
        try
        {
            var shipped = Path.Combine(programDir, Launcher);
            var launcher = Path.Combine(ports, Launcher);
            if (File.Exists(shipped) && !SameFile(shipped, launcher))
            {
                // A new file swapped in by name, never written over in place: the launcher that started us is still
                // being read by bash, which would carry on reading from the new contents when Boxkeeper quits.
                var tmp = launcher + ".new";
                File.Copy(shipped, tmp, true);
                File.Move(tmp, launcher, true);
                try { File.SetUnixFileMode(launcher, (UnixFileMode)0b111_101_101); } catch (Exception) { }   // FAT cards ignore this
                log.Add("launcher");
            }
            // The old launcher keeps running until Boxkeeper quits (Linux keeps an open file), so it is safe to remove.
            var old = Path.Combine(ports, OldLauncher);
            if (File.Exists(launcher) && File.Exists(old))
            {
                File.Delete(old);
                log.Add("old launcher removed");
            }
            var images = Path.Combine(ports, "images");
            Directory.CreateDirectory(images);
            // Also under the names EmulationStation finds on its own (<launcher>-image/-thumb/-marquee.png), so the art
            // shows even when the menu rewrites gamelist.xml from memory and drops our entry's image.
            foreach (var (f, name) in new[]
            {
                ("boxkeeper-art.png", "boxkeeper-art.png"), ("boxkeeper-marquee.png", "boxkeeper-marquee.png"),
                ("boxkeeper-art.png", "Boxkeeper-image.png"), ("boxkeeper-art.png", "Boxkeeper-thumb.png"),
                ("boxkeeper-marquee.png", "Boxkeeper-marquee.png"),
            })
            {
                var src = Path.Combine(programDir, "assets", "ports", f);
                var dst = Path.Combine(images, name);
                if (File.Exists(src) && !SameFile(src, dst))
                {
                    File.Copy(src, dst, true);
                    log.Add(name);
                }
            }
            if (Gamelist(Path.Combine(ports, "gamelist.xml")))
                log.Add("gamelist");
        }
        catch (Exception e)
        {
            log.Add("error: " + e.Message);
        }
        return log.Count == 0 ? "up to date" : string.Join(", ", log);
    }

    /// <summary>Adds or fills in Boxkeeper's game entry and drops the old one; true when the file changed.</summary>
    internal static bool Gamelist(string path)
    {
        XDocument doc;
        try { doc = File.Exists(path) ? XDocument.Load(path) : new XDocument(new XElement("gameList")); }
        catch (Exception) { return false; }   // a gamelist we can't read is left alone
        var root = doc.Root ?? new XElement("gameList");
        if (doc.Root == null)
            doc.Add(root);
        static string Norm(string? p) => (p ?? "").Trim().Replace("./", "");
        bool changed = false;
        foreach (var g in root.Elements("game").Where(g => Norm((string?)g.Element("path")) == OldLauncher).ToList())
        {
            g.Remove();
            changed = true;
        }
        var game = root.Elements("game").FirstOrDefault(g => Norm((string?)g.Element("path")) == Launcher);
        if (game == null)
        {
            game = new XElement("game", new XElement("path", "./" + Launcher));
            root.Add(game);
            changed = true;
        }
        void Want(string name, string value, bool replace)
        {
            var e = game.Element(name);
            if (e == null) { game.Add(new XElement(name, value)); changed = true; }
            else if (replace && e.Value != value) { e.Value = value; changed = true; }
        }
        Want("name", "Boxkeeper", true);
        Want("desc", "Your Pokémon from every game in one box: copy them between saves, edit them, and keep a backup of every save. Works with GBA and DS games and many Gen 3 ROM hacks.", false);
        Want("image", "./images/boxkeeper-art.png", true);
        Want("thumbnail", "./images/boxkeeper-art.png", false);
        Want("marquee", "./images/boxkeeper-marquee.png", true);
        Want("developer", "Boxkeeper", false);
        Want("genre", "Utility", false);
        if (!changed)
            return false;
        if (File.Exists(path) && !File.Exists(path + ".boxkeeper-backup"))
            File.Copy(path, path + ".boxkeeper-backup");
        var tmp = path + ".tmp";
        using (var w = System.Xml.XmlWriter.Create(tmp, new System.Xml.XmlWriterSettings { Indent = true, Encoding = new System.Text.UTF8Encoding(false) }))
            doc.Save(w);
        File.Move(tmp, path, true);
        return true;
    }

    private static bool SameFile(string a, string b)
    {
        if (!File.Exists(b))
            return false;
        var fa = new FileInfo(a); var fb = new FileInfo(b);
        return fa.Length == fb.Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }
}
