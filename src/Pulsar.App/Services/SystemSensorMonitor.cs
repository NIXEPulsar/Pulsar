using System.Runtime.InteropServices;
using LibreHardwareMonitor.Hardware;
using Pulsar.Core.Models;
using SensorValue = Pulsar.Core.Models.SensorValue;

namespace Pulsar.App.Services;

/// <summary>
/// Capteurs en temps réel : charge CPU et RAM par l'API Windows (toujours disponibles, sans droits particuliers),
/// températures / fréquences / puissance / GPU par LibreHardwareMonitor quand le pilote de capteurs répond.
/// Ce que les capteurs ne fournissent pas reste « Non disponible ».
/// </summary>
public sealed class SystemSensorMonitor : ISensorMonitor
{
    private Computer? _computer;
    private bool _opened;
    private ulong _lastIdle, _lastTotal;
    private bool _hasPrevious, _loggedCpu, _sysTimesOk;
    private int _cpuFails, _sysTimesErr;

    /// <summary>Explication à afficher quand la bibliothèque de capteurs n'est pas utilisable.</summary>
    public string? Note { get; private set; }

    /// <summary>
    /// L'ouverture de la bibliothèque (chargement du pilote de capteurs) peut prendre plusieurs secondes :
    /// elle est faite à la première mesure, sur le thread de mesure, jamais sur le thread de l'interface.
    /// </summary>
    private void EnsureOpen()
    {
        if (_opened) return;
        _opened = true;
        try
        {
            var computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsStorageEnabled = true, IsMotherboardEnabled = true };
            computer.Open();
            _computer = computer;
        }
        catch (Exception ex)
        {
            // Le chargement d'un pilote tiers peut échouer de multiples façons : on journalise et on continue
            // avec les seules données Windows plutôt que de bloquer l'application.
            App.Log("Bibliothèque de capteurs indisponible : " + ex);
            Note = "Capteurs matériels indisponibles (" + ex.GetType().Name + ").";
            _computer = null;
        }
    }

    public SensorSnapshot Read()
    {
        EnsureOpen();
        var now = DateTimeOffset.Now;
        var cpuLoad = ReadCpuLoad();
        var (ramUsed, ramAvailable) = ReadRam();

        // Charge CPU et RAM : API Windows, instantanées. Les capteurs matériels (températures, GPU…) sont lus par une boucle
        // séparée : si un pilote de capteur se bloque, la charge CPU et la RAM restent en temps réel.
        StartHardwareLoop();
        var h = _hw ?? new Hw();
        var lhmCpuLoad = h.LhmCpuLoad;
        var cpuTemp = h.CpuTemp; var cpuFreq = h.CpuFreq; var cpuPower = h.CpuPower;
        var gpuLoad = h.GpuLoad; var gpuTemp = h.GpuTemp; var gpuFreq = h.GpuFreq; var gpuPower = h.GpuPower; var vramUsed = h.VramUsed;
        var storage = h.Storage; var fans = h.Fans;

        if (_computer is not null && cpuLoad.Value is null && lhmCpuLoad.Value is not null) cpuLoad = lhmCpuLoad;
        if (!_loggedCpu && cpuLoad.Value is null && ++_cpuFails == 5)
        {
            _loggedCpu = true;
            App.Log($"Charge CPU indisponible : GetSystemTimes={_sysTimesOk} (erreur {_sysTimesErr}), capteur LHM={lhmCpuLoad.Value}");
        }
        return new SensorSnapshot(now,
            cpuLoad, cpuTemp, cpuFreq, cpuPower,
            gpuLoad, gpuTemp, gpuFreq, gpuPower,
            ramUsed, ramAvailable, vramUsed, storage, fans);
    }

    /// <summary>Dernier relevé matériel (LibreHardwareMonitor), mis à jour par la boucle dédiée.</summary>
    private sealed class Hw
    {
        public SensorValue LhmCpuLoad = SensorValue.Unavailable("%"), CpuTemp = SensorValue.Unavailable("°C"), CpuFreq = SensorValue.Unavailable("MHz"),
            CpuPower = SensorValue.Unavailable("W"), GpuLoad = SensorValue.Unavailable("%"), GpuTemp = SensorValue.Unavailable("°C"),
            GpuFreq = SensorValue.Unavailable("MHz"), GpuPower = SensorValue.Unavailable("W"), VramUsed = SensorValue.Unavailable("B");
        public List<StorageReading> Storage = new();
        public List<FanReading> Fans = new();
    }

    private volatile Hw? _hw;
    private Task? _hwLoop;
    private volatile bool _stopped;

    private void StartHardwareLoop()
    {
        if (_hwLoop is not null || _computer is null) return;
        _hwLoop = Task.Run(async () =>
        {
            var slow = false;
            while (!_stopped)
            {
                var t0 = Environment.TickCount64;
                try { _hw = ReadHardware(); }
                catch (Exception ex) { App.Log("Lecture capteurs matériels : " + ex.Message); }
                var took = Environment.TickCount64 - t0;
                if (took > 3000 && !slow) { slow = true; App.Log($"Lecture des capteurs matériels lente : {took} ms (la charge CPU et la RAM restent en temps réel)."); }
                for (var i = 0; i < 10 && !_stopped; i++) await Task.Delay(100).ConfigureAwait(false);
            }
        });
    }

    private Hw ReadHardware()
    {
        var h = new Hw();
        var lhmCpuLoad = h.LhmCpuLoad; var cpuTemp = h.CpuTemp; var cpuFreq = h.CpuFreq; var cpuPower = h.CpuPower;
        var gpuLoad = h.GpuLoad; var gpuTemp = h.GpuTemp; var gpuFreq = h.GpuFreq; var gpuPower = h.GpuPower; var vramUsed = h.VramUsed;
        var storage = h.Storage; var fans = h.Fans;

        if (_computer is not null)
        {
            foreach (var hw in _computer.Hardware)
            {
                try
                {
                    UpdateAll(hw);
                    foreach (var f in AllSensors(hw).Where(x => x.SensorType == SensorType.Fan))
                    {
                        var rpm = SensorValue.Checked(f.Value, "tr/min", 1, 20000); // 0 tr/min = arrêté ou non câblé : non affiché
                        if (rpm.Value is not null) fans.Add(new FanReading($"{hw.Name} – {f.Name}", rpm));
                    }
                    switch (hw.HardwareType)
                    {
                        case HardwareType.Cpu:
                            ReadCpu(hw, ref cpuTemp, ref cpuFreq, ref cpuPower);
                            lhmCpuLoad = SensorValue.Checked(Pick(hw, SensorType.Load, "CPU Total"), "%", 0, 100.5);
                            break;
                        case HardwareType.Storage:
                            var t = Pick(hw, SensorType.Temperature, "Temperature", "Composite");
                            storage.Add(new StorageReading(hw.Name, SensorValue.Checked(t, "°C", MinTemp, MaxTemp)));
                            break;
                    }
                }
                catch (Exception ex)
                {
                    App.Log($"Lecture capteurs {hw.Name} : {ex.Message}");
                }
            }

            var gpu = _computer.Hardware
                .Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
                .OrderBy(h => h.HardwareType == HardwareType.GpuIntel ? 1 : 0) // carte dédiée avant GPU intégré
                .FirstOrDefault();
            if (gpu is not null)
            {
                gpuLoad = SensorValue.Checked(Pick(gpu, SensorType.Load, "GPU Core"), "%", 0, 100.5);
                gpuTemp = SensorValue.Checked(Pick(gpu, SensorType.Temperature, "GPU Core"), "°C", MinTemp, MaxTemp);
                gpuFreq = SensorValue.Checked(Pick(gpu, SensorType.Clock, "GPU Core"), "MHz", MinFreq, MaxFreq);
                gpuPower = SensorValue.Checked(Pick(gpu, SensorType.Power, "GPU Package", "GPU Power", "Package"), "W", 0, MaxPower);
                var vram = Pick(gpu, SensorType.SmallData, "GPU Memory Used");
                vramUsed = SensorValue.Checked(vram * 1024.0 * 1024.0, "B", 0, 1e13);
            }
        }

        h.LhmCpuLoad = lhmCpuLoad; h.CpuTemp = cpuTemp; h.CpuFreq = cpuFreq; h.CpuPower = cpuPower;
        h.GpuLoad = gpuLoad; h.GpuTemp = gpuTemp; h.GpuFreq = gpuFreq; h.GpuPower = gpuPower; h.VramUsed = vramUsed;
        return h;
    }

    // ---------- Charge CPU et RAM (API Windows) ----------

    private SensorValue ReadCpuLoad()
    {
        _sysTimesOk = NativeMethods.GetSystemTimes(out var idle, out var kernel, out var user);
        if (!_sysTimesOk)
        {
            _sysTimesErr = Marshal.GetLastWin32Error();
            return SensorValue.Unavailable("%");
        }

        var idleNow = idle.Value;
        var totalNow = kernel.Value + user.Value; // le temps noyau inclut le temps d'inactivité
        var result = SensorValue.Unavailable("%");
        if (_hasPrevious && totalNow > _lastTotal)
        {
            var total = totalNow - _lastTotal;
            var busy = total - (idleNow - _lastIdle);
            result = new SensorValue(Math.Clamp(busy * 100.0 / total, 0, 100), "%");
        }
        _lastIdle = idleNow;
        _lastTotal = totalNow;
        _hasPrevious = true;
        return result;
    }

    private static (SensorValue Used, SensorValue Available) ReadRam()
    {
        var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        if (!NativeMethods.GlobalMemoryStatusEx(ref mem))
            return (SensorValue.Unavailable("B"), SensorValue.Unavailable("B"));
        return (new SensorValue(mem.ullTotalPhys - mem.ullAvailPhys, "B"), new SensorValue(mem.ullAvailPhys, "B"));
    }

    // ---------- LibreHardwareMonitor ----------

    private static void ReadCpu(IHardware cpu, ref SensorValue temp, ref SensorValue freq, ref SensorValue power)
    {
        var sensors = AllSensors(cpu).Where(Finite).ToList();

        var temps = sensors.Where(s => s.SensorType == SensorType.Temperature).ToList();
        var chosen = temps.FirstOrDefault(s => Has(s, "Package") || Has(s, "Tctl") || Has(s, "Tdie"))
                     ?? temps.FirstOrDefault(s => Has(s, "Average"));
        if (chosen?.Value is { } tv) temp = SensorValue.Checked(tv, "°C", MinTemp, MaxTemp);
        else if (temps.Count > 0) temp = SensorValue.Checked(temps.Max(s => s.Value!.Value), "°C", MinTemp, MaxTemp);

        var clocks = sensors.Where(s => s.SensorType == SensorType.Clock && s.Name.StartsWith("Core #", StringComparison.OrdinalIgnoreCase)).ToList();
        if (clocks.Count > 0) freq = SensorValue.Checked(clocks.Average(s => s.Value!.Value), "MHz", MinFreq, MaxFreq);

        var pw = sensors.FirstOrDefault(s => s.SensorType == SensorType.Power && (Has(s, "Package") || Has(s, "CPU")));
        if (pw?.Value is { } pv) power = SensorValue.Checked(pv, "W", 0, MaxPower);
    }

    // Plages plausibles : au-delà, la valeur est rejetée (« Non disponible »).
    private const double MinTemp = 1, MaxTemp = 125, MinFreq = 100, MaxFreq = 10_000, MaxPower = 1_500;

    private static bool Finite(ISensor s) => s.Value is { } v && float.IsFinite(v);

    private static bool Has(ISensor s, string part) => s.Name.Contains(part, StringComparison.OrdinalIgnoreCase);

    private static void UpdateAll(IHardware hw)
    {
        hw.Update();
        foreach (var sub in hw.SubHardware) UpdateAll(sub);
    }

    private static IEnumerable<ISensor> AllSensors(IHardware hw)
    {
        foreach (var s in hw.Sensors) yield return s;
        foreach (var sub in hw.SubHardware)
            foreach (var s in AllSensors(sub)) yield return s;
    }

    /// <summary>Premier capteur du type demandé dont le nom contient l'un des motifs, sinon le premier du type.</summary>
    private static float? Pick(IHardware hw, SensorType type, params string[] preferredNames)
    {
        var candidates = AllSensors(hw).Where(s => s.SensorType == type && Finite(s)).ToList();
        foreach (var name in preferredNames)
        {
            var match = candidates.FirstOrDefault(s => Has(s, name));
            if (match is not null) return match.Value;
        }
        return candidates.FirstOrDefault()?.Value;
    }

    private static SensorValue Make(float? value, string unit) =>
        value.HasValue ? new SensorValue(value.Value, unit) : SensorValue.Unavailable(unit);

    public void Dispose()
    {
        _stopped = true;
        // Ne jamais fermer la bibliothèque pendant qu'une lecture matérielle est en cours : cela peut bloquer la fermeture de PULSAR.
        try
        {
            if (_hwLoop is not null && !_hwLoop.Wait(TimeSpan.FromSeconds(3)))
            {
                App.Log("Fermeture capteurs : lecture matérielle encore en cours, fermeture de la bibliothèque abandonnée (le processus se termine).");
                return;
            }
        }
        catch (AggregateException) { }
        try { _computer?.Close(); }
        catch (Exception ex) { App.Log("Fermeture capteurs : " + ex.Message); }
    }
}
