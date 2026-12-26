using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel;
using Keen.Game2.Client.UI.TerminalScreen.ControlPanel.Views;
using SE2Core;

namespace SE2AirVent.Game;

/// <summary>The vent's own settings and what it is doing, on the terminal's Control page under the game's settings. Shown while only vents are selected.</summary>
internal sealed class VentPanel : UserControl
{
    private readonly BlockControlsScreen _screen;
    private readonly TextBlock _status = Text(18, FontWeight.SemiBold), _detail = Text(14, FontWeight.Normal);
    // The two modes are tiles of our own, so that the chosen one can be lit up: the game's look for radio buttons
    // doesn't show which one is chosen.
    private readonly Border _pressurize, _depressurize;
    private readonly IBrush _chosenFill, _chosenEdge, _plainFill, _plainEdge, _dimText;
    private bool? _shownPressurize;
    // In the game's look this shows its Content as text, so it has to be a string.
    private readonly CheckBox _leaks = new() { Content = "Show the way to air leaks", FontSize = 14, Foreground = Brushes.White };
    private readonly DispatcherTimer _timer;
    private bool _setting;
    private DateTime _mine;     // until then, what the player just chose stands, whatever the server last said

    /// <summary>UI thread, as the game builds its view: puts the panel below the list of the block's own settings.</summary>
    public static void AddTo(BlockControlsScreen screen)
    {
        var scroll = (screen.Content as Panel)?.Children.OfType<ScrollViewer>().FirstOrDefault();
        if (scroll?.Content is not Control list)
        {
            Log.Write("The Control page is laid out differently than expected; the vent's settings can't be shown.");
            return;
        }
        var panel = new VentPanel(screen);
        if (list is Panel shared)
        {
            shared.Children.Add(panel);   // another plugin got here first
            return;
        }
        scroll.Content = null;
        var both = new StackPanel();
        both.Children.Add(list);
        both.Children.Add(panel);
        scroll.Content = both;
    }

