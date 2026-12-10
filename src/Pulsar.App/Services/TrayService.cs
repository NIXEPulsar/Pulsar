using Pulsar.Core.Localization;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace Pulsar.App.Services;

/// <summary>
/// Icône de la zone de notification : PULSAR continue de mesurer (et d'afficher l'overlay) fenêtre fermée.
/// Double-clic : ouvre la fenêtre. Clic droit : Ouvrir, Mode Gaming, Overlay, Quitter complètement.
/// Quitter complètement est le seul chemin qui arrête réellement tous les services de PULSAR.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly PulsarContext _ctx;
    private readonly Action _showMain;
    private readonly Action _quit;
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _gaming;
    private readonly WinForms.ToolStripMenuItem _overlay;
    private bool _disposed;

    public TrayService(PulsarContext ctx, Action showMain, Action quit)
    {
        _ctx = ctx;
        _showMain = showMain;
        _quit = quit;

        _menu = new WinForms.ContextMenuStrip
        {
            ShowImageMargin = false,
            BackColor = Bg,
            ForeColor = Fg,
            Renderer = new WinForms.ToolStripProfessionalRenderer(new DarkColors()) { RoundedEdges = false },
        };
        var open = Item(Loc.T("Ouvrir PULSAR"), () => _showMain());
        open.Font = new Drawing.Font(open.Font, Drawing.FontStyle.Bold);
        _gaming = Item("", () => _ = ToggleGamingModeAsync());
        _overlay = Item("", ToggleOverlay);
        var quitItem = Item(Loc.T("Quitter complètement"), () => _quit());
        _menu.Items.Add(open);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(_gaming);
        _menu.Items.Add(_overlay);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(quitItem);
        // Les libellés dépendent de l'état courant : recalculés à chaque ouverture du menu.
        _menu.Opening += (_, _) => RefreshLabels();
        RefreshLabels();

        _icon = new WinForms.NotifyIcon
        {
            Text = "PULSAR",
            Icon = LoadIcon(),
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.MouseDoubleClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) _showMain(); };
    }

    private static readonly Drawing.Color Bg = Drawing.Color.FromArgb(11, 16, 28);
    private static readonly Drawing.Color Fg = Drawing.Color.FromArgb(235, 240, 245);

    private static WinForms.ToolStripMenuItem Item(string text, Action onClick)
    {
        var item = new WinForms.ToolStripMenuItem(text) { ForeColor = Fg, BackColor = Bg };
        item.Click += (_, _) =>
        {
            try { onClick(); }
            catch (Exception ex) { App.Log("Zone de notification : " + ex.Message); }
        };
        return item;
    }

    private static Drawing.Icon LoadIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe is not null && Drawing.Icon.ExtractAssociatedIcon(exe) is { } icon) return icon;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { App.Log("Icône : " + ex.Message); }
        return Drawing.SystemIcons.Application;
    }

    private void RefreshLabels()
    {
        _gaming.Text = Loc.T(_ctx.GamingMode.LastSession is not null ? "Désactiver le Mode Gaming (restaurer Windows)" : "Activer le Mode Gaming…");
        _overlay.Text = Loc.T(_ctx.Overlay.IsVisible ? "Masquer l'overlay" : "Afficher l'overlay");
    }

    private void ToggleOverlay()
    {
        if (!_ctx.License.IsPremium && _ctx.OverlayTrial.IsExpired) { Notify(Loc.T("L'essai de 10 minutes est terminé : l'overlay demande PULSAR Premium (« Boutique et licence »).")); return; }
        _ctx.Overlay.Toggle();
    }

    private async Task ToggleGamingModeAsync()
    {
        // Même chaîne que dans le Gaming : explication et confirmation avant toute modification, restauration possible.
        var message = _ctx.GamingMode.LastSession is not null
            ? await _ctx.GamingMode.UndoAsync()
            : await _ctx.GamingMode.PrepareAsync(null);
        Notify(Loc.T(message));
    }

    /// <summary>Infobulle Windows (courte). Aucun effet si l'icône est déjà supprimée.</summary>
    public void Notify(string text)
    {
        if (_disposed) return;
        try { _icon.ShowBalloonTip(5000, "PULSAR", text, WinForms.ToolTipIcon.Info); }
        catch (Exception ex) { App.Log("Infobulle : " + ex.Message); }
    }

    /// <summary>Appelé quand la fenêtre se range dans la zone de notification : explique une seule fois pourquoi PULSAR est encore actif.</summary>
    public void OnWindowHidden()
    {
        var s = _ctx.Settings.Current;
        if (s.TrayHintShown) return;
        s.TrayHintShown = true;
        try { _ctx.Settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log("Réglages : " + ex.Message); }
        Notify(Loc.T("PULSAR continue en arrière-plan. Double-clic sur l'icône pour rouvrir la fenêtre, clic droit pour quitter complètement. Réglable dans Settings."));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _icon.Visible = false; // l'icône disparaît tout de suite (sinon elle reste fantôme jusqu'au survol de la souris)
            _icon.Dispose();
            _menu.Dispose();
        }
        catch (Exception ex) { App.Log("Fermeture (zone de notification) : " + ex.Message); }
    }

    /// <summary>Couleurs du menu : fond sombre de PULSAR, survol bleu nuit, bordure discrète.</summary>
    private sealed class DarkColors : WinForms.ProfessionalColorTable
    {
        private static readonly Drawing.Color Hover = Drawing.Color.FromArgb(22, 44, 66);
        private static readonly Drawing.Color Border = Drawing.Color.FromArgb(40, 56, 80);
        public override Drawing.Color ToolStripDropDownBackground => Bg;
        public override Drawing.Color MenuBorder => Border;
        public override Drawing.Color MenuItemBorder => Hover;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
        public override Drawing.Color MenuItemPressedGradientBegin => Hover;
        public override Drawing.Color MenuItemPressedGradientEnd => Hover;
        public override Drawing.Color ImageMarginGradientBegin => Bg;
        public override Drawing.Color ImageMarginGradientMiddle => Bg;
        public override Drawing.Color ImageMarginGradientEnd => Bg;
        public override Drawing.Color SeparatorDark => Border;
        public override Drawing.Color SeparatorLight => Border;
    }
}
