using SkiaSharp;

namespace Vault.Handheld;

// On-screen keyboard for nicknames, opened from the editor's Nickname row.
internal sealed partial class HandheldApp
{
    private const int MaxNickname = 10;

    /// <summary>Letters the GBA and DS games can all show, by page.</summary>
    private static readonly string[][] KeyPages =
    [
        ["ABCDEFGHIJ", "KLMNOPQRST", "UVWXYZ"],
        ["abcdefghij", "klmnopqrst", "uvwxyz"],
        ["0123456789", "!?.,-…’“”/", "♂♀"],
    ];
    private static readonly string[] KeyPageNames = ["ABC", "abc", "123"];

    private sealed class Keyboard
    {
        public required Editor E { get; init; }
        public string Text { get; set; } = "";
        public int Page { get; set; }
        public int Row { get; set; }
        public int Col { get; set; }
    }
    private Keyboard? _kbd;

    private void PressKeyboard(Keyboard k, Btn b)
    {
        var rows = KeyPages[k.Page];
        switch (b)
        {
            case Btn.Up: k.Row = (k.Row + rows.Length - 1) % rows.Length; break;
            case Btn.Down: k.Row = (k.Row + 1) % rows.Length; break;
            case Btn.Left: k.Col = (k.Col + 9) % 10; break;
            case Btn.Right: k.Col = (k.Col + 1) % 10; break;
            case Btn.Y: k.Page = (k.Page + 1) % KeyPages.Length; break;
            case Btn.A:
                if (k.Col < rows[k.Row].Length && k.Text.Length < MaxNickname)
                    k.Text += rows[k.Row][k.Col];
                break;
            case Btn.X:
                if (k.Text.Length > 0 && k.Text.Length < MaxNickname && !k.Text.EndsWith(' '))
                    k.Text += ' ';
                break;
            case Btn.B:
                if (k.Text.Length > 0)
                    k.Text = k.Text[..^1];
                else
                    _kbd = null;   // nothing typed: leave the name as it was
                break;
            case Btn.L:
                k.Text = k.E.Mon.SpeciesName;
                break;
            case Btn.Start:
                k.E.Name = k.Text.Trim().Length == 0 ? k.E.Mon.SpeciesName : k.Text.Trim();
                _kbd = null;
                break;
        }
        // Rows can be shorter than ten keys: keep the cursor on one.
        k.Col = Math.Min(k.Col, KeyPages[k.Page][Math.Min(k.Row, KeyPages[k.Page].Length - 1)].Length - 1);
    }

    private void DrawKeyboard(SKCanvas c, Keyboard k)
    {
        c.DrawRect(0, 0, W, H, Paint(new SKColor(0, 0, 0, 170)));
        var rows = KeyPages[k.Page];
        int w = Math.Min(560, W - 24), x = (W - w) / 2;
        int key = Math.Min(44, (w - 36) / 10), gap = 4;
        int h = 96 + rows.Length * (key + gap) + 34, y = Math.Max(44, (H - 30 - h) / 2);
        Fill(c, x, y, w, h, Panel, 12);
        Stroke(c, x, y, w, h, Accent, 12, 2);
        Label(c, $"Nickname for {k.E.Mon.SpeciesName}", x + 18, y + 26, 14, Dim, bold: true);
        Label(c, $"{k.Text.Length}/{MaxNickname}", x + w - 18, y + 26, 12, k.Text.Length == MaxNickname ? Gold : Dim, right: true, bold: true);

        // What's typed so far, with a cursor.
        Fill(c, x + 14, y + 36, w - 28, 40, Bg, 8);
        Label(c, k.Text + (k.Text.Length < MaxNickname ? "_" : ""), x + 26, y + 63, 22, Text, bold: true, maxW: w - 52);

        // Page tabs.
        int tx = x + 14;
        for (int p = 0; p < KeyPageNames.Length; p++)
        {
            bool on = p == k.Page;
            Fill(c, tx, y + h - 30, 52, 22, on ? Accent : Bg, 6);
            Label(c, KeyPageNames[p], tx + 26, y + h - 14, 12, on ? Bg : Dim, bold: true, center: true);
            tx += 58;
        }
        Label(c, "Y next page", x + w - 18, y + h - 14, 11, Dim, right: true);

        int gx = x + (w - (10 * key + 9 * gap)) / 2, gy = y + 86;
        for (int r = 0; r < rows.Length; r++)
            for (int col = 0; col < rows[r].Length; col++)
            {
                int kx = gx + col * (key + gap), ky = gy + r * (key + gap);
                bool sel = r == k.Row && col == k.Col;
                Fill(c, kx, ky, key, key, sel ? PanelHi : Bg, 6);
                if (sel)
                    Stroke(c, kx, ky, key, key, Accent, 6, 2);
                Label(c, rows[r][col].ToString(), kx + key / 2, ky + key / 2 + 7, 18, sel ? Text : Dim, bold: true, center: true);
            }
    }
}
