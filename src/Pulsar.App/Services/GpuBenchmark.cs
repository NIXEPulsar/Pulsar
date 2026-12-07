using System.Diagnostics;
using System.Runtime.InteropServices;
using Pulsar.Core.Benchmarks;

namespace Pulsar.App.Services;

/// <summary>
/// Benchmark graphique réel : une scène de calcul (compute shader Direct3D 11, fractale itérative) est exécutée image après image
/// sur le GPU ; chaque image est chronométrée jusqu'à la fin de son exécution (requête d'événement GPU). Aucun pourcentage
/// d'utilisation n'est transformé en score. Un adaptateur logiciel (WARP / Microsoft Basic Render) n'est jamais noté comme un GPU.
/// Appels COM directs (vtables) : aucune dépendance supplémentaire, aucun fichier de jeu touché.
/// </summary>
public sealed class GpuBenchmark : IDisposable
{
    public sealed record GpuInfo(string Name, long DedicatedVramBytes, bool IsSoftware, string FeatureLevel);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, uint driverType, IntPtr software, uint flags, IntPtr featureLevels, uint count,
        uint sdk, out IntPtr device, out uint featureLevel, out IntPtr context);
    [DllImport("d3dcompiler_47.dll", CharSet = CharSet.Ansi)]
    private static extern int D3DCompile(byte[] src, UIntPtr len, string? name, IntPtr defines, IntPtr include, string entry, string target,
        uint flags1, uint flags2, out IntPtr code, out IntPtr errors);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint ReleaseFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int QueryInterfaceFn(IntPtr self, ref Guid iid, out IntPtr obj);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr BlobPtrFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate UIntPtr BlobSizeFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateBufferFn(IntPtr dev, ref BufferDesc d, IntPtr init, out IntPtr buf);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateUavFn(IntPtr dev, IntPtr res, ref UavDesc d, out IntPtr uav);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateCsFn(IntPtr dev, IntPtr code, UIntPtr size, IntPtr link, out IntPtr cs);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateQueryFn(IntPtr dev, ref QueryDesc d, out IntPtr q);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void CsSetShaderFn(IntPtr ctx, IntPtr cs, IntPtr inst, uint n);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void CsSetUavsFn(IntPtr ctx, uint start, uint n, IntPtr[] uavs, uint[] counts);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void DispatchFn(IntPtr ctx, uint x, uint y, uint z);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void EndFn(IntPtr ctx, IntPtr asyncObj);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetDataFn(IntPtr ctx, IntPtr asyncObj, out int data, uint size, uint flags);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void FlushFn(IntPtr ctx);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetAdapterFn(IntPtr dxgiDevice, out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetDescFn(IntPtr adapter, out AdapterDesc d);

    [StructLayout(LayoutKind.Sequential)] private struct BufferDesc { public uint ByteWidth, Usage, BindFlags, CpuAccess, MiscFlags, StructureByteStride; }
    [StructLayout(LayoutKind.Sequential)] private struct UavDesc { public uint Format, ViewDimension, FirstElement, NumElements, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct QueryDesc { public uint Query, MiscFlags; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public long Luid;
    }

    private IntPtr _dev, _ctx;
    private readonly bool _allowSoftware;
    public GpuInfo? Info { get; private set; }

    /// <param name="allowSoftware">Réservé au banc d'essai de CI : autorise WARP pour valider la chaîne sans carte graphique.</param>
    public GpuBenchmark(bool allowSoftware = false) => _allowSoftware = allowSoftware;

    private static T Fn<T>(IntPtr obj, int index) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), index * IntPtr.Size));
    private static void Release(ref IntPtr p)
    {
        if (p != IntPtr.Zero) { Fn<ReleaseFn>(p, 2)(p); p = IntPtr.Zero; }
    }

    /// <summary>Crée le périphérique matériel. Retourne un message d'erreur précis, ou null si tout va bien.</summary>
    public string? Open()
    {
        try
        {
            var hr = D3D11CreateDevice(IntPtr.Zero, 1 /* HARDWARE */, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, out _dev, out var fl, out _ctx);
            if (hr < 0 && _allowSoftware) hr = D3D11CreateDevice(IntPtr.Zero, 5 /* WARP */, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, out _dev, out fl, out _ctx);
            if (hr < 0) return $"Aucun périphérique Direct3D 11 matériel disponible (code 0x{hr:X8}).";
            Info = ReadAdapter(fl);
            if (Info.IsSoftware && !_allowSoftware)
                return $"Seul un adaptateur logiciel est disponible ({Info.Name}) : un score GPU serait faux. Test non réalisé.";
            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException or COMException or MarshalDirectiveException)
        {
            return "Direct3D 11 indisponible : " + ex.Message;
        }
    }

    private GpuInfo ReadAdapter(uint featureLevel)
    {
        var iid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c"); // IDXGIDevice
        IntPtr dxgi = IntPtr.Zero, adapter = IntPtr.Zero;
        try
        {
            if (Fn<QueryInterfaceFn>(_dev, 0)(_dev, ref iid, out dxgi) < 0) return new GpuInfo("Adaptateur inconnu", 0, false, FL(featureLevel));
            if (Fn<GetAdapterFn>(dxgi, 7)(dxgi, out adapter) < 0) return new GpuInfo("Adaptateur inconnu", 0, false, FL(featureLevel));
            if (Fn<GetDescFn>(adapter, 8)(adapter, out var d) < 0) return new GpuInfo("Adaptateur inconnu", 0, false, FL(featureLevel));
            var soft = d.VendorId == 0x1414 || d.Description.Contains("Basic Render", StringComparison.OrdinalIgnoreCase) ||
                       d.Description.Contains("WARP", StringComparison.OrdinalIgnoreCase);
            return new GpuInfo(d.Description, (long)d.DedicatedVideoMemory.ToUInt64(), soft, FL(featureLevel));
        }
        finally { Release(ref dxgi); Release(ref adapter); }
    }

    private static string FL(uint f) => $"{(f >> 12) & 0xF}_{(f >> 8) & 0xF}";

    private static string Hlsl(GpuScene s) => $@"
