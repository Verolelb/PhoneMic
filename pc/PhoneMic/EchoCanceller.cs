using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace PhoneMic;

/// <summary>
/// Annulation d'écho (WebRTC AEC3) côté PC : retire du son du téléphone
/// ce que les haut-parleurs du PC jouent (la voix de l'assistant, la musique…).
/// Le son joué par le PC (sortie par défaut) sert de référence.
/// </summary>
internal sealed class EchoCanceller : IDisposable
{
    private const int Rate = 48000;
    private const int Frame = 480; // 10 ms à 48 kHz
    private const string Lib = "webrtc-apm";

    private readonly object _gate = new();
    private IntPtr _apm, _apmCfg, _capCfg, _capOutCfg, _revCfg, _revOutCfg;
    private IntPtr _inPtr, _outPtr, _revInPtr, _revOutPtr;
    private IntPtr _inArr, _outArr, _revInArr, _revOutArr;
    private bool _apmReady;
    private bool _disposed;

    private WasapiLoopbackCapture? _loopback;
    private int _loopbackBits;
    private bool _loopbackFloat;

    // Tampons « capture » (téléphone) : entrée 16 bits et sortie 16 bits
    private readonly Queue<short> _inQueue = new();
    private readonly Queue<short> _outQueue = new();
    private readonly float[] _tmpFrame = new float[Frame];
    private DateTime _lastProcess = DateTime.MinValue;

    // Conversion de la référence (sortie du PC) vers 48 kHz mono
    private float[] _rsBuf = new float[8192];
    private int _rsLen;
    private double _rsIndex;

    public bool Active { get { lock (_gate) return _apmReady; } }
    public bool Enabled { get; private set; }

