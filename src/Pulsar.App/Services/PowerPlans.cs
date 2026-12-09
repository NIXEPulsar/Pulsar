using System.Runtime.InteropServices;

namespace Pulsar.App.Services;

public sealed record PowerPlan(Guid Id, string Name, bool IsActive);

/// <summary>Plans d'alimentation via l'API Windows (powrprof.dll) : aucune commande externe, aucun droit administrateur.</summary>
public static class PowerPlans
{
    public static readonly Guid PowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid Ultimate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    private const uint AccessScheme = 16;

    [DllImport("powrprof.dll")] private static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr guid);
    [DllImport("powrprof.dll")] private static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
    [DllImport("powrprof.dll")] private static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, uint flags, uint index, ref Guid buffer, ref uint size);
    [DllImport("powrprof.dll")] private static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, IntPtr buffer, ref uint size);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }
    [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    public static Guid? GetActive()
    {
        if (PowerGetActiveScheme(IntPtr.Zero, out var ptr) != 0 || ptr == IntPtr.Zero) return null;
        try { return Marshal.PtrToStructure<Guid>(ptr); }
        finally { LocalFree(ptr); }
    }

    public static IReadOnlyList<PowerPlan> List()
    {
        var active = GetActive();
        var plans = new List<PowerPlan>();
        for (uint i = 0; i < 64; i++)
        {
            var id = Guid.Empty;
            uint size = (uint)Marshal.SizeOf<Guid>();
            if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, AccessScheme, i, ref id, ref size) != 0) break;
            plans.Add(new PowerPlan(id, FriendlyName(id), active == id));
        }
        return plans;
    }

    public static void SetActive(Guid id)
    {
        if (List().All(p => p.Id != id))
            throw new InvalidOperationException("Ce plan d'alimentation n'existe pas sur ce PC.");
        var copy = id;
        var rc = PowerSetActiveScheme(IntPtr.Zero, ref copy);
        if (rc != 0) throw new InvalidOperationException($"Windows a refusé le changement de plan (code {rc}).");
    }

    /// <summary>Vrai si le PC possède une batterie (portable) : un plan « performances » y réduit l'autonomie.</summary>
    /// <summary>Vrai si le PC fonctionne actuellement sur batterie (non branché).</summary>
    public static bool IsOnBattery() => GetSystemPowerStatus(out var s) && s.AcLineStatus == 0;

    public static bool HasBattery() => GetSystemPowerStatus(out var s) && (s.BatteryFlag & 128) == 0 && s.BatteryFlag != 255;

    private static string FriendlyName(Guid id)
    {
        uint size = 0;
        PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
        if (size == 0) return id.ToString();
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            return PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, buffer, ref size) == 0
                ? Marshal.PtrToStringUni(buffer) ?? id.ToString()
                : id.ToString();
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
