using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>"Living dex…": pick the level and shiny first, see a summary, then put them in (still waits for Save).</summary>
public sealed partial class MainWindow
{
    public void ShowLivingDex(bool planNow = false)
    {
        string why = "Open a save first.";
        if (_session == null || !_session.CanWrite(out why))
        {
            _status = why.Replace("Writing into", "Adding Pokémon to");
            Refresh();
            return;
        }
        var lowest = new RadioButton { GroupName = "ldlevel", Content = "Lowest legal level (5 for most, the evolution level for evolved ones)", IsChecked = true };
        var fixedLv = new RadioButton { GroupName = "ldlevel", Content = "This level, or higher where it must be:" };
        var level = Num(50, 1, 100, 90);
        var shiny = new CheckBox { Content = "Shiny, where that's legal" };
        var missing = new CheckBox { Content = "Only Pokémon this save doesn't have yet", IsChecked = true };
        var summary = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var problems = new TextBlock { Foreground = Red, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var plan = Btn("Check first", () => { }, Accent);
        var put = Btn("Put them in", () => { }, Accent, enabled: false);
        LivingDexPlan? planned = null;

        LivingDexOptions Options() => new()
        {
            Level = fixedLv.IsChecked == true ? LivingDexLevel.Fixed : LivingDexLevel.Lowest,
            FixedLevel = (int)(level.Value ?? 50),
            Shiny = shiny.IsChecked == true,
            OnlyMissing = missing.IsChecked == true,
        };
        void Changed()
        {
            planned = null;
            put.IsEnabled = false;
            summary.Text = "";
        }
        foreach (var t in new ToggleButton[] { lowest, fixedLv, shiny, missing })
            t.IsCheckedChanged += (_, _) => Changed();
        level.ValueChanged += (_, _) => Changed();

        void Show(LivingDexPlan p)
        {
            planned = p;
            summary.Text = p.Summary();
            put.IsEnabled = p.Ready.Any();
            plan.IsEnabled = true;
            plan.Content = "Check again";
        }
        async void Plan()
        {
            var session = _session!;
            var options = Options();
            plan.IsEnabled = false;
            put.IsEnabled = false;
            problems.Text = "";
            summary.Text = "Making and checking each Pokémon… (about half a minute)";
            try
            {
                Show(await Task.Run(() => LivingDex.Plan(session, options)));
            }
            catch (Exception e)
            {
                plan.IsEnabled = true;
                summary.Text = "";
                problems.Text = e.Message;
            }
        }
        plan.Click += (_, _) => Plan();
        put.Click += (_, _) =>
        {
            if (planned == null)
                return;
            try
            {
                int n = _session!.StageLivingDex(planned);
                var first = planned.Ready.FirstOrDefault();
                if (first != null)
                    _saveBox = first.Box;
                _status = $"Put in a living dex of {n} Pokémon. Nothing is written until you click Save (Discard drops them all).";
                CloseDialog();
            }
            catch (Exception e)
            {
                problems.Text = e.Message;
            }
        };

        var content = DialogFrame(Accent, new StackPanel
        {
            Spacing = 12,
            Width = 560,
            Children =
            {
                T("Living dex", 20, FontWeight.Black),
                Wrap($"One of every Pokémon this game can hold, in National Dex order, into empty box slots. Made as if {_save!.Trainer} caught them. " +
                     (_session.IsRetailMap ? "Each one is built from a real encounter and kept only if PKHeX says it's legal." : "This game is a hack, so PKHeX can't check them; they're made at the level they could first be caught at."), 12),
                lowest,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { fixedLv, level } },
                shiny,
                missing,
                Wrap("Levels can't be lowered later, in Pokémon HOME either, so the summary shows them before anything goes in.", 11, Dim),
                new ScrollViewer { Content = summary, MaxHeight = 260 },
                problems,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Btn("Cancel", CloseDialog, Ui.Cell), plan, put } },
            },
        });
        _dialog = () => content;
        Refresh();
        if (planNow) // headless screenshots: plan on this thread
            Show(LivingDex.Plan(_session, Options()));
    }
}