    static EchoCanceller()
    {
        try
        {
            NativeLibrary.SetDllImportResolver(typeof(EchoCanceller).Assembly, (name, asm, path) =>
            {
                if (name != Lib) return IntPtr.Zero;
                foreach (var dir in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(Environment.ProcessPath) })
                {
                    if (string.IsNullOrEmpty(dir)) continue;
                    var candidate = Path.Combine(dir, "webrtc-apm.dll");
                    if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var h)) return h;
                }
                return NativeLibrary.TryLoad("webrtc-apm.dll", asm, path, out var h2) ? h2 : IntPtr.Zero;
            });
        }
        catch { }
    }

    /// <summary>Active ou coupe l'annulation d'écho. Ne lève jamais d'exception.</summary>
    public void SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed || enabled == Enabled) return;
            Enabled = enabled;
            if (enabled) StartLocked();
            else StopLocked();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            Enabled = false;
            StopLocked();
        }
    }

    // ---------- Cycle de vie ----------

    private void StartLocked()
    {
        StopLocked();
        try
        {
            _apm = webrtc_apm_create();
            if (_apm == IntPtr.Zero) throw new InvalidOperationException("webrtc_apm_create a échoué");
            _apmCfg = webrtc_apm_config_create();
            webrtc_apm_config_set_echo_canceller(_apmCfg, 1, 0); // AEC3, mode ordinateur
            webrtc_apm_config_set_noise_suppression(_apmCfg, 0, 0);
            webrtc_apm_config_set_gain_controller1(_apmCfg, 0, 1, -3, 9, 0);
            webrtc_apm_config_set_gain_controller2(_apmCfg, 0);
            webrtc_apm_config_set_high_pass_filter(_apmCfg, 0);
            webrtc_apm_config_set_pipeline(_apmCfg, Rate, 0, 0, 0);
            int err = webrtc_apm_apply_config(_apm, _apmCfg);
            if (err != 0) throw new InvalidOperationException($"apply_config: {err}");

            _capCfg = webrtc_apm_stream_config_create(Rate, (UIntPtr)1);
            _capOutCfg = webrtc_apm_stream_config_create(Rate, (UIntPtr)1);
            _revCfg = webrtc_apm_stream_config_create(Rate, (UIntPtr)1);
            _revOutCfg = webrtc_apm_stream_config_create(Rate, (UIntPtr)1);
            err = webrtc_apm_initialize(_apm);
            if (err != 0) throw new InvalidOperationException($"initialize: {err}");
            webrtc_apm_set_stream_delay_ms(_apm, 80);

            _inPtr = Marshal.AllocHGlobal(Frame * sizeof(float));
            _outPtr = Marshal.AllocHGlobal(Frame * sizeof(float));
            _revInPtr = Marshal.AllocHGlobal(Frame * sizeof(float));
            _revOutPtr = Marshal.AllocHGlobal(Frame * sizeof(float));
            _inArr = Marshal.AllocHGlobal(IntPtr.Size);
            _outArr = Marshal.AllocHGlobal(IntPtr.Size);
            _revInArr = Marshal.AllocHGlobal(IntPtr.Size);
            _revOutArr = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(_inArr, _inPtr);
            Marshal.WriteIntPtr(_outArr, _outPtr);
            Marshal.WriteIntPtr(_revInArr, _revInPtr);
            Marshal.WriteIntPtr(_revOutArr, _revOutPtr);

            _inQueue.Clear();
            _outQueue.Clear();
            _rsLen = 0;
            _rsIndex = 0;
            _apmReady = true;
            Log.Info("Réduction d'écho active (WebRTC AEC3)");
        }
        catch (Exception ex)
        {
            Log.Warn("Réduction d'écho indisponible: " + ex.Message);
            FreeApmLocked();
            _apmReady = false;
            return;
        }

        StartLoopbackLocked();
    }

    private void StopLocked()
    {
        try { _loopback?.StopRecording(); } catch { }
        try { _loopback?.Dispose(); } catch { }
        _loopback = null;
        if (_apmReady) Log.Info("Réduction d'écho coupée");
        _apmReady = false;
        FreeApmLocked();
        _inQueue.Clear();
        _outQueue.Clear();
        _rsLen = 0;
        _rsIndex = 0;
    }

    private void FreeApmLocked()
    {
        foreach (var p in new[] { _inPtr, _outPtr, _revInPtr, _revOutPtr, _inArr, _outArr, _revInArr, _revOutArr })
            if (p != IntPtr.Zero) { try { Marshal.FreeHGlobal(p); } catch { } }
        _inPtr = _outPtr = _revInPtr = _revOutPtr = _inArr = _outArr = _revInArr = _revOutArr = IntPtr.Zero;

        foreach (var p in new[] { _capCfg, _capOutCfg, _revCfg, _revOutCfg })
            if (p != IntPtr.Zero) { try { webrtc_apm_stream_config_destroy(p); } catch { } }
        _capCfg = _capOutCfg = _revCfg = _revOutCfg = IntPtr.Zero;

        if (_apmCfg != IntPtr.Zero) { try { webrtc_apm_config_destroy(_apmCfg); } catch { } _apmCfg = IntPtr.Zero; }
        if (_apm != IntPtr.Zero) { try { webrtc_apm_destroy(_apm); } catch { } _apm = IntPtr.Zero; }
    }

    // ---------- Référence : ce que le PC joue sur les haut-parleurs ----------

    private void StartLoopbackLocked()
    {
        try
        {
            _loopback = new WasapiLoopbackCapture();
            var fmt = _loopback.WaveFormat;
            _loopbackFloat = fmt.BitsPerSample == 32 && fmt.Encoding == WaveFormatEncoding.IeeeFloat;
            _loopbackBits = fmt.BitsPerSample;
            _loopback.DataAvailable += OnLoopbackData;
            _loopback.RecordingStopped += (s, e) =>
            {
                if (e.Exception != null) Log.Warn("Référence audio arrêtée: " + e.Exception.Message);
            };
            _loopback.StartRecording();
            Log.Info($"Référence audio: sortie par défaut {fmt.SampleRate}Hz {fmt.Channels}ch {fmt.BitsPerSample}bit");
        }
        catch (Exception ex)
        {
            Log.Warn("Capture de la sortie par défaut impossible: " + ex.Message);
            try { _loopback?.Dispose(); } catch { }
            _loopback = null;
            // L'annulation d'écho reste active, mais sans référence elle ne peut rien retirer.
        }
    }

    private void OnLoopbackData(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;
        var cap = _loopback;
        if (cap == null) return;
        var fmt = cap.WaveFormat;
        int channels = fmt.Channels;
        int bytesPerSample = fmt.BitsPerSample / 8;
        if (channels < 1 || bytesPerSample < 2) return;
        int frames = e.BytesRecorded / (bytesPerSample * channels);

        lock (_gate)
        {
            if (!_apmReady) return;
            for (int i = 0; i < frames; i++)
            {
                float sum = 0;
                for (int ch = 0; ch < channels; ch++)
                {
                    int off = (i * channels + ch) * bytesPerSample;
                    if (_loopbackFloat)
                        sum += BitConverter.ToSingle(e.Buffer, off);
                    else if (bytesPerSample == 2)
                        sum += BitConverter.ToInt16(e.Buffer, off) / 32768f;
                    else
                        sum += (e.Buffer[off] | (e.Buffer[off + 1] << 8) | ((sbyte)e.Buffer[off + 2] << 16)) / 8388608f;
                }
                PushReferenceSampleLocked(sum / channels, fmt.SampleRate);
            }
        }
    }

    /// <summary>Convertit la référence en 48 kHz mono et l'envoie à AEC3 par blocs de 10 ms.</summary>
    private void PushReferenceSampleLocked(float sample, int srcRate)
    {
        if (_rsLen >= _rsBuf.Length - 1) ShiftResampleBufferLocked(0);
        _rsBuf[_rsLen++] = sample;
        double step = srcRate / (double)Rate;
        while (_rsIndex + 1 < _rsLen)
        {
            int i = (int)_rsIndex;
            float frac = (float)(_rsIndex - i);
            float outSample = _rsBuf[i] + (_rsBuf[i + 1] - _rsBuf[i]) * frac;
            _rsIndex += step;
            FeedReverseLocked(outSample);
        }
        // Ne garder que ce qui servira au prochain bloc
        int drop = (int)_rsIndex;
        if (drop > 0) ShiftResampleBufferLocked(drop);
    }

    private void ShiftResampleBufferLocked(int drop)
    {
        if (drop > _rsLen) drop = _rsLen;
        if (drop > 0)
        {
            Array.Copy(_rsBuf, drop, _rsBuf, 0, _rsLen - drop);
            _rsLen -= drop;
            _rsIndex = Math.Max(0, _rsIndex - drop);
        }
    }

    private float[] _renderFrame = new float[Frame];
    private int _renderFill;

    private void FeedReverseLocked(float sample)
    {
        _renderFrame[_renderFill++] = sample;
        if (_renderFill < Frame) return;
        _renderFill = 0;
        Marshal.Copy(_renderFrame, 0, _revInPtr, Frame);
        webrtc_apm_process_reverse_stream(_apm, _revInArr, _revCfg, _revOutCfg, _revOutArr);
        // Le résultat n'est pas utilisé : seule la référence compte.
    }

    // ---------- Traitement du micro du téléphone ----------

    /// <summary>Renvoie le PCM 16 bits mono 48 kHz sans le son joué par le PC.</summary>
    public byte[] Process(byte[] data, int offset, int count)
    {
        var result = new byte[count];
        lock (_gate)
        {
            if (!_apmReady)
            {
                Buffer.BlockCopy(data, offset, result, 0, count);
                return result;
            }

            var now = DateTime.UtcNow;
            if ((now - _lastProcess).TotalMilliseconds > 2000)
            {
                _inQueue.Clear();
                _outQueue.Clear();
            }
            _lastProcess = now;

            int samples = count / 2;
            for (int i = 0; i < samples; i++)
                _inQueue.Enqueue((short)(data[offset + i * 2] | (data[offset + i * 2 + 1] << 8)));

            while (_inQueue.Count >= Frame)
            {
                for (int i = 0; i < Frame; i++)
                    _tmpFrame[i] = _inQueue.Dequeue() / 32768f;
                Marshal.Copy(_tmpFrame, 0, _inPtr, Frame);
                int err = webrtc_apm_process_stream(_apm, _inArr, _capCfg, _capOutCfg, _outArr);
                if (err == 0)
                    Marshal.Copy(_outPtr, _tmpFrame, 0, Frame);
                // En cas d'erreur : on garde le son d'origine.
                for (int i = 0; i < Frame; i++)
                {
                    float v = _tmpFrame[i];
                    if (v > 1f) v = 1f; else if (v < -1f) v = -1f;
                    _outQueue.Enqueue((short)Math.Round(v * 32767f));
                }
            }

            for (int i = 0; i < samples; i++)
            {
                short s = _outQueue.Count > 0 ? _outQueue.Dequeue() : (short)0;
                result[i * 2] = (byte)s;
                result[i * 2 + 1] = (byte)(s >> 8);
            }
        }
        return result;
    }

    // ---------- API native (webrtc-apm.dll, WebRTC APM / AEC3) ----------

    [DllImport(Lib, EntryPoint = "webrtc_apm_create", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr webrtc_apm_create();

    [DllImport(Lib, EntryPoint = "webrtc_apm_destroy", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_destroy(IntPtr apm);

    [DllImport(Lib, EntryPoint = "webrtc_apm_config_create", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr webrtc_apm_config_create();

    [DllImport(Lib, EntryPoint = "webrtc_apm_config_destroy", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_config_destroy(IntPtr config);

    [DllImport(Lib, EntryPoint = "webrtc_apm_config_set_echo_canceller", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_config_set_echo_canceller(IntPtr config, int enabled, int mobileMode);

    [DllImport(Lib, EntryPoint = "webrtc_apm_config_set_noise_suppression", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_config_set_noise_suppression(IntPtr config, int enabled, int level);

    [DllImport(Lib, EntryPoint = "webrtc_apm_config_set_gain_controller1", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_config_set_gain_controller1(IntPtr config, int enabled, int mode, int targetLevelDbfs, int compressionGainDb, int enableLimiter);

    [DllImport(Lib, EntryPoint = "webrtc_apm_config_set_gain_controller2", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_config_set_gain_controller2(IntPtr config, int enabled);

    [DllImport(Lib, EntryPoint = "webrtc_apm_config_set_high_pass_filter", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_config_set_high_pass_filter(IntPtr config, int enabled);

    [DllImport(Lib, EntryPoint = "webrtc_apm_config_set_pipeline", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_config_set_pipeline(IntPtr config, int maxInternalRate, int multiChannelRender, int multiChannelCapture, int captureDownmix);

    [DllImport(Lib, EntryPoint = "webrtc_apm_apply_config", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int webrtc_apm_apply_config(IntPtr apm, IntPtr config);

    [DllImport(Lib, EntryPoint = "webrtc_apm_initialize", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int webrtc_apm_initialize(IntPtr apm);

    [DllImport(Lib, EntryPoint = "webrtc_apm_stream_config_create", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr webrtc_apm_stream_config_create(int sampleRateHz, UIntPtr numChannels);

    [DllImport(Lib, EntryPoint = "webrtc_apm_stream_config_destroy", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_stream_config_destroy(IntPtr config);

    [DllImport(Lib, EntryPoint = "webrtc_apm_process_stream", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int webrtc_apm_process_stream(IntPtr apm, IntPtr src, IntPtr inputConfig, IntPtr outputConfig, IntPtr dest);

    [DllImport(Lib, EntryPoint = "webrtc_apm_process_reverse_stream", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int webrtc_apm_process_reverse_stream(IntPtr apm, IntPtr src, IntPtr inputConfig, IntPtr outputConfig, IntPtr dest);

    [DllImport(Lib, EntryPoint = "webrtc_apm_set_stream_delay_ms", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void webrtc_apm_set_stream_delay_ms(IntPtr apm, int delayMs);
}
