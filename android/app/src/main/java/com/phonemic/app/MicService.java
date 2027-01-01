package com.phonemic.app;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.pm.ServiceInfo;
import android.media.AudioFormat;
import android.media.AudioRecord;
import android.media.MediaRecorder;
import android.media.audiofx.AcousticEchoCanceler;
import android.media.audiofx.NoiseSuppressor;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.IBinder;
import android.os.PowerManager;
import android.os.SystemClock;
import android.util.Log;

import java.io.IOException;
import java.io.OutputStream;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.atomic.AtomicBoolean;

/**
 * Service de premier plan : écoute la balise du PC sur le Wi-Fi, se connecte
 * automatiquement et envoie le micro en PCM 16 bits (48 kHz mono) par TCP.
 */
public class MicService extends Service {
    private static final String TAG = "PhoneMic";
    private static final String CHANNEL_ID = "phonemic";
    private static final int NOTIF_ID = 1;
    private static final int UDP_PORT = 47812;
    private static final int FRAME_SAMPLES = 960; // 20 ms à 48 kHz
    private static final String BEACON_PREFIX = "PHONEMIC|1|";
    private static final String PROBE = "PHONEMIC_PROBE";

    /** État lisible par l'interface. */
    public static volatile boolean running = false;
    public static volatile String stateTitle = "Désactivé";
    public static volatile String stateDetail = "";
    /** Niveau du micro, de 0 (silence) à 1 (fort). */
    public static volatile float level = 0f;

    private final AtomicBoolean alive = new AtomicBoolean(false);
    private Thread listenerThread;
    private Thread streamThread;
    private volatile DatagramSocket udp;
    private volatile String pcIp;
    private volatile int pcPort;
    private volatile String pcName = "PC";
    private PowerManager.WakeLock wakeLock;
    private WifiManager.MulticastLock multicastLock;
    private long lastNotifyAt;

    public static void start(Context c) {
        Intent i = new Intent(c, MicService.class);
        if (Build.VERSION.SDK_INT >= 26) c.startForegroundService(i);
        else c.startService(i);
    }

    public static void stop(Context c) {
        c.stopService(new Intent(c, MicService.class));
    }

    @Override
    public void onCreate() {
        super.onCreate();
        createChannel();
    }

    @Override
    public IBinder onBind(Intent intent) {
        return null;
    }

    @Override
    public int onStartCommand(Intent intent, int flags, int startId) {
        if (!Prefs.auto(this)) {
            stopSelf();
            return START_NOT_STICKY;
        }
        if (alive.compareAndSet(false, true)) {
            Notification n = buildNotification(getString(R.string.notif_search_title), getString(R.string.notif_search_text));
            try {
                if (Build.VERSION.SDK_INT >= 29)
                    startForeground(NOTIF_ID, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE);
                else
                    startForeground(NOTIF_ID, n);
            } catch (Exception e) {
                Log.w(TAG, "startForeground refusé", e);
                alive.set(false);
                stopSelf();
                return START_NOT_STICKY;
            }
            running = true;
                level = 0f;
                setState(getString(R.string.notif_search_title), getString(R.string.state_search_detail));
            acquireLocks();
            listenerThread = new Thread(this::listenLoop, "phonemic-udp");
            listenerThread.start();
            streamThread = new Thread(this::streamLoop, "phonemic-tcp");
            streamThread.start();
        }
        return START_STICKY;
    }

    @Override
    public void onDestroy() {
        alive.set(false);
        running = false;
        level = 0f;
        DatagramSocket s = udp;
        if (s != null) s.close();
        synchronized (this) {
            notifyAll();
        }
        if (streamThread != null) streamThread.interrupt();
        if (listenerThread != null) listenerThread.interrupt();
        releaseLocks();
        MicService.stateTitle = getString(R.string.status_off);
        MicService.stateDetail = getString(R.string.detail_off);
        super.onDestroy();
    }

    // ---------- Découverte automatique (UDP) ----------

