using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using BatonE2E.Core;

namespace BatonE2E.Gui;

/// <summary>ヘルプのウィンドウ（「ヘルプ」「バージョン」の2タブ）。文言は Lang の ini から。</summary>
public partial class MainWindow
{
    private const string RepoUrl = "https://github.com/ghghuser/BatonE2E";

    private Window? _helpWin;

    /// <summary>ヘルプのウィンドウを開く（すでに開いていれば前へ出す）。</summary>
    private void OpenHelp()
    {
        if (_helpWin is { IsLoaded: true }) { _helpWin.Activate(); return; }
        var w = new Window
        {
            Owner = this, Title = Loc.Get("gui.help.window"), Width = 680, Height = 640, MinWidth = 420, MinHeight = 320,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, FontSize = FontSize,
        };
        w.SetResourceReference(BackgroundProperty, "BgBrush");
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        var help = new RadioButton { Content = Loc.Get("gui.help.title"), GroupName = "helptab", IsChecked = true };
        var ver = new RadioButton { Content = Loc.Get("gui.tab.version"), GroupName = "helptab" };
        foreach (var r in new[] { help, ver }) { r.SetResourceReference(StyleProperty, "TabButton"); r.Width = 140; tabs.Children.Add(r); }
        var svHelp = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = BuildHelpTab() };
        var svVer = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = BuildVersionTab(), Visibility = Visibility.Collapsed };
        help.Checked += (_, _) => { svHelp.Visibility = Visibility.Visible; svVer.Visibility = Visibility.Collapsed; };
        ver.Checked += (_, _) => { svHelp.Visibility = Visibility.Collapsed; svVer.Visibility = Visibility.Visible; };
        var body = new Border { CornerRadius = new CornerRadius(0, 6, 6, 6), Padding = new Thickness(14), Child = new Grid { Children = { svHelp, svVer } } };
        body.SetResourceReference(Border.BackgroundProperty, "PanelBrush");
        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(tabs, Dock.Top);
        root.Children.Add(tabs);
        root.Children.Add(body);
        w.Content = root;
        w.Closed += (_, _) => _helpWin = null;
        _helpWin = w;
        w.Show();
    }

    private StackPanel BuildHelpTab()
    {
        var p = new StackPanel { Margin = new Thickness(8, 2, 14, 8) };
        for (var i = 1; i <= 7; i++)
        {
            p.Children.Add(new TextBlock { Text = Loc.Get($"gui.help.{i}.h"), FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, i == 1 ? 0 : 14, 0, 0) });
            p.Children.Add(InfoText(Loc.Get($"gui.help.{i}.b"), top: 4));
        }
        return p;
    }

    private StackPanel BuildVersionTab()
    {
        var p = new StackPanel { Margin = new Thickness(8, 2, 14, 8) };
        p.Children.Add(new TextBlock { Text = AppInfo.Name, FontSize = 22, FontWeight = FontWeights.SemiBold });
        p.Children.Add(InfoText(Loc.Get("gui.info.version", AppInfo.Version), muted: true, top: 2));
        p.Children.Add(InfoText(Loc.Get("gui.info.desc"), top: 8));

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var copy = new Button { Content = Loc.Get("gui.info.copyver"), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 14, 0) };
        copy.Click += (_, _) => CopyText($"{AppInfo.Name} {AppInfo.Version}");
        row.Children.Add(copy);
        var link = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        link.Inlines.Add(new Run(Loc.Get("gui.info.link")));
        var h = new Hyperlink(new Run(RepoUrl)) { NavigateUri = new Uri(RepoUrl) };
        h.SetResourceReference(TextElement.ForegroundProperty, "AccentHoverBrush");
        h.RequestNavigate += (_, e) =>
        {
            e.Handled = true;
            try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { /* 開けない環境 */ }
        };
        link.Inlines.Add(h);
        row.Children.Add(link);
        p.Children.Add(row);

        p.Children.Add(Heading("gui.lic.title"));
        p.Children.Add(InfoText(Loc.Get("gui.lic.summary"), top: 4));
        p.Children.Add(InfoText(Loc.Get("gui.lic.third"), top: 6));
        var box = new TextBox
        {
            Text = ReadLicense(), IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 260,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas, MS Gothic"), FontSize = 12,
            Margin = new Thickness(0, 6, 0, 0), MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed,
        };
        var toggle = new Button { Content = Loc.Get("gui.lic.show"), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        toggle.Click += (_, _) =>
        {
            var show = box.Visibility != Visibility.Visible;
            box.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = Loc.Get(show ? "gui.lic.hide" : "gui.lic.show");
        };
        p.Children.Add(toggle);
        p.Children.Add(box);
        return p;
    }

    private TextBlock Heading(string key)
    {
        var t = new TextBlock { Text = Loc.Get(key), FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 22, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "AccentHoverBrush");
        return t;
    }

    private TextBlock InfoText(string text, bool muted = false, double top = 0)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 600, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, top, 0, 0) };
        if (muted) t.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        return t;
    }

    /// <summary>exeに埋め込んだライセンスの全文（無ければ案内文）。</summary>
    private static string ReadLicense()
    {
        try
        {
            using var s = typeof(MainWindow).Assembly.GetManifestResourceStream("LICENSE.txt");
            if (s != null) { using var r = new StreamReader(s); return r.ReadToEnd(); }
        }
        catch (IOException) { /* 下の案内文へ */ }
        return Loc.Get("gui.lic.missing");
    }
}
