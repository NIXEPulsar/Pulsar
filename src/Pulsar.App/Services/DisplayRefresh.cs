using System.Runtime.InteropServices;
using System.Text.Json;
using Pulsar.Core.Analysis;
using Pulsar.Core.Optimization;

namespace Pulsar.App.Services;

public sealed record RefreshInfo(int Current, int? Max);

/// <summary>Lecture et réglage de la fréquence d'affichage (écran principal) par l'API Windows : seuls les modes proposés par le pilote sont utilisés.</summary>
public static class DisplayRefresh
{
    private const int EnumCurrent = -1;
    private const uint DmDisplayFrequency = 0x400000;
    private const uint CdsUpdateRegistry = 1, CdsTest = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency, dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettingsW(string? device, int mode, ref DevMode dm);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int ChangeDisplaySettingsExW(string? device, ref DevMode dm, IntPtr hwnd, uint flags, IntPtr lParam);

    private static DevMode New() => new() { dmDeviceName = "", dmFormName = "", dmSize = (ushort)Marshal.SizeOf<DevMode>() };

    private static bool TryCurrent(out DevMode dm)
    {
        dm = New();
        return EnumDisplaySettingsW(null, EnumCurrent, ref dm) && dm.dmDisplayFrequency > 1;
    }

    private static DisplayMode ToMode(DevMode d) => new((int)d.dmPelsWidth, (int)d.dmPelsHeight, (int)d.dmBitsPerPel, (int)d.dmDisplayFrequency, (d.dmDisplayFlags & 2) != 0);

    /// <summary>Fréquence actuelle et maximale (même résolution) de l'écran principal, ou null si Windows ne les donne pas.</summary>
    public static RefreshInfo? Read()
    {
        if (!TryCurrent(out var cur)) return null;
        var modes = new List<DisplayMode>();
        for (var i = 0; i < 4000; i++)
        {
            var m = New();
            if (!EnumDisplaySettingsW(null, i, ref m)) break;
            modes.Add(ToMode(m));
        }
        return new RefreshInfo((int)cur.dmDisplayFrequency, DisplayModes.MaxHzFor(ToMode(cur), modes));
    }

    /// <summary>Applique une fréquence : le mode est d'abord testé (CDS_TEST), puis enregistré.</summary>
    public static bool TrySet(int hz)
    {
        if (!TryCurrent(out var dm)) return false;
        dm.dmDisplayFrequency = (uint)hz;
        dm.dmFields = DmDisplayFrequency;
        if (ChangeDisplaySettingsExW(null, ref dm, IntPtr.Zero, CdsTest, IntPtr.Zero) != 0) return false;
        return ChangeDisplaySettingsExW(null, ref dm, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero) == 0;
    }
}

/// <summary>Passe l'écran principal à sa fréquence maximale. Réversible : la fréquence d'origine est sauvegardée.</summary>
public sealed class DisplayRefreshOptimization : IOptimization
{
    private sealed record Backup(int Hz);

    public string Id => "display.refresh-rate";
    public string Title => "Écran : fréquence d'affichage maximale";
    public string Description => "Règle l'écran principal sur la fréquence maximale que son pilote propose à la résolution actuelle.";
    public string Consequences => "L'écran change de fréquence : il peut devenir noir une ou deux secondes. Aucune résolution ni couleur n'est modifiée. Si l'image est instable, remettez l'ancienne fréquence dans Security & Recovery ou dans les paramètres d'affichage de Windows.";
    public string Justification => "Fonction Windows officielle de changement de mode d'affichage ; seule la fréquence d'un mode listé par le pilote est utilisée, après un test préalable du mode.";
    public bool RequiresAdministrator => false;
    public bool IsReversible => true;

    public Task<InspectionResult> InspectAsync(CancellationToken ct)
    {
        if (DisplayRefresh.Read() is not { } r || r.Max is not { } max)
            return Task.FromResult(InspectionResult.NotNeeded("Windows ne donne pas les fréquences de cet écran."));
        return Task.FromResult(max >= r.Current + FpsAdvisor.MinRefreshGainHz
            ? InspectionResult.Recommended($"L'écran est sur {r.Current} Hz alors qu'il peut afficher {max} Hz.")
            : InspectionResult.Applied($"L'écran est déjà sur {r.Current} Hz (maximum : {max} Hz)."));
    }

    public Task<string> CaptureBackupAsync(CancellationToken ct)
    {
        if (DisplayRefresh.Read() is not { } r) throw new InvalidOperationException("Fréquence de l'écran illisible : aucune modification.");
        return Task.FromResult(JsonSerializer.Serialize(new Backup(r.Current)));
    }

    public Task ApplyAsync(CancellationToken ct)
    {
        if (DisplayRefresh.Read() is not { Max: { } max } || !DisplayRefresh.TrySet(max))
            throw new InvalidOperationException("Windows a refusé le changement de fréquence de l'écran.");
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync(CancellationToken ct) =>
        Task.FromResult(DisplayRefresh.Read() is { Max: { } max } r && r.Current >= max);

    public Task RestoreAsync(string backup, CancellationToken ct)
    {
        var b = JsonSerializer.Deserialize<Backup>(backup) ?? throw new InvalidOperationException("Sauvegarde illisible.");
        if (!DisplayRefresh.TrySet(b.Hz)) throw new InvalidOperationException("Windows a refusé de remettre l'ancienne fréquence.");
        return Task.CompletedTask;
    }
}
