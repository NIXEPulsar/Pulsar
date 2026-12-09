using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Pulsar.App.Services;

/// <summary>Un micro ou un périphérique de sortie audio actif. Volume, coupure du son et niveau en direct : API officielle Windows Core Audio.</summary>
public sealed class AudioEndpoint : IDisposable
{
    private readonly MMDevice _device;

    public AudioEndpoint(MMDevice device, bool isInput, bool isDefault)
    {
        _device = device;
        IsInput = isInput;
        IsDefault = isDefault;
        Id = device.ID;
        Name = device.FriendlyName;
    }

    public string Id { get; }
    public string Name { get; }
    public bool IsInput { get; }
    public bool IsDefault { get; }

    /// <summary>Volume de 0 à 100, ou null si le périphérique ne répond plus (débranché).</summary>
    public int? Volume
    {
        get { try { return (int)Math.Round(_device.AudioEndpointVolume.MasterVolumeLevelScalar * 100); } catch (Exception ex) when (IsGone(ex)) { return null; } }
        set { if (value is { } v) { try { _device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(v, 0, 100) / 100f; } catch (Exception ex) when (IsGone(ex)) { } } }
    }

    public bool Muted
    {
        get { try { return _device.AudioEndpointVolume.Mute; } catch (Exception ex) when (IsGone(ex)) { return false; } }
        set { try { _device.AudioEndpointVolume.Mute = value; } catch (Exception ex) when (IsGone(ex)) { } }
    }

    /// <summary>Niveau sonore instantané de 0 à 100 (le micro ou le son en cours de lecture).</summary>
    public int Level()
    {
        try { return (int)Math.Round(_device.AudioMeterInformation.MasterPeakValue * 100); } catch (Exception ex) when (IsGone(ex)) { return 0; }
    }

    private static bool IsGone(Exception ex) => ex is COMException or InvalidOperationException or ObjectDisposedException;

    public void Dispose() { try { _device.Dispose(); } catch (Exception ex) when (IsGone(ex)) { } }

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
            catch (COMException) { /* aucun périphérique par défaut */ }
            foreach (var d in enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
                result.Add(new AudioEndpoint(d, inputs, d.ID == defaultId));
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            App.Log("Audio : lecture des périphériques impossible : " + ex.Message);
        }
        return result.OrderByDescending(e => e.IsDefault).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
