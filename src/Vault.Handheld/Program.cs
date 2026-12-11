using System.Runtime.InteropServices;
using SkiaSharp;
using Vault.Core;

namespace Vault.Handheld;

/// <summary>
/// Boxkeeper [--saves DIR]... [--roms DIR]... [--vault DIR] [--screenshot OUT.png --keys a,down,...]
/// On Knulli it finds saves in /userdata/saves and PokeDaisy's folder, ROMs in /userdata/roms/gba, and keeps the vault
/// in /userdata/Boxkeeper. --screenshot draws without a screen (for checking layouts), pressing --keys first.
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        try
        {
            return Start(args);
        }
        catch (Exception e)
        {
            // Knulli shows nothing when a port fails: leave the reason next to the program.
            try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "log.txt"), $"{DateTime.Now:u} {e}\n"); } catch (Exception) { }
            Console.Error.WriteLine(e);
            return 1;
        }
    }

    private static int Start(string[] args)
    {
        var saves = Opts(args, "saves");
        var roms = Opts(args, "roms");
        if (saves.Count == 0)
            saves.AddRange(SaveFinder.KnulliSaveDirs);
        if (roms.Count == 0)
            roms.AddRange(SaveFinder.KnulliRomDirs);
        var vaultDir = Opt(args, "vault") ?? (Directory.Exists("/userdata") ? VaultStore.Renamed("/userdata/PokemonVault", "/userdata/Boxkeeper") : VaultStore.DefaultRoot);
        var assets = Path.Combine(AppContext.BaseDirectory, "assets");
        var vaultStore = VaultStore.Open(vaultDir);
        VaultHealth.AutoArchive(vaultStore);   // the day's whole-vault backup (kept in the vault's backups folder)
        // Pokémon files from friends (.pk3/.pk4/.pk5/.bkmon) copied into the vault's Inbox folder go into the vault.
        MonFile.ImportFolder(vaultStore, Path.Combine(vaultDir, "Inbox"));
        // One vault on every device: "Boxkeeper Vault.bkvault" copied into this folder (from iCloud Drive, a Mac or a
        // phone) is merged in, and written back with this handheld's Pokémon when Boxkeeper closes.
        var vaultFile = Path.Combine(vaultDir, VaultFile.Name);
        try { VaultFile.SyncFile(vaultStore, vaultFile); } catch (Exception) { }
        var app = new HandheldApp(assets, vaultStore, () => SaveFinder.Find(saves, roms));

        // --ports-entry DIR: set up the Ports-menu entry as if the program were in DIR (for testing).
        if (Opt(args, "ports-entry") is { } pe)
        {
            Console.WriteLine(PortsEntry.Run(pe));
            return 0;
        }
        // --update-check: what the Start > Update item would find, without downloading.
        if (args.Contains("--update-check"))
        {
            try { var r = Updater.Latest(); Console.WriteLine($"latest {r.Tag} build {r.Build}, installed {Updater.Installed}, current {Updater.IsCurrent(r)}, zip {r.ZipUrl}");
                  if (args.Contains("--stage")) { Updater.Stage(r); Console.WriteLine("staged"); } }
            catch (Exception e) { Console.WriteLine(e.Message); }
            return 0;
        }
        // --bag SAVE --rom ROM: print what the bag editor finds (checking a hack's bag without changing anything).
        if (Opt(args, "bag") is { } bagSave)
        {
            var table = Opt(args, "rom") is { } romPath ? RomTable.FromRom(romPath) : null;
            Console.WriteLine($"rom pockets: {(table?.BagPockets == null ? "none" : string.Join(", ", table.BagPockets.Select(p => $"0x{p.Ram:X8} x{p.Capacity}")))}");
            if (table?.SaveBlockBag is { } sbb)
                Console.WriteLine($"saveblock pockets: {string.Join(", ", sbb.Select(p => $"sb1+0x{p.Sb1Offset:X} x{p.Capacity}"))}; rom items {table.RomItems.Count}");
            // --test: on a copy in the temp folder, add one to the first stack, write it, and read it back.
            if (args.Contains("--test"))
            {
                var dir = Directory.CreateTempSubdirectory("vault-bag-test").FullName;
                var copy = Path.Combine(dir, Path.GetFileName(bagSave));
                File.Copy(bagSave, copy);
                bagSave = copy;
                var before = SaveSession.Open(copy, null, table);
                var bag = Bag.Read(before);
                var first = bag.First(p => p.Slots.Count > 0 && p.Type != PKHeX.Core.InventoryType.KeyItems);
                first.Slots[0] = first.Slots[0] with { Count = first.Slots[0].Count % 999 + 1 };
                Console.WriteLine($"test: {first.Name} {first.Slots[0].Name} -> x{first.Slots[0].Count} in {copy}");
                Console.WriteLine("test: " + Bag.Commit(before, bag, new BackupStore(dir)));
            }
            var session = SaveSession.Open(bagSave, null, table);
            Console.WriteLine($"save: {session.View.GameName}");
            if (!Bag.Supported(session, out var why))
            {
                Console.WriteLine("not supported: " + why);
                return 2;
            }
            foreach (var p in Bag.Read(session))
                Console.WriteLine($"{p.Name} ({p.Slots.Count}/{p.Capacity}): " + string.Join(", ", p.Slots.Take(12).Select(x => $"{x.Name} x{x.Count}")));
            return 0;
        }
        if (Opt(args, "screenshot") is { } shot)
        {
            // --screen 640x480: lay out for that screen's shape, as on another handheld.
            if (Opt(args, "screen") is { } scr && scr.Split('x') is [var sw0, var sh0])
                app.Fit(float.Parse(sw0) / float.Parse(sh0));
            app.Scan();
            foreach (var k in (Opt(args, "keys") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                app.Press(Enum.Parse<Btn>(k, ignoreCase: true));
            // Drawn at the screen's pixels, as on the device (720x480 unless --screen says otherwise).
            var (px, py) = Opt(args, "screen") is { } sc && sc.Split('x') is [var a0, var b0] ? (int.Parse(a0), int.Parse(b0)) : (720, 480);
            if (px < HandheldApp.W || py < HandheldApp.H)
                (px, py) = (HandheldApp.W, HandheldApp.H);
            using var bmp = new SKBitmap(px, py);
            using (var c = new SKCanvas(bmp))
            {
                c.Scale((float)px / HandheldApp.W, (float)py / HandheldApp.H);
                app.Draw(c);
            }
            using var f = File.Create(shot);
            bmp.Encode(f, SKEncodedImageFormat.Png, 100);
            Console.WriteLine($"wrote {shot}");
            return 0;
        }
        if (Directory.Exists("/userdata"))
            Console.WriteLine("ports entry: " + PortsEntry.Run(AppContext.BaseDirectory));
        return Run(app);
    }

    private static int Run(HandheldApp app)
    {
        if (Sdl.SDL_Init(Sdl.InitVideo | Sdl.InitJoystick | Sdl.InitGameController) != 0)
        {
            Console.Error.WriteLine("SDL: " + Sdl.Error);
            return 1;
        }
        var db = Path.Combine(AppContext.BaseDirectory, "gamecontrollerdb.txt");
        if (File.Exists(db))
            Sdl.SDL_GameControllerAddMappingsFromRW(Sdl.SDL_RWFromFile(db, "rb"), 1);
        var window = Sdl.SDL_CreateWindow("Boxkeeper", 0, 0, HandheldApp.W, HandheldApp.H, Sdl.WindowFullscreenDesktop | Sdl.WindowShown);
        if (window == IntPtr.Zero)
            window = Sdl.SDL_CreateWindow("Boxkeeper", 0, 0, HandheldApp.W, HandheldApp.H, Sdl.WindowShown);
        var renderer = Sdl.SDL_CreateRenderer(window, -1, Sdl.RendererAccelerated);
        if (renderer == IntPtr.Zero)
            renderer = Sdl.SDL_CreateRenderer(window, -1, Sdl.RendererSoftware);
        if (renderer == IntPtr.Zero)
        {
            Console.Error.WriteLine("SDL renderer: " + Sdl.Error);
            return 1;
        }
        Sdl.SDL_ShowCursor(0);
        // Fit the canvas to the screen's shape (4:3, 3:2, 16:9…) so nothing is letterboxed or stretched.
        Sdl.SDL_GetWindowSize(window, out int sw, out int sh);
        if (sw > 0 && sh > 0)
            app.Fit((float)sw / sh);
        IntPtr texture = IntPtr.Zero;
        SKBitmap? bmp = null;
        void Canvas()
        {
            if (texture != IntPtr.Zero)
                Sdl.SDL_DestroyTexture(texture);
            bmp?.Dispose();
            // Drawn at the screen's own pixels (Large / Extra large scale the drawing, not a blurry upscale).
            int pw = sw >= HandheldApp.W && sh >= HandheldApp.H ? sw : HandheldApp.W;
            int ph = sw >= HandheldApp.W && sh >= HandheldApp.H ? sh : HandheldApp.H;
            Sdl.SDL_RenderSetLogicalSize(renderer, pw, ph);
            texture = Sdl.SDL_CreateTexture(renderer, Sdl.PixelFormatArgb8888, Sdl.TextureAccessStreaming, pw, ph);
            bmp = new SKBitmap(new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul));
        }
        Canvas();
        OpenPads();

        void Present()
        {
            if (app.CanvasChanged)
            {
                app.CanvasChanged = false;
                Canvas();
            }
            using (var c = new SKCanvas(bmp!))
            {
                c.Scale((float)bmp!.Width / HandheldApp.W, (float)bmp.Height / HandheldApp.H);
                app.Draw(c);
            }
            Sdl.SDL_UpdateTexture(texture, IntPtr.Zero, bmp!.GetPixels(), bmp.RowBytes);
            Sdl.SDL_RenderClear(renderer);
            Sdl.SDL_RenderCopy(renderer, texture, IntPtr.Zero, IntPtr.Zero);
            Sdl.SDL_RenderPresent(renderer);
        }

        Present();          // "Looking for saves…"
        app.Scan();
        Present();
        var ev = new byte[64];
        bool select = false;
        // Knulli also turns the pad into keyboard keys, so each press can arrive twice (and the keys mean other things
        // here). With a gamepad open, keys are ignored; a button repeating within 120 ms counts once.
        bool logInput = Environment.GetEnvironmentVariable("VAULT_INPUT_LOG") == "1";
        Btn? last = null;
        long lastAt = 0;
        // While Boxkeeper runs here, a file in the vault says so (refreshed each minute), so the Mac doesn't sync into
        // a vault this copy has open and would write over.
        var inUse = Path.Combine(app.VaultRoot, VaultSync.InUseFile);
        long beat = 0;
        while (!app.QuitRequested)
        {
            if (Environment.TickCount64 - beat > 60_000)
            {
                try { File.WriteAllText(inUse, DateTime.UtcNow.ToString("O")); } catch (Exception) { }
                beat = Environment.TickCount64;
            }
            if (Sdl.SDL_WaitEventTimeout(ev, 500) == 0)
                continue;
            uint type = BitConverter.ToUInt32(ev, 0);
            Btn? b = null;
            switch (type)
            {
                case Sdl.Quit:
                    return Done();
                case Sdl.ControllerDeviceAdded:
                    OpenPads();
                    break;
                case Sdl.ControllerButtonDown when BitConverter.ToInt32(ev, 8) != PadWhich:
                    break;
                case Sdl.ControllerButtonDown:
                    b = ev[12] switch
                    {
                        // SDL names buttons by position (Xbox layout); the Anbernic's labels are Nintendo's.
                        1 => Btn.A, 0 => Btn.B, 3 => Btn.X, 2 => Btn.Y, 4 => Btn.Select, 6 => Btn.Start,
                        9 => Btn.L, 10 => Btn.R, 11 => Btn.Up, 12 => Btn.Down, 13 => Btn.Left, 14 => Btn.Right, _ => null,
                    };
                    break;
                case Sdl.KeyDown when Pad != IntPtr.Zero || ev[13] != 0:
                    break;
                case Sdl.KeyDown:
                    b = BitConverter.ToInt32(ev, 20) switch
                    {
                        0x40000052 => Btn.Up, 0x40000051 => Btn.Down, 0x40000050 => Btn.Left, 0x4000004F => Btn.Right,
                        13 or (int)'z' => Btn.A, 27 or 8 or (int)'x' => Btn.B, (int)'s' => Btn.X, (int)'a' => Btn.Y,
                        (int)'q' or 0x4000004B => Btn.L, (int)'w' or 0x4000004E => Btn.R, (int)' ' => Btn.Start, 9 => Btn.Select, _ => null,
                    };
                    break;
            }
            if (logInput)
                Log($"event 0x{type:X} which {BitConverter.ToInt32(ev, 8)} byte12 {ev[12]} sym {BitConverter.ToInt32(ev, 20)} -> {b}");
            if (b == null)
                continue;
            long now = Environment.TickCount64;
            if (b == last && now - lastAt < 120)
                continue;
            (last, lastAt) = (b, now);
            // Select + Start quits, as Knulli's ports expect.
            if (b == Btn.Select) select = true;
            else if (b == Btn.Start && select) return Done();
            else select = false;
            app.Press(b.Value);
            Present();
            while (app.RunPending())
                Present();
        }
        return Done();

        int Done()
        {
            try { File.Delete(inUse); } catch (Exception) { }
            try { VaultFile.SyncFile(app.Vault, Path.Combine(app.VaultRoot, VaultFile.Name)); } catch (Exception) { }
            Sdl.SDL_Quit();
            return 0;
        }
    }

    /// <summary>The one gamepad listened to (the first SDL knows how to read); others would double every press.</summary>
    private static IntPtr Pad;

    private static void OpenPads()
    {
        if (Pad != IntPtr.Zero)
            return;
        for (int i = 0; i < Sdl.SDL_NumJoysticks(); i++)
            if (Sdl.SDL_IsGameController(i))
            {
                Pad = Sdl.SDL_GameControllerOpen(i);
                if (Pad != IntPtr.Zero)
                {
                    PadWhich = Sdl.SDL_JoystickInstanceID(Sdl.SDL_GameControllerGetJoystick(Pad));
                    Log($"gamepad {i}: {Marshal.PtrToStringUTF8(Sdl.SDL_GameControllerName(Pad))}");
                    return;
                }
            }
    }

    private static int PadWhich = -1;

    private static void Log(string line)
    {
        try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "log.txt"), $"{DateTime.Now:HH:mm:ss.fff} {line}\n"); } catch (Exception) { }
    }

    private static string? Opt(string[] a, string name)
    {
        int i = Array.IndexOf(a, "--" + name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private static List<string> Opts(string[] a, string name)
    {
        var list = new List<string>();
        for (int i = 0; i + 1 < a.Length; i++)
            if (a[i] == "--" + name)
                list.Add(a[i + 1]);
        return list;
    }
}