RWByteAddressBuffer Out : register(u0);
[numthreads(16,16,1)]
void main(uint3 id : SV_DispatchThreadID)
{{
    if (id.x >= {s.Width} || id.y >= {s.Height}) return;
    float2 c = float2((id.x / {s.Width}.0 - 0.7) * 3.0, (id.y / {s.Height}.0 - 0.5) * 2.2);
    float2 z = float2(0, 0);
    uint i = 0;
    [loop] for (; i < {s.Iterations}; i++)
    {{
        z = float2(z.x * z.x - z.y * z.y, 2.0 * z.x * z.y) + c;
        if (dot(z, z) > 4.0) break;
    }}
    Out.Store((id.y * {s.Width} + id.x) * 4, i * 2654435761u);
}}";

    /// <summary>Exécute une scène pendant sa durée cible. Retourne null si la scène n'a pas pu être exécutée (raison dans <paramref name="error"/>).</summary>
    public GpuSceneResult? RunScene(GpuScene scene, CancellationToken ct, out string? error, Action<int, double>? progress = null)
    {
        error = null;
        if (_dev == IntPtr.Zero) { error = "Périphérique non ouvert."; return null; }
        IntPtr code = IntPtr.Zero, errs = IntPtr.Zero, cs = IntPtr.Zero, buf = IntPtr.Zero, uav = IntPtr.Zero, query = IntPtr.Zero;
        try
        {
            var src = System.Text.Encoding.ASCII.GetBytes(Hlsl(scene));
            var hr = D3DCompile(src, (UIntPtr)src.Length, null, IntPtr.Zero, IntPtr.Zero, "main", "cs_5_0", 1 << 15 /* OPTIMIZATION_LEVEL3 */, 0, out code, out errs);
            if (hr < 0)
            {
                var msg = errs != IntPtr.Zero ? Marshal.PtrToStringAnsi(Fn<BlobPtrFn>(errs, 3)(errs), (int)Fn<BlobSizeFn>(errs, 4)(errs).ToUInt32()) : "";
                error = "Compilation du shader impossible : " + msg.Trim();
                return null;
            }
            var codePtr = Fn<BlobPtrFn>(code, 3)(code);
            var codeSize = Fn<BlobSizeFn>(code, 4)(code);
            if (Fn<CreateCsFn>(_dev, 18)(_dev, codePtr, codeSize, IntPtr.Zero, out cs) < 0) { error = "Ce GPU ne gère pas les compute shaders (Direct3D 11, niveau 11_0 requis)."; return null; }

            var bd = new BufferDesc { ByteWidth = (uint)scene.BufferBytes, Usage = 0, BindFlags = 0x80 /* UAV */, MiscFlags = 0x20 /* RAW */ };
            if (Fn<CreateBufferFn>(_dev, 3)(_dev, ref bd, IntPtr.Zero, out buf) < 0) { error = $"Mémoire vidéo insuffisante pour la scène ({scene.BufferBytes / 1048576} Mo)."; return null; }
            var ud = new UavDesc { Format = 39 /* R32_TYPELESS */, ViewDimension = 1 /* BUFFER */, FirstElement = 0, NumElements = (uint)(scene.BufferBytes / 4), Flags = 1 /* RAW */ };
            if (Fn<CreateUavFn>(_dev, 8)(_dev, buf, ref ud, out uav) < 0) { error = "Vue de calcul impossible à créer."; return null; }
            var qd = new QueryDesc { Query = 0 /* EVENT */ };
            if (Fn<CreateQueryFn>(_dev, 24)(_dev, ref qd, out query) < 0) { error = "Requête de synchronisation GPU impossible."; return null; }

            Fn<CsSetShaderFn>(_ctx, 69)(_ctx, cs, IntPtr.Zero, 0);
            Fn<CsSetUavsFn>(_ctx, 68)(_ctx, 0, 1, new[] { uav }, new[] { 0xFFFFFFFFu });
            var dispatch = Fn<DispatchFn>(_ctx, 41);
            var end = Fn<EndFn>(_ctx, 28);
            var getData = Fn<GetDataFn>(_ctx, 29);
            var flush = Fn<FlushFn>(_ctx, 111);
            uint gx = (uint)((scene.Width + 15) / 16), gy = (uint)((scene.Height + 15) / 16);

            double OneFrame()
            {
                var t0 = Stopwatch.GetTimestamp();
                dispatch(_ctx, gx, gy, 1);
                end(_ctx, query);
                flush(_ctx);
                var spin = new SpinWait();
                while (getData(_ctx, query, out _, 4, 0) != 0) { ct.ThrowIfCancellationRequested(); spin.SpinOnce(-1); }
                return Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }

            OneFrame(); OneFrame(); // échauffement : compilation du pilote, montée en fréquence
            var frames = new List<double>();
            var sw = Stopwatch.StartNew();
            var limit = TimeSpan.FromSeconds(scene.TargetSeconds);
            while (sw.Elapsed < limit)
            {
                ct.ThrowIfCancellationRequested();
                frames.Add(OneFrame());
                if (frames.Count % 8 == 0) progress?.Invoke(frames.Count, sw.Elapsed.TotalSeconds / limit.TotalSeconds);
                if (frames[^1] > 4000) { error = "Une image prend plus de 4 s : ce GPU est trop lent pour cette scène."; break; }
            }
            if (frames.Count < 5) { error ??= "Trop peu d'images mesurées pour un résultat fiable."; return null; }
            return Summarize(scene, frames);
        }
        catch (Exception ex) when (ex is COMException or SEHException or AccessViolationException)
        {
            error = "Erreur du pilote graphique : " + ex.Message;
            return null;
        }
        finally { Release(ref query); Release(ref uav); Release(ref buf); Release(ref cs); Release(ref code); Release(ref errs); }
    }

    public static GpuSceneResult Summarize(GpuScene scene, IReadOnlyList<double> frameMs)
    {
        var sorted = frameMs.OrderBy(x => x).ToList();
        var median = sorted[sorted.Count / 2];
        var avg = frameMs.Average();
        // 1 % low : moyenne des FPS des 1 % d'images les plus lentes (au moins une image).
        var worst = sorted.AsEnumerable().Reverse().Take(Math.Max(1, (sorted.Count + 99) / 100)).ToList();
        return new GpuSceneResult(scene, frameMs.Count, 1000.0 / avg, 1000.0 / median, 1000.0 / worst.Average(), avg, sorted[^1], frameMs.ToList());
    }

    public void Dispose() { Release(ref _ctx); Release(ref _dev); }
}
