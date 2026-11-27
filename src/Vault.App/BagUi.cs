using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Vault.Core;
using static Vault.App.Ui;

namespace Vault.App;

/// <summary>Bag…: the bag pockets and PC items of retail games and FireRed 3DS, written with a backup first.</summary>
public sealed partial class MainWindow
{
    public void ShowBag()
    {
        if (_session == null)
            return;
        if (!Bag.Supported(_session, out var why))
        {
            _status = why;
            Refresh();
            return;
        }
        var pouches = Bag.Read(_session);
        int current = 0;
        var tabs = new WrapPanel();
        var rows = new StackPanel { Spacing = 4 };
        var problems = new TextBlock { Foreground = Red, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var addName = Auto(new List<string>(), "", "Add an item…", 240);
        var addCount = Num(1, 1, 999, 90);
        var header = T("", 12, FontWeight.Normal, Dim);

        void Draw()
        {
            var p = pouches[current];
            tabs.Children.Clear();
            for (int i = 0; i < pouches.Count; i++)
            {
                int idx = i;
                var b = Btn($"{pouches[i].Name} ({pouches[i].Slots.Count})", () => { current = idx; Draw(); }, i == current ? Accent : Cell);
                b.Margin = new Thickness(0, 0, 6, 6);
                tabs.Children.Add(b);
            }
            header.Text = $"{p.Slots.Count} of {p.Capacity} slots used";
            rows.Children.Clear();
            foreach (var slot in p.Slots.ToList())
            {
                var s = slot;
                var count = Num(s.Count, 1, Math.Max(s.Count, p.Max(s.Item)), 90);
                count.ValueChanged += (_, _) =>
                {
                    int i = p.Slots.IndexOf(s);
                    if (i >= 0)
                        p.Slots[i] = s = s with { Count = (int)(count.Value ?? 1) };
                };
                var row = new DockPanel { Children = {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, [DockPanel.DockProperty] = Dock.Right,
                        Children = { count, Btn("Remove", () => { p.Slots.Remove(s); Draw(); }, Cell) } },
                    T(s.Name, 13, FontWeight.SemiBold) } };
                rows.Children.Add(new Border { Background = Cell, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4), Child = row });
            }
            if (p.Slots.Count == 0)
                rows.Children.Add(Wrap("Empty.", 12, Dim));
            addName.ItemsSource = p.Allowed.Select(a => a.Name).ToList();
            addName.Text = "";
        }

        void Add()
        {
            var p = pouches[current];
            var name = (addName.Text ?? "").Trim();
            var item = p.Allowed.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (item.Name == null)
            {
                problems.Text = name.Length == 0 ? "Pick an item." : $"\"{name}\" can't go in {p.Name}.";
                return;
            }
            int n = Math.Min((int)(addCount.Value ?? 1), p.Max(item.Item));
            int at = p.Slots.FindIndex(x => x.Item == item.Item);
            if (at >= 0)
                p.Slots[at] = p.Slots[at] with { Count = Math.Min(p.Max(item.Item), p.Slots[at].Count + n) };
            else if (p.Slots.Count >= p.Capacity)
            {
                problems.Text = $"{p.Name} is full ({p.Capacity} different items).";
                return;
            }
            else
                p.Slots.Add(new BagSlot(item.Item, item.Name, n));
            problems.Text = "";
            Draw();
        }

        void Save()
        {
            try
            {
                var backup = Bag.Commit(_session!, pouches, _vault.Backups);
                _status = $"Bag saved. The file was backed up first ({Path.GetFileName(backup)}).";
                CloseDialog();
            }
            catch (Exception e)
            {
                problems.Text = e.Message;
            }
        }

        Draw();
        var content = DialogFrame(Accent, new StackPanel
        {
            Spacing = 10,
            Width = 560,
            Children =
            {
                T("Bag", 20, FontWeight.Black),
                Wrap("Pockets and the PC's item storage. Only items that fit each pocket in this game can be added. Saving backs the file up first and checks it reads back.", 12),
                tabs,
                header,
                new ScrollViewer { Content = rows, MaxHeight = 380 },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { addName, addCount, Btn("Add", Add, Cell) } },
                problems,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Btn("Cancel", CloseDialog, Cell), Btn("Save bag", Save, Hex("#1F8A5B")) } },
            },
        });
        _dialog = () => content;
        Refresh();
    }
}
