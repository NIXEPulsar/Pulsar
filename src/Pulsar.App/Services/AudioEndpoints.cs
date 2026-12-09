using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using Pulsar.Core.Localization;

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
        try { return (int)Math.Round(_device.AudioMeterInformation.MasterPeakValue * 100); } catch (Exception ex) when (IsGone(ex)) { Fail(ex); return 0; }
    }

    // Un périphérique débranché ou un pilote qui répond mal ne doit jamais faire planter l'écran.
    private static bool IsGone(Exception ex) => ex is not (OutOfMemoryException or StackOverflowException);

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
