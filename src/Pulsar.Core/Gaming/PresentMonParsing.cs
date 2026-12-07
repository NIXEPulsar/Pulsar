using System.Globalization;
using System.Text;

namespace Pulsar.Core.Gaming;

/// <summary>
/// Lit le CSV de PresentMon (formats 1.x « MsBetweenPresents » et 2.x « FrameTime ») : les colonnes sont
/// repérées par leur nom dans l'en-tête, jamais par leur position.
/// </summary>
public sealed class PresentMonCsvParser
{
    private static readonly string[] FrameTimeColumns = { "FrameTime", "MsBetweenPresents" };
    private int _frameCol = -1;
    private int _droppedCol = -1;
    private int _appCol = -1;

    public bool HasHeader { get; private set; }

    /// <summary>Retourne true et le temps d'image (ms) si la ligne est une mesure valide.</summary>
    public bool TryParse(string line, out double frameTimeMs) => TryParse(line, out frameTimeMs, out _);

    /// <summary>Comme ci-dessus, avec le nom du programme (colonne « Application » ou « ProcessName ») s'il est présent.</summary>
    public bool TryParse(string line, out double frameTimeMs, out string? application)
    {
        frameTimeMs = 0;
        application = null;
        if (string.IsNullOrWhiteSpace(line)) return false;
        var cells = line.Split(',');

        if (!HasHeader)
        {
            for (var i = 0; i < cells.Length; i++)
            {
                var name = cells[i].Trim();
                if (_frameCol < 0 && FrameTimeColumns.Any(c => c.Equals(name, StringComparison.OrdinalIgnoreCase))) _frameCol = i;
                if (name.Equals("Dropped", StringComparison.OrdinalIgnoreCase)) _droppedCol = i;
                if (_appCol < 0 && (name.Equals("Application", StringComparison.OrdinalIgnoreCase) || name.Equals("ProcessName", StringComparison.OrdinalIgnoreCase))) _appCol = i;
            }
            if (_frameCol >= 0) HasHeader = true;
            return false; // la première ligne est l'en-tête
        }

        if (_frameCol >= cells.Length) return false;
        if (!double.TryParse(cells[_frameCol], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return false;
        if (!double.IsFinite(v) || v <= 0 || v > 10_000) return false; // valeurs absurdes écartées
        frameTimeMs = v;
        if (_appCol >= 0 && _appCol < cells.Length) application = cells[_appCol].Trim();
        return true;
    }
}

/// <summary>Fenêtre glissante des derniers temps d'image (par durée cumulée), pour des statistiques « en direct ».</summary>
public sealed class FrameWindow
{
    private readonly Queue<double> _frames = new();
    private readonly double _windowMs;
    private double _sum;

    public FrameWindow(double windowMs = 5000) => _windowMs = windowMs;

    public void Add(double frameTimeMs)
    {
        _frames.Enqueue(frameTimeMs);
        _sum += frameTimeMs;
        while (_sum > _windowMs && _frames.Count > 1) _sum -= _frames.Dequeue();
    }

    public int Count => _frames.Count;
    public void Clear() { _frames.Clear(); _sum = 0; }
    public FrameStatistics? Stats() => FrameStats.Compute(_frames.ToArray());
}

/// <summary>Lecture « tail » d'un fichier en cours d'écriture : ne rend que des lignes complètes.</summary>
public sealed class LineTail
{
    private readonly string _path;
    private long _offset;
    private string _remainder = "";

    public LineTail(string path) => _path = path;

    public IReadOnlyList<string> ReadNewLines()
    {
        if (!File.Exists(_path)) return Array.Empty<string>();
        using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (fs.Length < _offset) { _offset = 0; _remainder = ""; } // fichier recréé
        fs.Seek(_offset, SeekOrigin.Begin);
        var buffer = new byte[Math.Min(fs.Length - _offset, 4 * 1024 * 1024)];
        var read = fs.Read(buffer, 0, buffer.Length);
        _offset += read;
        var text = _remainder + Encoding.UTF8.GetString(buffer, 0, read);
        var parts = text.Split('\n');
        _remainder = parts[^1];
        return parts.Take(parts.Length - 1).Select(p => p.TrimEnd('\r')).ToList();
    }
}
