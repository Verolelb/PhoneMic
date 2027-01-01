package com.phonemic.app;

import android.Manifest;
import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.provider.Settings;
import android.view.View;
import android.widget.Button;
import android.widget.Switch;
import android.widget.TextView;
import android.widget.Toast;

public class MainActivity extends Activity {
    private static final int REQ_PERMS = 10;
    private static final String KOFI_URL = "https://ko-fi.com/Y1S32DARR7";

    private Switch swAuto;
    private Switch swRaw;
    private TextView tvStatus;
    private TextView tvDetail;
    private VuMeterView vuMeter;
    private String shownTitle = "";
    private String shownDetail = "";
    private final Handler handler = new Handler(Looper.getMainLooper());

    private final Runnable tick = new Runnable() {
        @Override
        public void run() {
            String title;
            String detail;
            if (MicService.running) {
                title = MicService.stateTitle;
                detail = MicService.stateDetail;
                vuMeter.setLevel(MicService.level);
            } else if (Prefs.auto(MainActivity.this)) {
                title = "Démarrage…";
                detail = "La connexion automatique démarre.";
                vuMeter.setLevel(0f);
            } else {
                title = "Désactivé";
                detail = "Activez « Connexion automatique » pour que le téléphone devienne le micro de votre PC.";
                vuMeter.setLevel(0f);
            }
            if (!title.equals(shownTitle)) {
                shownTitle = title;
                tvStatus.setText(title);
            }
            if (!detail.equals(shownDetail)) {
                shownDetail = detail;
                tvDetail.setText(detail);
            }
            handler.postDelayed(this, 40);
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_main);

        swAuto = findViewById(R.id.swAuto);
        swRaw = findViewById(R.id.swRaw);
        tvStatus = findViewById(R.id.tvStatus);
        tvDetail = findViewById(R.id.tvDetail);
        vuMeter = findViewById(R.id.vuMeter);
        Button btnBattery = findViewById(R.id.btnBattery);
        Button btnKofi = findViewById(R.id.btnKofi);

        swAuto.setChecked(Prefs.auto(this));
        swRaw.setChecked(Prefs.raw(this));

        swAuto.setOnCheckedChangeListener((buttonView, isChecked) -> {
            Prefs.setAuto(this, isChecked);
            if (!isChecked) {
                MicService.stop(this);
            } else if (hasMicPermission()) {
                MicService.start(this);
            } else {
                requestPerms();
            }
        });

        swRaw.setOnCheckedChangeListener((buttonView, isChecked) -> Prefs.setRaw(this, isChecked));

        btnBattery.setOnClickListener(v -> openBatterySettings());
        btnKofi.setOnClickListener(v -> openKofi());

        if (!hasMicPermission()) requestPerms();
        else if (Prefs.auto(this) && !MicService.running) MicService.start(this);
    }

    @Override
    protected void onResume() {
        super.onResume();
        handler.post(tick);
    }

    @Override
    protected void onPause() {
        super.onPause();
        handler.removeCallbacks(tick);
    }

    private boolean hasMicPermission() {
        return checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED;
    }

    private void requestPerms() {
        if (Build.VERSION.SDK_INT >= 33) {
            requestPermissions(new String[] {
                    Manifest.permission.RECORD_AUDIO,
                    Manifest.permission.POST_NOTIFICATIONS
            }, REQ_PERMS);
        } else {
            requestPermissions(new String[] { Manifest.permission.RECORD_AUDIO }, REQ_PERMS);
        }
    }

    @Override
    public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] grantResults) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults);
        if (requestCode != REQ_PERMS) return;
        if (hasMicPermission()) {
            if (Prefs.auto(this)) MicService.start(this);
        } else {
            swAuto.setChecked(false);
            Prefs.setAuto(this, false);
            Toast.makeText(this, "Sans accès au micro, PhoneMic ne peut pas fonctionner.", Toast.LENGTH_LONG).show();
        }
    }

    private void openKofi() {
        try {
            startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(KOFI_URL)));
        } catch (Exception e) {
            Toast.makeText(this, "Navigateur indisponible.", Toast.LENGTH_SHORT).show();
        }
    }

    private void openBatterySettings() {
        PowerManager pm = (PowerManager) getSystemService(Context.POWER_SERVICE);
        if (pm != null && pm.isIgnoringBatteryOptimizations(getPackageName())) {
            Toast.makeText(this, "Déjà autorisé : le micro reste actif en arrière-plan.", Toast.LENGTH_SHORT).show();
            return;
        }
        try {
            Intent i = new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS,
                    Uri.parse("package:" + getPackageName()));
            startActivity(i);
        } catch (Exception e) {
            try {
                startActivity(new Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                        Uri.parse("package:" + getPackageName())));
            } catch (Exception ignore) { }
        }
    }
}
