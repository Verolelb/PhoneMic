package com.phonemic.app;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.util.Log;

/** Relance la connexion automatique après un redémarrage du téléphone. */
public class BootReceiver extends BroadcastReceiver {
    @Override
    public void onReceive(Context context, Intent intent) {
        if (!Prefs.auto(context)) return;
        try {
            MicService.start(context);
        } catch (Exception e) {
            // Android 14+ peut refuser le démarrage en arrière-plan : l'utilisateur ouvre l'app.
            Log.w("PhoneMic", "Démarrage auto refusé par Android", e);
        }
    }
}