    private VentPanel(BlockControlsScreen screen)
    {
        _screen = screen;
        IsVisible = false;
        var title = Text(13, FontWeight.Bold);
        title.Text = "AIR VENT";
        // Brushes are made here, on the UI thread, never in static fields.
        _chosenFill = new SolidColorBrush(Color.FromArgb(230, 24, 120, 190));
        _chosenEdge = new SolidColorBrush(Color.FromRgb(120, 215, 255));
        _plainFill = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
        _plainEdge = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255));
        _dimText = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255));
        _pressurize = Tile("PRESSURIZE", "Fill the room with air", "pressurize");
        _depressurize = Tile("DEPRESSURIZE", "Take the air out", "depressurize");
        var modes = new StackPanel { Spacing = 8, Orientation = Orientation.Horizontal };
        modes.Children.AddRange(new Control[] { _pressurize, _depressurize });
        var page = new StackPanel { Margin = new Thickness(0, 22, 0, 12), Spacing = 10, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Left };
        page.Children.AddRange(new Control[] { title, modes, _leaks, _status, _detail });
        Content = page;

        Show(null);
        _leaks.PropertyChanged += (_, e) => Chosen(e, _leaks, "leaks on", "leaks off");

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => Hooks.Panel.Run(Refresh));
        _timer.Stop();   // that constructor starts it
        AttachedToVisualTree += (_, _) => { _timer.Start(); Hooks.Panel.Run(Refresh); };
        DetachedFromVisualTree += (_, _) => { _timer.Stop(); VentBoard.Selected = Array.Empty<object>(); };
    }

    /// <summary>One of the two mode tiles: a name, a line of explanation, and a click that chooses it.</summary>
    private Border Tile(string name, string what, string order)
    {
        var text = new StackPanel { Spacing = 2 };
        text.Children.Add(new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Brushes.White });
        text.Children.Add(new TextBlock { Text = what, FontSize = 12, Foreground = Brushes.White });
        var tile = new Border { Child = text, Padding = new Thickness(16, 9), MinWidth = 230, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(3),
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
        tile.PointerPressed += (_, e) => Hooks.Panel.Run(() =>
        {
            e.Handled = true;
            _mine = DateTime.UtcNow.AddMilliseconds(700);
            Show(order == "pressurize");
            foreach (var id in VentBoard.Selected)
                VentBoard.Asked.Enqueue((id, order));
        });
        return tile;
    }

    /// <summary>Lights up the chosen mode's tile and marks it; the other one is left dim. null: neither is known yet.</summary>
    private void Show(bool? pressurize)
    {
        _shownPressurize = pressurize;
        foreach (var (tile, chosen, name) in new[] { (_pressurize, pressurize == true, "PRESSURIZE"), (_depressurize, pressurize == false, "DEPRESSURIZE") })
        {
            tile.Background = chosen ? _chosenFill : _plainFill;
            tile.BorderBrush = chosen ? _chosenEdge : _plainEdge;
            var lines = ((StackPanel)tile.Child!).Children;
            ((TextBlock)lines[0]).Text = chosen ? "\u25CF " + name + "  (selected)" : "\u25CB " + name;
            ((TextBlock)lines[0]).Foreground = chosen ? Brushes.White : _dimText;
            ((TextBlock)lines[1]).Foreground = chosen ? Brushes.White : _dimText;
        }
    }

    /// <summary>The player ticked or chose something.</summary>
    private void Chosen(AvaloniaPropertyChangedEventArgs e, ToggleButton box, string on, string? off)
    {
        if (_setting || e.Property != ToggleButton.IsCheckedProperty)
            return;
        string? what = box.IsChecked == true ? on : off;
        if (what == null)
            return;
        _mine = DateTime.UtcNow.AddMilliseconds(700);
        foreach (var id in VentBoard.Selected)
            VentBoard.Asked.Enqueue((id, what));
    }

    /// <summary>The secure ids of the selected blocks if they are all vents.</summary>
    private object[] SelectedVents()
    {
        if (_screen.DataContext is not ControlPanelViewModel vm || vm.BlockTerminalSelection is not { Count: > 0 } picked)
            return [];
        var ids = new List<object>();
        foreach (var p in picked)
        {
            if (p is not ControlPanelEntityViewModel block || block.VisualsDetailModel?.BlockDefinition is not { } d || !VentBlock.IsVent(d.Guid))
                return [];
            ids.Add(block.Model.EntityId);
        }
        return ids.ToArray();
    }

    private void Refresh()
    {
        var selected = SelectedVents();
        if (!selected.SequenceEqual(VentBoard.Selected))
            VentBoard.Selected = selected;
        IsVisible = selected.Length > 0;
        if (selected.Length == 0)
            return;
        var found = VentBoard.Found;
        var views = selected.Select(k => found.GetValueOrDefault(k)).OfType<VentStatus>().ToList();
        if (views.Count == 0)
        {
            (_status.Text, _detail.Text) = ("Waiting for the vent...", "");
            return;
        }
        if (views.Count == 1)
            (_status.Text, _detail.Text) = (views[0].Title, views[0].Detail);
        else
            (_status.Text, _detail.Text) = ($"{views.Count} vents", string.Join("\n", views.GroupBy(v => v.Title).Select(g => $"{g.Count()} x {g.Key}")));
        if (DateTime.UtcNow < _mine)
            return;
        _setting = true;
        try
        {
            bool pressurize = views[0].Mode == VentMode.Pressurize;
            if (_shownPressurize != pressurize)
                Show(pressurize);
            if (_leaks.IsChecked != views[0].ShowLeaks)
                _leaks.IsChecked = views[0].ShowLeaks;
        }
        finally
        {
            _setting = false;
        }
    }

    private static TextBlock Text(double size, FontWeight weight) => new() { FontSize = size, FontWeight = weight, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
}
