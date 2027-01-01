package com.phonemic.app;

import android.content.Context;
import android.content.SharedPreferences;

final class Prefs {
    private static final String NAME = "phonemic";

    private Prefs() { }

    private static SharedPreferences sp(Context c) {
        return c.getSharedPreferences(NAME, Context.MODE_PRIVATE);
    }

    static boolean auto(Context c) {
        return sp(c).getBoolean("auto", false);
    }

    static void setAuto(Context c, boolean v) {
        sp(c).edit().putBoolean("auto", v).apply();
    }

    static boolean raw(Context c) {
        return sp(c).getBoolean("raw", false);
    }

    static void setRaw(Context c, boolean v) {
        sp(c).edit().putBoolean("raw", v).apply();
    }
}