    private void listenLoop() {
        byte[] buf = new byte[512];
        long lastProbe = 0;
        try {
            DatagramSocket socket = new DatagramSocket(null);
            socket.setReuseAddress(true);
            socket.setBroadcast(true);
            socket.bind(new InetSocketAddress(UDP_PORT));
            socket.setSoTimeout(400);
            udp = socket;

            while (alive.get()) {
                long now = SystemClock.elapsedRealtime();
                if (pcIp == null && now - lastProbe > 1500) {
                    lastProbe = now;
                    try {
                        byte[] p = PROBE.getBytes(StandardCharsets.UTF_8);
                        socket.send(new DatagramPacket(p, p.length,
                                InetAddress.getByName("255.255.255.255"), UDP_PORT));
                    } catch (Exception ignore) { }
                }
                try {
                    DatagramPacket packet = new DatagramPacket(buf, buf.length);
                    socket.receive(packet);
                    String txt = new String(packet.getData(), 0, packet.getLength(), StandardCharsets.UTF_8).trim();
                    if (txt.startsWith(BEACON_PREFIX)) {
                        String[] parts = txt.split("\\|");
                        if (parts.length >= 4) {
                            int port = Integer.parseInt(parts[2]);
                            String ip = packet.getAddress().getHostAddress();
                            synchronized (this) {
                                if (pcIp == null) {
                                    pcIp = ip;
                                    pcPort = port;
                                    pcName = parts[3];
                                    notifyAll();
                                }
                            }
                        }
                    }
                } catch (SocketTimeoutException ignore) {
                } catch (Exception e) {
                    if (!alive.get()) break;
                }
            }
        } catch (Exception e) {
            if (alive.get()) {
                Log.e(TAG, "UDP", e);
                setState(getString(R.string.state_wifi_title), getString(R.string.state_wifi_detail));
            }
        } finally {
            if (udp != null) {
                try { udp.close(); } catch (Exception ignore) { }
                udp = null;
            }
        }
    }

    // ---------- Connexion + envoi du micro (TCP) ----------

