using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulsar.App.ViewModels;

namespace Pulsar.App;

public partial class MainWindow : Window
{
    private WindowState _stateBeforeFullscreen = WindowState.Normal;
    private WindowStyle _styleBeforeFullscreen = WindowStyle.SingleBorderWindow;
    private bool _isFullscreen;

    // Largeur des boutons de la barre latérale et état « déployé » : calculés ici depuis la largeur réelle de la barre,
    // pour que la mise en page ne dépende ni du texte ni de la façon dont WPF étire les boutons.
    public static readonly DependencyProperty NavButtonWidthProperty =
        DependencyProperty.Register(nameof(NavButtonWidth), typeof(double), typeof(MainWindow), new PropertyMetadata(195.0));
    public static readonly DependencyProperty NavExpandedProperty =
        DependencyProperty.Register(nameof(NavExpanded), typeof(bool), typeof(MainWindow), new PropertyMetadata(true));
    public double NavButtonWidth { get => (double)GetValue(NavButtonWidthProperty); set => SetValue(NavButtonWidthProperty, value); }
    public bool NavExpanded { get => (bool)GetValue(NavExpandedProperty); set => SetValue(NavExpandedProperty, value); }

    public MainWindow()
    {
        InitializeComponent();
        Controls.ParticleBackground.SetEnabled(App.Settings.Current.AnimatedBackground);
        Sidebar.SizeChanged += (_, e) =>
        {
            NavButtonWidth = Math.Max(0, e.NewSize.Width - 1 - 28);
            NavExpanded = e.NewSize.Width > 130;
        };
        // La boucle de mesure tourne sur un autre thread : elle ne doit jamais toucher WindowState (propriété WPF liée au thread
        // de l'interface). On recopie l'état dans un booléen lu sans danger depuis n'importe quel thread.
        // Fenêtre réduite ou rangée dans la zone de notification : l'actualisation est ralentie, sauf si l'overlay est affiché.
        var minimized = WindowState == WindowState.Minimized;
        var hidden = true;
        StateChanged += (_, _) => Volatile.Write(ref minimized, WindowState == WindowState.Minimized);
        IsVisibleChanged += (_, _) => Volatile.Write(ref hidden, !IsVisible);
        App.Context.IsWindowMinimized = () => (Volatile.Read(ref minimized) || Volatile.Read(ref hidden)) && !App.Context.Overlay.IsShownAnyThread;
        var vm = new MainViewModel(App.Context);
        DataContext = vm;
        // Transition de page : fondu + glissement + léger zoom, 260 ms, uniquement au changement (aucun coût au repos).
        // Respecte le réglage Windows « effets d'animation » : désactivé, la page change sans animation.
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.CurrentPage) or nameof(MainViewModel.DisplayPage)) Controls.Motion.PageChanged();
            if (e.PropertyName != nameof(MainViewModel.CurrentPage) || !SystemParameters.ClientAreaAnimation) return;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var d = TimeSpan.FromMilliseconds(260);
            PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, d) { EasingFunction = ease });
            PageShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(18, 0, d) { EasingFunction = ease });
            var zoom = new DoubleAnimation(0.985, 1, d) { EasingFunction = ease };
            PageScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, zoom);
            PageScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, zoom.Clone());
        };
        // Apparition de la fenêtre au lancement.
        if (SystemParameters.ClientAreaAnimation && !Array.Exists(App.Args, a => a == "--screenshots"))
        {
            Opacity = 0;
            Loaded += (_, _) => BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)));
        }
        RestoreWindowPlacement();
        SourceInitialized += (_, _) =>
        {
            // Couleurs au format COLORREF (0x00BBGGRR) : fond du thème et texte clair.
            var bg = ((System.Windows.Media.SolidColorBrush)FindResource("BackgroundBrush")).Color;
            Services.NativeMethods.ApplyDarkTitleBar(new System.Windows.Interop.WindowInteropHelper(this).Handle,
                bg.R | (bg.G << 8) | (bg.B << 16), 0xF0 | (0xF0 << 8) | (0xF0 << 16));
        };

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F11) ToggleFullscreen();
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.F) { SearchBox.Focus(); SearchBox.SelectAll(); e.Handled = true; }
            else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is >= Key.D1 and <= Key.D9 && DataContext is MainViewModel mainVm)
            {
                // Ctrl+1 à Ctrl+9 : pages visibles de la barre latérale, dans l'ordre.
                var pages = mainVm.MainPages;
                var index = e.Key - Key.D1;
                if (index < pages.Count) { mainVm.NavigateCommand.Execute(pages[index]); e.Handled = true; }
            }
            else if (e.Key == Key.Escape && _isFullscreen) ToggleFullscreen();
        };
        Closing += OnClosing;

        // Mode diagnostic (--screenshots <dossier>) : parcourt chaque page et l'enregistre en PNG, puis quitte.
        // Sert à vérifier l'interface réelle dans l'intégration continue ; inactif en usage normal.
        var i = Array.IndexOf(App.Args, "--screenshots");
        if (i >= 0 && i + 1 < App.Args.Length) Loaded += (_, _) => _ = RunScreenshotModeAsync(App.Args[i + 1]);
    }

    /// <summary>Champ de recherche : Entrée ouvre le premier résultat, Échap efface.</summary>
    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel mainVm) return;
        if (e.Key == Key.Enter) { mainVm.OpenFirstSearchResult(); Keyboard.ClearFocus(); e.Handled = true; }
        else if (e.Key == Key.Escape) { mainVm.SearchText = ""; mainVm.SearchOpen = false; Keyboard.ClearFocus(); e.Handled = true; }
        else if (e.Key == Key.Down && mainVm.SearchResults.Count > 0) mainVm.SearchOpen = true;
    }

    /// <summary>
    /// Croix / Alt+F4 : selon le réglage « Comportement à la fermeture », PULSAR se range dans la zone de notification
    /// (mesures et overlay continuent) ou se ferme. Seul « Quitter complètement » (menu de l'icône) arrête tout en mode réduit.
    /// </summary>
    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        SaveWindowPlacement();
        if (App.IsQuitting || App.Tray is null) return;
        if (App.Settings.Current.CloseBehavior != Pulsar.Core.Settings.AppSettings.CloseToTray)
        {
            App.PrepareQuit(); // « Fermer l'application » : la fenêtre se ferme, donc toute l'application s'arrête, sans icône résiduelle
            return;
        }
        e.Cancel = true;
        Hide();
        App.Tray.OnWindowHidden();
    }

    /// <summary>Plein écran ⇄ fenêtre (F11, ou Échap pour revenir).</summary>
    public void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _stateBeforeFullscreen = WindowState;
            _styleBeforeFullscreen = WindowStyle;
            WindowStyle = WindowStyle.None;
            // Repasser par Normal garantit que la fenêtre recouvre aussi la barre des tâches.
            WindowState = WindowState.Normal;
            WindowState = WindowState.Maximized;
            _isFullscreen = true;
        }
        else
        {
            WindowStyle = _styleBeforeFullscreen;
            WindowState = _stateBeforeFullscreen;
            _isFullscreen = false;
        }
    }

    private void RestoreWindowPlacement()
    {
        var s = App.Settings.Current;
        Width = Math.Min(s.WindowWidth, SystemParameters.WorkArea.Width);
        Height = Math.Min(s.WindowHeight, SystemParameters.WorkArea.Height);
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void SaveWindowPlacement()
    {
        try
        {
            var s = App.Settings.Current;
            // RestoreBounds : la taille « fenêtrée », même si la fenêtre est maximisée au moment de fermer.
            var bounds = WindowState == WindowState.Normal ? new Rect(0, 0, ActualWidth, ActualHeight) : RestoreBounds;
            s.WindowWidth = bounds.Width;
            s.WindowHeight = bounds.Height;
            s.WindowMaximized = WindowState == WindowState.Maximized && !_isFullscreen
                                || _isFullscreen && _stateBeforeFullscreen == WindowState.Maximized;
            App.Settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.Log("Impossible d'enregistrer les préférences : " + ex.Message);
        }
    }

    private async Task RunScreenshotModeAsync(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            await Task.Delay(4000);
            var vm = (MainViewModel)DataContext;
            for (var n = 0; n < vm.Pages.Count; n++)
            {
                vm.NavigateCommand.Execute(vm.Pages[n]);
                await Task.Delay(2500);
                var name = new string(vm.Pages[n].Title.Where(char.IsLetterOrDigit).ToArray());
                CaptureTo(Path.Combine(directory, $"{n + 1:00}-{name}.png"));
            }
        }
        catch (Exception ex) { App.Log("Mode captures : " + ex); }
        finally { App.Quit(); }
    }

    private void CaptureTo(string path)
    {
        var rtb = new RenderTargetBitmap((int)ActualWidth, (int)ActualHeight, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(this);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
