package com.phonemic.app;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.LinearGradient;
import android.graphics.Paint;
import android.graphics.RectF;
import android.graphics.Shader;
import android.util.AttributeSet;
import android.view.View;

/** Vu-mètre horizontal : niveau du micro sur une échelle de -60 à 0 dB. */
public class VuMeterView extends View {
    private float level = 0f;
    private float peak = 0f;
    private long peakAt = 0;

    private final Paint bgPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint barPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint tickPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint peakPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint textPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint dimPaint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF rect = new RectF();
    private float density;

    public VuMeterView(Context c) {
        super(c);
        init(c);
    }

    public VuMeterView(Context c, AttributeSet a) {
        super(c, a);
        init(c);
    }

    private void init(Context c) {
        density = c.getResources().getDisplayMetrics().density;
        bgPaint.setColor(Color.parseColor("#0F1219"));
        tickPaint.setColor(Color.parseColor("#384152"));
        tickPaint.setStrokeWidth(1f * density);
        peakPaint.setColor(Color.parseColor("#F0F3F8"));
        peakPaint.setStrokeWidth(2f * density);
        textPaint.setColor(Color.parseColor("#96A0B2"));
        textPaint.setTextSize(11f * density);
        textPaint.setTypeface(android.graphics.Typeface.create("sans-serif-medium", android.graphics.Typeface.NORMAL));
        dimPaint.setColor(Color.parseColor("#96A0B2"));
        dimPaint.setTextSize(10f * density);
    }

    public void setLevel(float value) {
        if (value < 0f) value = 0f;
        if (value > 1f) value = 1f;
        long now = android.os.SystemClock.uptimeMillis();
        if (value >= peak) {
            peak = value;
            peakAt = now;
        } else if (peakAt != 0 && now - peakAt > 900) {
            peak = Math.max(0f, peak - 0.03f);
        }
        if (Math.abs(value - level) < 0.005f) return;
        level = value;
        invalidate();
    }

    @Override
    protected void onDraw(Canvas canvas) {
        float w = getWidth();
        float h = getHeight();
        float textW = 54f * density;
        float barW = w - textW;
        float barH = 12f * density;
        float top = 2f * density;

        rect.set(0, top, barW, top + barH);
        float r = 4f * density;
        canvas.drawRoundRect(rect, r, r, bgPaint);

        for (int i = 1; i < 6; i++) {
            float x = barW * i / 6f;
            canvas.drawLine(x, top, x, top + barH, tickPaint);
        }

        if (level > 0.001f) {
            float right = barW * level;
            canvas.save();
            canvas.clipRect(0, top, right, top + barH);
            barPaint.setShader(new LinearGradient(0, 0, barW, 0,
                    Color.parseColor("#22C55E"), Color.parseColor("#EF4444"), Shader.TileMode.CLAMP));
            canvas.drawRoundRect(rect, r, r, barPaint);
            canvas.restore();
        }

        if (peak > 0.01f) {
            float px = barW * peak;
            canvas.drawLine(px, top - density, px, top + barH + density, peakPaint);
        }

        float db = level <= 0.001f ? -60f : level * 60f - 60f;
        String txt = level <= 0.001f ? "−∞ dB" : (Math.round(db) <= -60 ? "−60 dB" : Math.round(db) + " dB");
        textPaint.setColor(level > 0.85f ? Color.parseColor("#F87171") : Color.parseColor("#96A0B2"));
        canvas.drawText(txt, barW + 6f * density, top + barH, textPaint);

        float ly = top + barH + 13f * density;
        canvas.drawText("−60", 0, ly, dimPaint);
        canvas.drawText(getContext().getString(R.string.vu_level), barW / 2f - 34f * density, ly, dimPaint);
        canvas.drawText("0", barW - 7f * density, ly, dimPaint);
    }
}
