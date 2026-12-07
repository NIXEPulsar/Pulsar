using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Pulsar.App.Services;

/// <summary>
/// Source d'images de cadence connue pour valider la chaîne FPS sans jeu : une fenêtre Windows et une chaîne d'échange
/// DXGI réelle (pilote WARP logiciel, aucun GPU requis) qui présente exactement N images par seconde.
/// Lancée par « Pulsar.exe --present-test &lt;fps&gt; &lt;secondes&gt; » sous un autre nom d'exécutable, pour que
/// PresentMon puisse la distinguer de l'interface de PULSAR. Aucun jeu, aucune injection, aucun contournement.
/// </summary>
internal static class PresentTestWindow
{
    public const string Argument = "--present-test";
    public const string ExeName = "PulsarPresentTest.exe";

    [StructLayout(LayoutKind.Sequential)] private struct Rational { public uint Numerator, Denominator; }
    [StructLayout(LayoutKind.Sequential)] private struct ModeDesc { public uint Width, Height; public Rational Refresh; public uint Format, Scanline, Scaling; }
    [StructLayout(LayoutKind.Sequential)] private struct SampleDesc { public uint Count, Quality; }
    [StructLayout(LayoutKind.Sequential)]
    private struct SwapChainDesc
    {
        public ModeDesc BufferDesc; public SampleDesc Sample; public uint BufferUsage, BufferCount;
        public IntPtr OutputWindow; [MarshalAs(UnmanagedType.Bool)] public bool Windowed; public uint SwapEffect, Flags;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter, uint driverType, IntPtr software, uint flags, IntPtr levels, uint nLevels,
        uint sdkVersion, ref SwapChainDesc desc, out IntPtr swapChain, out IntPtr device, out uint level, out IntPtr context);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern bool PeekMessageW(out Msg m, IntPtr hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Msg m);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref Msg m);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string newFile, string existing, IntPtr security);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int PresentFn(IntPtr self, uint syncInterval, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint ReleaseFn(IntPtr self);

    /// <summary>Exécute la source d'images. Code de sortie : 0 = terminé, 2 = fenêtre ou périphérique graphique indisponible.</summary>
    public static int Run(double fps, double seconds)
    {
        if (fps < 1 || fps > 1000 || seconds < 1 || seconds > 300) return 2;
        var hwnd = CreateWindowExW(0, "Static", "PULSAR présentation de test", 0x10CF0000, 80, 80, 480, 320, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) { Console.Error.WriteLine("Fenêtre impossible : " + Marshal.GetLastWin32Error()); return 2; }

        var desc = new SwapChainDesc
        {
            BufferDesc = new ModeDesc { Width = 480, Height = 320, Refresh = new Rational { Numerator = 60, Denominator = 1 }, Format = 28 },
            Sample = new SampleDesc { Count = 1, Quality = 0 },
            BufferUsage = 0x20, BufferCount = 2, OutputWindow = hwnd, Windowed = true, SwapEffect = 4, // FLIP_DISCARD, comme la plupart des jeux récents
        };
        // Pilote WARP (5) : fonctionne sans carte graphique, y compris sur un serveur d'intégration continue.
        var hr = D3D11CreateDeviceAndSwapChain(IntPtr.Zero, 5, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, ref desc, out var swap, out var device, out _, out var ctx);
        if (hr < 0 || swap == IntPtr.Zero) { Console.Error.WriteLine($"Périphérique D3D11/WARP indisponible (HRESULT 0x{hr:X8})."); DestroyWindow(hwnd); return 2; }

        var vtable = Marshal.ReadIntPtr(swap);
        var present = Marshal.GetDelegateForFunctionPointer<PresentFn>(Marshal.ReadIntPtr(vtable, 8 * IntPtr.Size)); // IDXGISwapChain::Present
        timeBeginPeriod(1);

        var interval = Stopwatch.Frequency / fps;
        var clock = Stopwatch.StartNew();
        var next = (double)clock.ElapsedTicks;
        var end = seconds * Stopwatch.Frequency;
        long frames = 0;
        while (clock.ElapsedTicks < end)
        {
            while (PeekMessageW(out var m, IntPtr.Zero, 0, 0, 1)) { TranslateMessage(ref m); DispatchMessageW(ref m); }
            if (present(swap, 0, 0) < 0) break;
            frames++;
            next += interval;
            // Attente : sommeil pour l'essentiel, boucle courte pour la précision.
            while (true)
            {
                var left = (next - clock.ElapsedTicks) / Stopwatch.Frequency * 1000.0;
                if (left <= 0) break;
                if (left > 2) Thread.Sleep(1); else Thread.SpinWait(50);
            }
        }
        Console.WriteLine($"Images présentées : {frames} en {clock.Elapsed.TotalSeconds:0.00} s ({frames / clock.Elapsed.TotalSeconds:0.0} FPS produits).");
        foreach (var p in new[] { swap, device, ctx })
            if (p != IntPtr.Zero) Marshal.GetDelegateForFunctionPointer<ReleaseFn>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(p), 2 * IntPtr.Size))(p);
        DestroyWindow(hwnd);
        return 0;
    }

    /// <summary>Lance la source d'images sous le nom <see cref="ExeName"/> (lien physique, sinon copie) ; null si impossible.</summary>
    public static Process? Launch(double fps, double seconds, out string? error)
    {
        error = null;
        try
        {
            var self = Environment.ProcessPath ?? throw new InvalidOperationException("Chemin de PULSAR introuvable.");
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulsar", "fps");
            Directory.CreateDirectory(dir);
            var target = Path.Combine(dir, ExeName);
            try { if (File.Exists(target)) File.Delete(target); } catch (IOException) { }
            if (!CreateHardLinkW(target, self, IntPtr.Zero)) File.Copy(self, target, true);
            var psi = new ProcessStartInfo(target) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            psi.ArgumentList.Add(Argument); psi.ArgumentList.Add(fps.ToString(System.Globalization.CultureInfo.InvariantCulture));
            psi.ArgumentList.Add(seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return Process.Start(psi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            error = ex.Message;
            return null;
        }
    }
}