    private void streamLoop() {
        while (alive.get()) {
            String ip;
            int port;
            String name;
            synchronized (this) {
                while (alive.get() && pcIp == null) {
                    try {
                        wait(500);
                    } catch (InterruptedException e) {
                        return;
                    }
                }
                ip = pcIp;
                port = pcPort;
                name = pcName;
            }
            if (ip == null) continue;

            Socket sock = null;
            AudioRecord rec = null;
            NoiseSuppressor ns = null;
            AcousticEchoCanceler aec = null;
            boolean connectionBroken = false;
            try {
                setState(getString(R.string.state_connecting, name), ip);
                sock = new Socket();
                sock.connect(new InetSocketAddress(ip, port), 4000);
                sock.setTcpNoDelay(true);
                sock.setKeepAlive(true);

                if (checkSelfPermission(android.Manifest.permission.RECORD_AUDIO)
                        != PackageManager.PERMISSION_GRANTED) {
                    setState(getString(R.string.state_no_perm_title), getString(R.string.state_no_perm_detail));
                    closeQuietly(sock);
                    sock = null;
                    sleepQuietly(2000);
                    continue;
                }

                boolean raw = Prefs.raw(this);
                rec = openRecorder(raw);
                if (rec == null) {
                    setState(getString(R.string.state_mic_busy_title), getString(R.string.state_mic_busy_detail));
                    closeQuietly(sock);
                    sock = null;
                    sleepQuietly(2000);
                    continue;
                }
                if (!raw) {
                    if (NoiseSuppressor.isAvailable()) {
                        ns = NoiseSuppressor.create(rec.getAudioSessionId());
                        if (ns != null) ns.setEnabled(true);
                    }
                    if (AcousticEchoCanceler.isAvailable()) {
                        aec = AcousticEchoCanceler.create(rec.getAudioSessionId());
                        if (aec != null) aec.setEnabled(true);
                    }
                }

                int rate = rec.getSampleRate();
                int channels = 1;
                int bits = 16;
                OutputStream out = sock.getOutputStream();
                byte[] header = new byte[12];
                System.arraycopy("PMIC".getBytes(StandardCharsets.US_ASCII), 0, header, 0, 4);
                header[4] = 1;
                ByteBuffer.wrap(header, 5, 4).order(ByteOrder.LITTLE_ENDIAN).putInt(rate);
                header[9] = (byte) channels;
                header[10] = (byte) bits;
                out.write(header);
                out.flush();

                byte[] frame = new byte[4 + FRAME_SAMPLES * 2];
                ByteBuffer lenBuf = ByteBuffer.wrap(frame, 0, 4).order(ByteOrder.LITTLE_ENDIAN);

                rec.startRecording();
                setState(getString(R.string.state_connected, name),
                        getString(R.string.state_connected_detail, String.valueOf(rate / 1000.0)));

                long totalBytes = 0;
                long windowStart = SystemClock.elapsedRealtime();
                long windowBytes = 0;
                lastNotifyAt = 0;

                while (alive.get() && pcIp != null) {
                    int n = rec.read(frame, 4, FRAME_SAMPLES * 2);
                    if (n <= 0) {
                        if (n == AudioRecord.ERROR_DEAD_OBJECT || n == AudioRecord.ERROR_INVALID_OPERATION)
                            throw new IOException("AudioRecord " + n);
                        continue;
                    }
                    lenBuf.putInt(0, n);
                    out.write(frame, 0, 4 + n);
                    out.flush();
                    totalBytes += n;
                    windowBytes += n;
                    updateLevel(frame, 4, n);

                    long now = SystemClock.elapsedRealtime();
                    if (now - lastNotifyAt > 1000) {
                        lastNotifyAt = now;
                        double dt = (now - windowStart) / 1000.0;
                        if (dt >= 0.9) {
                            long kbps = Math.round(windowBytes * 8.0 / 1000.0 / dt);
                            windowStart = now;
                            windowBytes = 0;
                            setState(getString(R.string.state_connected, name),
                                    getString(R.string.state_connected_detail_bps,
                                            String.valueOf(rate / 1000.0), String.valueOf(kbps)));
                        }
                    }
                }
            } catch (Exception e) {
                connectionBroken = true;
                if (alive.get()) Log.i(TAG, "Déconnexion: " + e.getMessage());
            } finally {
                level = 0f;
                if (aec != null) { try { aec.release(); } catch (Exception ignore) { } }
                if (ns != null) { try { ns.release(); } catch (Exception ignore) { } }
                if (rec != null) {
                    try { rec.stop(); } catch (Exception ignore) { }
                    try { rec.release(); } catch (Exception ignore) { }
                }
                closeQuietly(sock);
            }

            if (connectionBroken && alive.get()) {
                synchronized (this) {
                    pcIp = null;
                }
                setState(getString(R.string.notif_search_title), getString(R.string.state_reconnect_detail));
                sleepQuietly(1500);
            }
        }
    }

    /** Calcule le niveau (0..1) sur une échelle de -60 à 0 dB, avec une retombée douce. */
    private static void updateLevel(byte[] pcm, int offset, int len) {
        int peak = 0;
        int n = len / 2;
        for (int i = 0; i < n; i++) {
            int lo = pcm[offset + i * 2];
            int hi = pcm[offset + i * 2 + 1];
            short s = (short) ((hi << 8) | (lo & 0xFF));
            int a = s < 0 ? -s : s;
            if (a > peak) peak = a;
        }
        double db = peak > 0 ? 20 * Math.log10(peak / 32768.0) : -120;
        float target = (float) Math.max(0, Math.min(1, (db + 60) / 60));
        float prev = level;
        // Montée rapide, retombée progressive (environ 0,4 s du max au silence).
        level = target > prev ? target : Math.max(target, prev * 0.82f);
    }

