using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace PhoneMic;

internal sealed record OutputDevice(string Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>Lit le flux PCM reçu vers une sortie audio Windows (idéalement "CABLE Input").</summary>
internal sealed class AudioOutput : IDisposable
{
    private readonly object _gate = new();
    private readonly MMDeviceEnumerator _enumerator = new();
    private WasapiOut? _waveOut;
    private BufferedWaveProvider? _buffer;
    private WaveFormat? _format;
    private string? _deviceId;
    private readonly EchoCanceller _echo = new();

    /// <summary>Annulation d'écho (WebRTC AEC3) : retire du micro le son joué par le PC.</summary>
    public bool EchoCancellation { get => _echo.Enabled; set => _echo.SetEnabled(value); }

    public long OverflowCount { get; private set; }
    public string? ActiveDeviceName { get; private set; }
    public bool ActiveIsVirtualCable { get; private set; }
    public WaveFormat? StreamFormat => _format;

    public List<OutputDevice> GetDevices()
    {
        var list = new List<OutputDevice>();
        try
        {
            foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                try { list.Add(new OutputDevice(d.ID, d.FriendlyName)); }
                finally { d.Dispose(); }
            }
        }
        catch (Exception ex) { Log.Warn("Énumération des sorties impossible: " + ex.Message); }
        return list;
    }

    /// <summary>Choisit la sortie : appareil configuré, sinon "CABLE Input", sinon sortie par défaut.</summary>
    public string? ResolveDevice(string? preferredId)
    {
        var devices = GetDevices();
        if (!string.IsNullOrEmpty(preferredId) && devices.Any(d => d.Id == preferredId))
            return preferredId;
        var cable = devices.FirstOrDefault(d => d.Name.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase));
        if (cable != null) return cable.Id;
        try
        {
            using var def = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return def.ID;
        }
        catch { return devices.FirstOrDefault()?.Id; }
    }

    public void Start(string? deviceId, WaveFormat format)
    {
        lock (_gate)
        {
            _deviceId = deviceId;
            BuildLocked(format);
        }
    }

    public void SwitchDevice(string? deviceId)
    {
        lock (_gate)
        {
            _deviceId = deviceId;
            var fmt = _format ?? new WaveFormat(48000, 16, 1);
            BuildLocked(fmt);
        }
    }

    private void BuildLocked(WaveFormat format)
    {
        try
        {
            StopLocked();
            if (string.IsNullOrEmpty(_deviceId)) { Log.Warn("Aucune sortie audio disponible."); return; }
            using var device = _enumerator.GetDevice(_deviceId);
            if (device.State != DeviceState.Active) { Log.Warn("Sortie choisie inactive."); return; }

            _format = format;
            _buffer = new BufferedWaveProvider(format)
            {
                BufferDuration = TimeSpan.FromMilliseconds(600),
                DiscardOnBufferOverflow = true,
                ReadFully = true, // silence quand aucun paquet n'arrive
            };
            _waveOut = new WasapiOut(device, AudioClientShareMode.Shared, true, 80);
            _waveOut.Init(_buffer);
            _waveOut.Play();
            ActiveDeviceName = device.FriendlyName;
            ActiveIsVirtualCable = device.FriendlyName.Contains("CABLE Input", StringComparison.OrdinalIgnoreCase);
            Log.Info($"Sortie audio: {ActiveDeviceName} (micro virtuel={ActiveIsVirtualCable})");
        }
        catch (Exception ex)
        {
            Log.Error("Démarrage sortie audio impossible: " + ex.Message);
            ActiveDeviceName = null;
            ActiveIsVirtualCable = false;
        }
    }

    /// <summary>Ajoute des échantillons PCM reçus.</summary>
    public void Feed(byte[] data, int offset, int count, WaveFormat format)
    {
        lock (_gate)
        {
            if (_buffer == null || _waveOut == null)
            {
                BuildLocked(format);
                if (_buffer == null) return;
            }
            else if (_buffer.WaveFormat.SampleRate != format.SampleRate ||
                     _buffer.WaveFormat.Channels != format.Channels ||
                     _buffer.WaveFormat.BitsPerSample != format.BitsPerSample)
            {
                BuildLocked(format);
                if (_buffer == null) return;
            }

            if (_echo.Active && format.SampleRate == 48000 && format.Channels == 1 && format.BitsPerSample == 16)
            {
                data = _echo.Process(data, offset, count);
                offset = 0;
            }

            if (_buffer.BufferedBytes + count > _buffer.BufferLength)
                OverflowCount++;
            _buffer.AddSamples(data, offset, count);
        }
    }

    private void StopLocked()
    {
        try { _waveOut?.Stop(); } catch { }
        try { _waveOut?.Dispose(); } catch { }
        _waveOut = null;
        _buffer = null;
    }

    public void Dispose()
    {
        lock (_gate) StopLocked();
        try { _echo.Dispose(); } catch { }
        try { _enumerator.Dispose(); } catch { }
    }
}
