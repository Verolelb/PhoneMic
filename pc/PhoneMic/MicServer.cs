using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using NAudio.Wave;

namespace PhoneMic;

internal sealed class ConnectionInfo
{
    public string RemoteAddress { get; init; } = "";
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public int Bits { get; init; }
    public long Bytes { get; set; }
    /// <summary>Niveau du micro, de 0 (silence) à 1 (fort).</summary>
    public double Level { get; set; }
    public DateTime ConnectedAt { get; init; }
    public DateTime LastFrameAt { get; set; }
}

/// <summary>Serveur TCP (audio) + balise UDP (découverte automatique par le téléphone).</summary>
internal sealed class MicServer : IDisposable
{
    private readonly AudioOutput _output;
    private readonly int _tcpPort;
    private volatile bool _running;
    private TcpListener? _listener;
    private UdpClient? _udp;
    private Thread? _acceptThread, _beaconThread, _udpThread;

    private ConnectionInfo? _current;
    private TcpClient? _currentClient;
    private readonly object _connGate = new();

    public ConnectionInfo? Current { get { lock (_connGate) return _current; } }

    public MicServer(AudioOutput output, int tcpPort)
    {
        _output = output;
        _tcpPort = tcpPort;
    }

    public void Start()
    {
        _running = true;

        _listener = new TcpListener(IPAddress.Any, _tcpPort);
        _listener.Start();
        _acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "accept" };
        _acceptThread.Start();

        try
        {
            _udp = new UdpClient();
            _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udp.Client.EnableBroadcast = true;
            // Ignore les erreurs ICMP "port unreachable" (le téléphone peut avoir déjà quitté l'écoute)
            try { _udp.Client.IOControl(unchecked((int)0x9800000C), new byte[4], null); } catch { }
            _udp.Client.Bind(new IPEndPoint(IPAddress.Any, AppInfo.UdpPort));
            _udpThread = new Thread(UdpLoop) { IsBackground = true, Name = "udp" };
            _udpThread.Start();
        }
        catch (Exception ex) { Log.Error("UDP découverte indisponible: " + ex.Message); }

