using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using Vault.Core;

namespace Vault.App;

/// <summary>
/// Boxkeeper [SAVE] [--rom HACK.gba] [--vault DIR] [--select BOX,SLOT]
///   --screenshot OUT.png [--size WxH]   render headless and exit (for previews and checks)
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        App.Args = args;
        if (Opt(args, "screenshot") is { } shot)
            return Screenshot(args, shot);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    public static MainWindow MakeWindow(string[] args)
    {
        var vault = VaultStore.Open(Opt(args, "vault") ?? VaultStore.DefaultRoot);
        if (!args.Contains("--screenshot"))
            VaultHealth.AutoArchive(vault);   // the day's whole-vault backup
        var w = new MainWindow(vault);
        if (Opt(args, "rom") is { } rom)
            w.LoadRom(rom);
        if (Positional(args) is { } save)
            w.LoadSave(save);
        else if (!args.Contains("--screenshot") || args.Contains("--games"))
            w.OpenLastOrMenu();
        if (Opt(args, "select") is { } sel && sel.Split(',') is [var b, var s])
            w.Select(int.Parse(b), int.Parse(s));
        if (Opt(args, "select-vault") is { } sv && sv.Split(',') is [var vb, var vs])
            w.SelectVault(int.Parse(vb), int.Parse(vs));
        if (args.Contains("--ask-put") || args.Contains("--stage-put"))
            w.AskPut();
        if (args.Contains("--stage-put"))
            w.DoPut();
        if (args.Contains("--edit"))
            w.EditSelected();
        if (args.Contains("--new"))
            w.NewPokemon();
        if (args.Contains("--events"))
            w.ShowEvents();
        if (Opt(args, "saves") is { } savesGame)
            w.ShowSaves(savesGame, scanNow: args.Contains("--screenshot"));
        if (args.Contains("--vault-folder"))
            w.ShowVaultFolder();
        if (args.Contains("--vault-safety"))
            w.ShowVaultSafety();
        if (args.Contains("--share"))
            w.ShareSelected();
        if (args.Contains("--bag"))
            w.ShowBag();
        if (args.Contains("--livingdex"))
            w.ShowLivingDex(planNow: args.Contains("--screenshot"));
        if (args.Contains("--games"))
            w.ShowGames();
        if (Opt(args, "card") is { } card && Opt(args, "game") is { } gid)
            w.UseGameWithCard(gid, card);
        if (Opt(args, "device") is { } dev)
            w.ShowDeviceAs(dev);
        if (args.Contains("--backups"))
            w.ShowBackups();
        if (Opt(args, "pokedex") is { } dexSrc)
            w.ShowPokedex(int.Parse(dexSrc));
        return w;
    }

    private static int Screenshot(string[] args, string output)
    {
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .SetupWithoutStarting();
        var w = MakeWindow(args);
        if (Opt(args, "size") is { } size && size.Split('x') is [var sw, var sh])
        {
            w.Width = int.Parse(sw);
            w.Height = int.Parse(sh);
        }
        w.Show();
        for (int i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Thread.Sleep(100);
            Dispatcher.UIThread.RunJobs();
        }
        var frame = w.CaptureRenderedFrame();
        if (frame == null)
        {
            Console.Error.WriteLine("nothing rendered");
            return 1;
        }
        frame.Save(output);
        Console.WriteLine($"wrote {output} ({frame.PixelSize.Width}x{frame.PixelSize.Height})");
        return 0;
    }

    private static string? Opt(string[] a, string name)
    {
        int i = Array.IndexOf(a, "--" + name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    private static readonly string[] Flags = ["--games", "--backups", "--ask-put", "--stage-put", "--edit", "--new", "--events", "--livingdex", "--bag", "--vault-folder", "--vault-safety", "--share"];

    private static string? Positional(string[] a)
    {
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i].StartsWith("--"))
            {
                if (!Flags.Contains(a[i]))
                    i++;
                continue;
            }
            return a[i];
        }
        return null;
    }
}
