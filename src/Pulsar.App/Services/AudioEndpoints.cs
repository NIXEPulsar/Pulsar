using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using Pulsar.Core.Localization;

namespace Pulsar.App.Services;

/// <summary>Un micro ou un périphérique de sortie audio actif. Volume, coupure du son et niveau en direct : API officielle Windows Core Audio.</summary>
public sealed class AudioEndpoint : IDisposable
{
    private readonly MMDevice _device;
    private WasapiCapture? _capture;
    private float _peak;   // plus fort échantillon reçu depuis la dernière lecture (0 à 1)

    public AudioEndpoint(MMDevice device, bool isInput, bool isDefault)
    {
        _device = device;
        IsInput = isInput;
        IsDefault = isDefault;
        Id = device.ID;
        Name = SafeName(device);
    }

    // Certains pilotes (cartes son virtuelles, mélangeurs) renvoient un nom illisible : on ne laisse jamais cela bloquer la liste.
    private static string SafeName(MMDevice d)
    {
        try { var n = d.FriendlyName; if (!string.IsNullOrWhiteSpace(n)) return n; } catch (Exception) { /* pilote : nom illisible */ }
        try { var n = d.DeviceFriendlyName; if (!string.IsNullOrWhiteSpace(n)) return n; } catch (Exception) { /* idem */ }
        return Loc.T("Périphérique audio");
    }

    public string Id { get; }
    public string Name { get; }
    public bool IsInput { get; }
    public bool IsDefault { get; }

    /// <summary>Dernière erreur rencontrée avec ce périphérique (pilote qui refuse la lecture ou le réglage), pour l'afficher au lieu de la cacher.</summary>
    public string? Problem { get; private set; }
    private void Fail(Exception ex) => Problem = ex.GetType().Name + " : " + ex.Message;

    /// <summary>Volume de 0 à 100, ou null si le périphérique ne répond plus (débranché).</summary>
    public int? Volume
    {
        get { try { return (int)Math.Round(_device.AudioEndpointVolume.MasterVolumeLevelScalar * 100); } catch (Exception ex) when (IsGone(ex)) { Fail(ex); return null; } }
        set { if (value is { } v) { try { _device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(v, 0, 100) / 100f; Problem = null; } catch (Exception ex) when (IsGone(ex)) { Fail(ex); } } }
    }

    public bool Muted
    {
        get { try { return _device.AudioEndpointVolume.Mute; } catch (Exception ex) when (IsGone(ex)) { Fail(ex); return false; } }
        set { try { _device.AudioEndpointVolume.Mute = value; } catch (Exception ex) when (IsGone(ex)) { Fail(ex); } }
    }

    /// <summary>Niveau sonore instantané de 0 à 100 (le micro ou le son en cours de lecture).</summary>
    public int Level()
    {
        int meter = 0;
        try { meter = (int)Math.Round(_device.AudioMeterInformation.MasterPeakValue * 100); } catch (Exception ex) when (IsGone(ex)) { Fail(ex); }
        // Sur un micro, Windows ne fournit son compteur que si un programme écoute : le niveau vient alors de l'écoute ci-dessous.
        var heard = (int)Math.Round(Interlocked.Exchange(ref _peak, 0f) * 100);
        return Math.Max(meter, heard);
    }

    public bool Listening => _capture is not null;

    /// <summary>
    /// Écoute un micro pour mesurer son niveau en direct (Windows ne donne le niveau d'un micro que pendant une écoute). Le son n'est ni enregistré ni transmis :
    /// seul le plus fort échantillon de chaque paquet est gardé. Windows affiche son indicateur « micro utilisé » tant que c'est actif.
    /// </summary>
    public void SetListening(bool on)
    {
        if (!IsInput) return;
        try
        {
            if (on && _capture is null)
            {
                var c = new WasapiCapture(_device);
                c.DataAvailable += OnData;
                c.StartRecording();
                _capture = c;
            }
            else if (!on && _capture is { } cap)
            {
                _capture = null;
                cap.DataAvailable -= OnData;
                cap.StopRecording();
                cap.Dispose();
                Interlocked.Exchange(ref _peak, 0f);
            }
        }
        catch (Exception ex) when (IsGone(ex)) { Fail(ex); try { _capture?.Dispose(); } catch (Exception) { /* déjà arrêté */ } _capture = null; }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (sender is not WasapiCapture cap) return;
        var bits = cap.WaveFormat.BitsPerSample;
        float peak = 0;
        var b = e.Buffer;
        if (bits == 32) for (int i = 0; i + 3 < e.BytesRecorded; i += 4) peak = Math.Max(peak, Math.Abs(BitConverter.ToSingle(b, i)));
        else if (bits == 16) for (int i = 0; i + 1 < e.BytesRecorded; i += 2) peak = Math.Max(peak, Math.Abs(BitConverter.ToInt16(b, i)) / 32768f);
        else if (bits == 24) for (int i = 0; i + 2 < e.BytesRecorded; i += 3) peak = Math.Max(peak, Math.Abs(((sbyte)b[i + 2] << 16) | (b[i + 1] << 8) | b[i]) / 8388608f);
        float cur;
        do { cur = _peak; if (peak <= cur) return; } while (Interlocked.CompareExchange(ref _peak, peak, cur) != cur);
    }

    // Un périphérique débranché ou un pilote qui répond mal ne doit jamais faire planter l'écran.
    private static bool IsGone(Exception ex) => ex is not (OutOfMemoryException or StackOverflowException);

    public void Dispose() { SetListening(false); try { _device.Dispose(); } catch (Exception ex) when (IsGone(ex)) { } }

    /// <summary>Tous les périphériques actifs d'un sens (micros ou sorties), le périphérique par défaut en premier.</summary>
    public static List<AudioEndpoint> List(bool inputs)
    {
        var result = new List<AudioEndpoint>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var flow = inputs ? DataFlow.Capture : DataFlow.Render;
            string? defaultId = null;
            try { using var d = enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia); defaultId = d.ID; }
            catch (Exception) { /* aucun périphérique par défaut */ }
            foreach (var d in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                try { result.Add(new AudioEndpoint(d, inputs, d.ID == defaultId)); }
                catch (Exception ex) { App.Log("Audio : un périphérique est ignoré : " + ex.Message); try { d.Dispose(); } catch (Exception) { /* déjà libéré */ } }
            }
        }
        catch (Exception ex)
        {
            App.Log("Audio : lecture des périphériques impossible : " + ex.Message);
        }
        return result.OrderByDescending(e => e.IsDefault).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