        _beaconThread = new Thread(BeaconLoop) { IsBackground = true, Name = "beacon" };
        _beaconThread.Start();
        Log.Info($"Serveur démarré: TCP {_tcpPort}, UDP {AppInfo.UdpPort}");
    }

    private void AcceptLoop()
    {
        while (_running)
        {
            try
            {
                var client = _listener!.AcceptTcpClient();
                client.NoDelay = true;
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                var t = new Thread(() => HandleClient(client)) { IsBackground = true, Name = "client" };
                t.Start();
            }
            catch (Exception ex)
            {
                if (_running) Log.Warn("Accept interrompu: " + ex.Message);
                break;
            }
        }
    }

    private static bool ReadExact(Stream s, byte[] buf, int count)
    {
        int off = 0;
        while (off < count)
        {
            int n = s.Read(buf, off, count - off);
            if (n <= 0) return false;
            off += n;
        }
        return true;
    }

    private void HandleClient(TcpClient client)
    {
        var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                stream.ReadTimeout = 10000;

                // En-tête : "PMIC" + version + sampleRate(4 LE) + channels(1) + bits(1)
                var header = new byte[12];
                if (!ReadExact(stream, header, 12)) return;
                if (Encoding.ASCII.GetString(header, 0, 4) != AppInfo.Magic)
                {
                    Log.Warn($"Paire invalide depuis {remote}");
                    return;
                }
                int rate = BitConverter.ToInt32(header, 5);
                int channels = header[9];
                int bits = header[10];
                if (rate < 8000 || rate > 192000 || channels < 1 || channels > 2 || (bits != 16 && bits != 24 && bits != 32))
                {
                    Log.Warn($"Format refusé depuis {remote}: {rate}Hz {channels}ch {bits}bit");
                    return;
                }

                var format = new WaveFormat(rate, bits, channels);
                var info = new ConnectionInfo
                {
                    RemoteAddress = remote,
                    SampleRate = rate,
                    Channels = channels,
                    Bits = bits,
                    ConnectedAt = DateTime.Now,
                    LastFrameAt = DateTime.Now,
                };

                // Une seule source à la fois : la nouvelle remplace l'ancienne.
                ReplaceCurrent(client, info, stream);
                stream.ReadTimeout = 5000;
                Log.Info($"Téléphone connecté: {remote} ({rate}Hz {channels}ch {bits}bit)");

                var lenBuf = new byte[4];
                var payload = new byte[64 * 1024];
                while (_running)
                {
                    if (!ReadExact(stream, lenBuf, 4)) break;
                    int len = BitConverter.ToInt32(lenBuf, 0);
                    if (len <= 0 || len > payload.Length)
                    {
                        Log.Warn($"Trame invalide ({len}) depuis {remote}");
                        break;
                    }
                    if (!ReadExact(stream, payload, len)) break;
                    _output.Feed(payload, 0, len, format);
                    info.Level = ComputeLevel(payload, len, bits, info.Level, (double)len / (rate * channels * (bits / 8)));
                    info.Bytes += len;
                    info.LastFrameAt = DateTime.Now;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
        {
            // déconnexion normale
        }
        catch (Exception ex)
        {
            Log.Error("Erreur client: " + ex.Message);
        }
        finally
        {
            ClearCurrent(client);
            Log.Info($"Téléphone déconnecté: {remote}");
        }
    }

    /// <summary>Calcule le niveau (0..1) sur une échelle de -60 à 0 dB, avec une retombée douce.</summary>
    private static double ComputeLevel(byte[] pcm, int len, int bits, double previous, double frameSeconds)
    {
        double peak = 0;
        if (bits == 16)
        {
            int n = len / 2;
            for (int i = 0; i < n; i++)
            {
                short s = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
                int a = s < 0 ? -s : s;
                if (a > peak) peak = a;
            }
            peak /= 32768.0;
        }
        else if (bits == 24)
        {
            int n = len / 3;
            for (int i = 0; i < n; i++)
            {
                int v = pcm[i * 3] | (pcm[i * 3 + 1] << 8) | ((sbyte)pcm[i * 3 + 2] << 16);
                int a = v < 0 ? -v : v;
                if (a > peak) peak = a;
            }
            peak /= 8388608.0;
        }
        else if (bits == 32)
        {
            int n = len / 4;
            for (int i = 0; i < n; i++)
            {
                int v = BitConverter.ToInt32(pcm, i * 4);
                double a = v < 0 ? -(double)v : v;
                if (a > peak) peak = a;
            }
            peak /= 2147483648.0;
        }

        double db = peak > 0 ? 20 * Math.Log10(peak) : -120;
        double level = Math.Clamp((db + 60) / 60, 0, 1);
        // Montée immédiate, retombée progressive (environ 0,4 s du max au silence).
        double decay = Math.Pow(0.0001, Math.Clamp(frameSeconds, 0.005, 0.2) / 0.4);
        return level > previous ? level : Math.Max(level, previous * decay);
    }

    private void ReplaceCurrent(TcpClient client, ConnectionInfo info, Stream stream)
    {
        TcpClient? old;
        lock (_connGate)
        {
            old = _currentClient;
            _currentClient = client;
            _current = info;
        }
        if (old != null)
        {
            try { old.Close(); } catch { }
        }
    }

    private void ClearCurrent(TcpClient client)
    {
        lock (_connGate)
        {
            if (ReferenceEquals(_currentClient, client))
            {
                _currentClient = null;
                _current = null;
            }
        }
    }

    // ---------- Découverte ----------

    private byte[] BeaconPayload()
    {
        var name = Environment.MachineName;
        return Encoding.UTF8.GetBytes($"{AppInfo.BeaconPrefix}{_tcpPort}|{name}");
    }

    private static List<IPAddress> BroadcastTargets()
    {
        var targets = new List<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = ua.Address.GetAddressBytes();
                    var mask = ua.IPv4Mask?.GetAddressBytes();
                    if (mask == null) continue;
                    var b = new byte[4];
                    for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | (mask[i] ^ 0xFF));
                    var addr = new IPAddress(b);
                    if (!targets.Contains(addr)) targets.Add(addr);
                }
            }
        }
        catch { }
        return targets;
    }

    private void BeaconLoop()
    {
        var lastTargets = new List<IPAddress>();
        var lastTargetsAt = DateTime.MinValue;
        while (_running)
        {
            try
            {
                if ((DateTime.Now - lastTargetsAt).TotalSeconds > 10)
                {
                    lastTargets = BroadcastTargets();
                    lastTargetsAt = DateTime.Now;
                }
                SendBeacon(lastTargets, null);
            }
            catch (Exception ex) { Log.Warn("Balise: " + ex.Message); }
            Thread.Sleep(1000);
        }
    }

    private void SendBeacon(List<IPAddress> targets, IPEndPoint? unicastTo)
    {
        var udp = _udp;
        if (udp == null) return;
        var payload = BeaconPayload();
        if (unicastTo != null)
        {
            try { udp.Send(payload, payload.Length, unicastTo); } catch { }
            return;
        }
        foreach (var t in targets)
        {
            try { udp.Send(payload, payload.Length, new IPEndPoint(t, AppInfo.UdpPort)); } catch { }
        }
    }

    private void UdpLoop()
    {
        while (_running)
        {
            try
            {
                var remote = new IPEndPoint(IPAddress.Any, 0);
                var data = _udp!.Receive(ref remote);
                var text = Encoding.UTF8.GetString(data);
                if (text.Trim() == AppInfo.ProbeMessage)
                {
                    Log.Info($"Recherche du téléphone (sonde) depuis {remote.Address}");
                    SendBeacon(new List<IPAddress>(), remote);
                }
            }
            catch (Exception ex)
            {
                if (_running) Log.Warn("UDP: " + ex.Message);
                if (!_running) break;
            }
        }
    }

    public void Dispose()
    {
        _running = false;
        try { _listener?.Stop(); } catch { }
        try { _udp?.Dispose(); } catch { }
        lock (_connGate)
        {
            try { _currentClient?.Close(); } catch { }
            _currentClient = null;
            _current = null;
        }
    }
}
