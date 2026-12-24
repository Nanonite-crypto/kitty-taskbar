using System.Windows;
using System.Windows.Controls;

namespace KittyTaskbar;

/// The page behind the Update button: one kitten, one sentence, at most two buttons.
internal sealed class UpdateView : StackPanel
{
    readonly Updater U;
    readonly Action _back;
    Border? _fill;
    TextBlock? _percent;

    public UpdateView(Updater u, Action back)
    {
        U = u; _back = back;
        Margin = new Thickness(60, 26, 60, 20);
        U.Changed += () => { if (Dispatcher.CheckAccess()) Build(); else Dispatcher.BeginInvoke(Build); };
        Build();
    }

    void Say(string title, string text)
    {
        Children.Add(new TextBlock { Text = title, FontFamily = Theme.Title, FontWeight = FontWeights.Bold, FontSize = 20, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 6) });
        if (text.Length > 0) Children.Add(new TextBlock { Text = text, FontSize = 13.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Brush(Theme.Dim), LineHeight = 20 });
    }

    void Buttons(params Border[] b)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 20, 0, 0) };
        foreach (var x in b) row.Children.Add(x);
        Children.Add(row);
    }

    void Build()
    {
        if (U.Step == UpdateStep.Loading && _fill != null) { Paint(); return; }
        Children.Clear(); _fill = null;
        Children.Add(new Kitten(104, sleepy: U.Step == UpdateStep.Failed && !U.NotYet));
        switch (U.Step)
        {
            case UpdateStep.Looking:
                Say("Looking for something new…", "Asking GitHub for the newest version.");
                Buttons(Theme.Button("Cancel", U.Later));
                break;
            case UpdateStep.Newest:
                Say("You already have the newest one", $"Version {Updater.Current} is up to date.");
                Buttons(Theme.Button("Good", _back, true));
                break;
            case UpdateStep.Found:
                Say($"Version {U.New!.Version} is here", $"You have {Updater.Current}. The new one is {Math.Max(1, U.New.Size / 1048576.0):0} MB to download.");
                Notes(U.New.Notes ?? "");
                Buttons(Theme.Button("Update now", () => _ = U.Install(((App)Application.Current).ExitAndRestore), true), Theme.Button("Later", () => { U.Later(); _back(); }));
                break;
            case UpdateStep.Loading:
                Say("Fetching the new version", "You can keep working. Your pins and settings stay.");
                _fill = new Border { CornerRadius = Theme.R(5), Background = Theme.Brush(Theme.Accent), HorizontalAlignment = HorizontalAlignment.Left, Height = 10 };
                _percent = new TextBlock { FontSize = 12.5, Foreground = Theme.Brush(Theme.Dim), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
                Children.Add(new Border { Child = _fill, Width = 340, Height = 10, CornerRadius = Theme.R(5), Background = Theme.Brush(Theme.Soft), Margin = new Thickness(0, 22, 0, 0) });
                Children.Add(_percent);
                Buttons(Theme.Button("Cancel", U.Later));
                Paint();
                break;
            case UpdateStep.Swapping:
                Say("Almost there", "The bar goes away for a moment and comes back new.");
                break;
            case UpdateStep.Failed when U.NotYet:
                Say("No updates online yet", U.Problem);
                Buttons(Theme.Button("Good", () => { U.Later(); _back(); }, true));
                break;
            case UpdateStep.Failed:
                Say("That did not work", U.Problem);
                Buttons(Theme.Button("Try again", () => _ = U.Look(), true), Theme.Button("Back", _back));
                break;
            case UpdateStep.WentBack:
                Say("Your old version is back", "The new one did not want to start, so I put everything back as it was. Nothing is lost.");
                Buttons(Theme.Button("Good", () => { U.Later(); _back(); }, true));
                break;
            case UpdateStep.Done:
                Say("All new!", $"You now have version {Updater.Current}. Your pins and settings are where you left them.");
                Buttons(Theme.Button("Lovely", () => { U.Later(); _back(); }, true));
                break;
            default:
                Say("Update", $"You have version {Updater.Current}.");
                Buttons(Theme.Button("Look for a new version", () => _ = U.Look(), true));
                break;
        }
    }

    void Notes(string text)
    {
        var lines = text.Replace("\r", "").Split('\n').Select(l => l.Trim().TrimStart('-', '*', '#', ' ')).Where(l => l.Length > 0).Take(5).ToList();
        if (lines.Count == 0) return;
        var list = new StackPanel();
        foreach (var n in lines)
        {
            var h = Kitten.Heart(10, Theme.Bloom); h.Margin = new Thickness(0, 5, 10, 0); h.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(h, Dock.Left);
            list.Children.Add(new DockPanel { Margin = new Thickness(0, 3, 0, 3), Children = { h, new TextBlock { Text = n.Length > 160 ? n[..160] + "…" : n, FontSize = 13, TextWrapping = TextWrapping.Wrap } } });
        }
        Children.Add(new Border { Child = list, CornerRadius = Theme.R(18), Background = Theme.Brush(Theme.Card), BorderBrush = Theme.Brush(Theme.Line, 0.5), BorderThickness = new Thickness(1), Padding = new Thickness(18, 11, 18, 11), Margin = new Thickness(0, 16, 0, 0) });
    }

    void Paint() { _fill!.Width = 340 * Compat.Clamp(U.Progress, 0.03, 1); _percent!.Text = $"{U.Progress * 100:0} %"; }
}
