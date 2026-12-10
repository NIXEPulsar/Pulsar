using System.Runtime.InteropServices;

namespace Pulsar.App.Services;

/// <summary>
/// Filtre de couleur plein écran via l'API Windows « Magnification » (la même que la loupe : effet appliqué par Windows, rien n'est injecté dans les jeux).
/// L'effet disparaît quand PULSAR se ferme ; « Normal » le retire aussitôt.
/// </summary>
public sealed class ColorFilterService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MAGCOLOREFFECT { [MarshalAs(UnmanagedType.ByValArray, SizeConst = 25)] public float[] Transform; }
    [DllImport("Magnification.dll")] private static extern bool MagInitialize();
    [DllImport("Magnification.dll")] private static extern bool MagUninitialize();
    [DllImport("Magnification.dll")] private static extern bool MagSetFullscreenColorEffect(ref MAGCOLOREFFECT effect);

    private bool _initialized;
    public string? Error { get; private set; }

    /// <summary>Applique une matrice 5×5 (ligne = canal d'entrée R, V, B, A, décalage).</summary>
    public bool Apply(float[] matrix)
    {
        Error = null;
        try
        {
            if (!_initialized) { _initialized = MagInitialize(); if (!_initialized) { Error = "Windows refuse d'activer le filtre de couleur (API Magnification)."; return false; } }
            var e = new MAGCOLOREFFECT { Transform = matrix };
            if (!MagSetFullscreenColorEffect(ref e)) { Error = "Le filtre n'a pas pu être appliqué (code " + Marshal.GetLastWin32Error() + ")."; return false; }
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Error = "L'API de filtre de couleur n'est pas disponible sur ce Windows."; App.Log("Filtre de couleur : " + ex.Message); return false;
        }
    }

    public void Reset()
    {
        if (!_initialized) return;
        try { Apply(Identity); MagUninitialize(); } catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { }
        _initialized = false;
    }

    public static readonly float[] Identity = { 1, 0, 0, 0, 0,  0, 1, 0, 0, 0,  0, 0, 1, 0, 0,  0, 0, 0, 1, 0,  0, 0, 0, 0, 1 };

    /// <summary>Saturation s (1 = normal, 0 = gris) ; poids de luminance Rec. 709 approchés.</summary>
    public static float[] Saturation(float s)
    {
        float[] w = { 0.2126f, 0.7152f, 0.0722f };
        var m = (float[])Identity.Clone();
        for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++) m[i * 5 + j] = (i == j ? s : 0) + (1 - s) * w[i];
        return m;
    }

    public static float[] Contrast(float c)
    {
        var m = (float[])Identity.Clone();
        for (var i = 0; i < 3; i++) { m[i * 5 + i] = c; m[4 * 5 + i] = 0.5f * (1 - c); }
        return m;
    }

    public static float[] Tint(float r, float g, float b)
    {
        var m = (float[])Identity.Clone();
        m[0] = r; m[6] = g; m[12] = b;
        return m;
    }

    public static float[] Invert()
    {
        var m = (float[])Identity.Clone();
        for (var i = 0; i < 3; i++) { m[i * 5 + i] = -1; m[4 * 5 + i] = 1; }
        return m;
    }
}