    private AudioRecord openRecorder(boolean raw) {
        int source = raw ? MediaRecorder.AudioSource.MIC : MediaRecorder.AudioSource.VOICE_RECOGNITION;
        int[] rates = { 48000, 44100, 16000 };
        for (int rate : rates) {
            int min = AudioRecord.getMinBufferSize(rate, AudioFormat.CHANNEL_IN_MONO,
                    AudioFormat.ENCODING_PCM_16BIT);
            if (min <= 0) continue;
            AudioRecord r = null;
            try {
                r = new AudioRecord(source, rate, AudioFormat.CHANNEL_IN_MONO,
                        AudioFormat.ENCODING_PCM_16BIT, Math.max(min, FRAME_SAMPLES * 2 * 4));
            } catch (Exception e) {
                Log.w(TAG, "AudioRecord " + rate + "Hz", e);
            }
            if (r == null) continue;
            if (r.getState() != AudioRecord.STATE_INITIALIZED) {
                try { r.release(); } catch (Exception ignore) { }
                continue;
            }
            return r;
        }
        return null;
    }

    // ---------- Notification ----------

    private void createChannel() {
        if (Build.VERSION.SDK_INT >= 26) {
            NotificationChannel ch = new NotificationChannel(CHANNEL_ID, "PhoneMic",
                    NotificationManager.IMPORTANCE_LOW);
            ch.setDescription(getString(R.string.notif_channel_desc));
            ch.setShowBadge(false);
            NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
            if (nm != null) nm.createNotificationChannel(ch);
        }
    }

    private Notification buildNotification(String title, String text) {
        Intent open = new Intent(this, MainActivity.class);
        open.setFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        PendingIntent pi = PendingIntent.getActivity(this, 0, open,
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);

        Notification.Builder b;
        if (Build.VERSION.SDK_INT >= 26) b = new Notification.Builder(this, CHANNEL_ID);
        else b = new Notification.Builder(this);

        b.setContentTitle(title)
                .setContentText(text)
                .setSmallIcon(R.drawable.ic_stat)
                .setContentIntent(pi)
                .setOngoing(true)
                .setOnlyAlertOnce(true);

        Intent stop = new Intent(this, MicService.class).setAction("STOP");
        PendingIntent stopPi = PendingIntent.getService(this, 1, stop,
                PendingIntent.FLAG_UPDATE_CURRENT | PendingIntent.FLAG_IMMUTABLE);
        b.addAction(new Notification.Action.Builder(null, getString(R.string.notif_stop), stopPi).build());

        if (Build.VERSION.SDK_INT >= 26)
            return b.setCategory(Notification.CATEGORY_SERVICE).build();
        return b.build();
    }

    private void setState(String title, String detail) {
        MicService.stateTitle = title;
        MicService.stateDetail = detail;
        long now = SystemClock.elapsedRealtime();
        if (now - lastNotifyAt > 500 || !title.startsWith(getString(R.string.state_connected_prefix))) {
            lastNotifyAt = now;
            try {
                NotificationManager nm = (NotificationManager) getSystemService(NOTIFICATION_SERVICE);
                if (nm != null) nm.notify(NOTIF_ID, buildNotification(title, detail));
            } catch (Exception ignore) { }
        }
    }

    // ---------- Verrous ----------

    private void acquireLocks() {
        try {
            PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
            if (pm != null) {
                wakeLock = pm.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "PhoneMic:micro");
                wakeLock.setReferenceCounted(false);
                wakeLock.acquire();
            }
        } catch (Exception e) {
            Log.w(TAG, "wakeLock", e);
        }
        try {
            WifiManager wm = (WifiManager) getApplicationContext().getSystemService(WIFI_SERVICE);
            if (wm != null) {
                multicastLock = wm.createMulticastLock("phonemic");
                multicastLock.setReferenceCounted(false);
                multicastLock.acquire();
            }
        } catch (Exception e) {
            Log.w(TAG, "multicastLock", e);
        }
    }

    private void releaseLocks() {
        if (wakeLock != null) {
            try { if (wakeLock.isHeld()) wakeLock.release(); } catch (Exception ignore) { }
            wakeLock = null;
        }
        if (multicastLock != null) {
            try { if (multicastLock.isHeld()) multicastLock.release(); } catch (Exception ignore) { }
            multicastLock = null;
        }
    }

    private static void closeQuietly(Socket s) {
        if (s != null) {
            try { s.close(); } catch (Exception ignore) { }
        }
    }

    private static void sleepQuietly(long ms) {
        try { Thread.sleep(ms); } catch (InterruptedException ignore) { }
    }
}
