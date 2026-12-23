package app.ytstatus;

import android.app.Activity;
import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.os.Build;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.CompoundButton;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;

/** Các mảnh giao diện, cùng bảng màu và cách trình bày với app trên máy tính (kiểu Windows 11). Không dùng thư viện. */
final class Ui {
    static final int BASE = 0xFF202020, BAR = 0xFF292929, CARD = 0xFF2F2F2F, CTL = 0xFF3E3E3E, EDGE = 0xFF4C4C4C;
    static final int T1 = 0xFFFFFFFF, T2 = 0xFFCFCFCF, T3 = 0xFF9E9E9E, T4 = 0xFF767676;
    static final int GREEN = 0xFF6CCB5F, RED = 0xFFFF99A4;

    final Activity a;
    final float dp;
    /** Màu nhấn: theo hình nền (Android 12 trở lên), máy cũ hơn dùng xanh của Windows. */
    final int accent;

    Ui(Activity a) {
        this.a = a;
        dp = a.getResources().getDisplayMetrics().density;
        accent = Build.VERSION.SDK_INT >= 31 ? a.getColor(android.R.color.system_accent1_200) : 0xFF60CDFF;
    }

    int px(float v) { return Math.round(v * dp); }

    /** Hình trong res/drawable theo tên (build không sinh lớp R). */
    Drawable drawable(String name) {
        int id = a.getResources().getIdentifier(name, "drawable", a.getPackageName());
        return id == 0 ? null : a.getDrawable(id);
    }

    static GradientDrawable box(int color, float radius) {
        GradientDrawable g = new GradientDrawable();
        g.setColor(color);
        g.setCornerRadius(radius);
        return g;
    }

    static Drawable press(Drawable content, float radius) {
        return new RippleDrawable(ColorStateList.valueOf(0x22FFFFFF), content, box(Color.WHITE, radius));
    }

    TextView text(String s, float sp, int color, boolean strong) {
        TextView t = new TextView(a);
        t.setText(s);
        t.setTextSize(sp);
        t.setTextColor(color);
        if (strong) t.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        return t;
    }

    LinearLayout box(boolean vertical) {
        LinearLayout l = new LinearLayout(a);
        l.setOrientation(vertical ? LinearLayout.VERTICAL : LinearLayout.HORIZONTAL);
        return l;
    }

    LinearLayout.LayoutParams wide(float top) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.topMargin = px(top);
        return lp;
    }

    static LinearLayout.LayoutParams wrap() {
        return new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
    }

    LinearLayout.LayoutParams share(float left) {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        lp.leftMargin = px(left);
        return lp;
    }

    Button button(String s, boolean primary, Runnable click) {
        Button b = new Button(a);
        b.setText(s);
        b.setAllCaps(false);
        b.setTextSize(14);
        b.setTextColor(primary ? Color.BLACK : T1);
        b.setSingleLine(true);
        b.setGravity(Gravity.CENTER);
        b.setIncludeFontPadding(false);
        b.setMinWidth(px(76));
        b.setMinimumWidth(px(76));
        b.setMinHeight(px(40));
        b.setMinimumHeight(px(40));
        b.setPadding(px(14), 0, px(14), 0);
        b.setStateListAnimator(null);
        GradientDrawable g = box(primary ? accent : CTL, px(6));
        if (!primary) g.setStroke(Math.max(1, px(0.5f)), EDGE);
        b.setBackground(press(g, px(6)));
        b.setOnClickListener(v -> click.run());
        return b;
    }

    /** Chỉ đổi khi khác, tránh đo và vẽ lại thừa. */
    static void set(TextView v, String s) {
        if (!s.contentEquals(v.getText())) v.setText(s);
        show(v, !s.isEmpty());
    }

    static void color(TextView v, int c) {
        if (v.getCurrentTextColor() != c) v.setTextColor(c);
    }

    static void show(View v, boolean on) {
        int want = on ? View.VISIBLE : View.GONE;
        if (v.getVisibility() != want) v.setVisibility(want);
    }

    /** Một hàng: icon hoặc logo, tên, dòng mô tả, và công tắc / nút ở bên phải. */
    final class Row extends LinearLayout {
        final TextView title, desc;
        final View tail;

        Row(String icon, String name, String about, View tail) {
            super(a);
            this.tail = tail;
            setOrientation(HORIZONTAL);
            setGravity(Gravity.CENTER_VERTICAL);
            setMinimumHeight(px(64));
            setPadding(px(16), px(10), px(12), px(10));
            GradientDrawable bg = box(CARD, px(8));
            ImageView im = new ImageView(a);
            im.setImageDrawable(drawable(icon));
            addView(im, new LayoutParams(px(24), px(24)));
            LinearLayout texts = box(true);
            title = text(name, 15, T1, false);
            desc = text(about, 13, T2, false);
            show(desc, !about.isEmpty());
            texts.addView(title);
            texts.addView(desc);
            LayoutParams lp = share(16);
            lp.rightMargin = px(12);
            addView(texts, lp);
            if (tail != null) addView(tail, wrap());
            if (tail instanceof Toggle) {
                // bấm cả hàng cũng bật / tắt; trình đọc màn hình đọc tên hàng khi tới công tắc
                tail.setContentDescription(name);
                setBackground(press(bg, px(8)));
                setOnClickListener(v -> { if (tail.isEnabled()) tail.performClick(); });
                setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
            } else setBackground(bg);
        }

        /** Mờ đi khi công tắc chính đang tắt. */
        void enable(boolean on) {
            if (isEnabled() == on) return;
            setEnabled(on);
            if (tail != null) tail.setEnabled(on);
            setAlpha(on ? 1f : 0.45f);
        }
    }

    /** Thẻ lớn: đang gửi gì sang máy tính. */
    final class Now extends LinearLayout {
        final ImageView logo;
        final TextView kind, title, sub, note;
        private String logoKey = "";

        Now() {
            super(a);
            setOrientation(HORIZONTAL);
            setGravity(Gravity.CENTER_VERTICAL);
            setPadding(px(16), px(18), px(16), px(18));
            setMinimumHeight(px(104));
            setBackground(box(CARD, px(8)));
            logo = new ImageView(a);
            addView(logo, new LayoutParams(px(52), px(52)));
            LinearLayout texts = box(true);
            kind = text("", 13, T2, false);
            title = text("", 17, T1, true);
            title.setMaxLines(2);
            title.setEllipsize(android.text.TextUtils.TruncateAt.END);
            sub = text("", 14, T2, false);
            sub.setSingleLine(true);
            sub.setEllipsize(android.text.TextUtils.TruncateAt.END);
            note = text("", 12, T3, false);
            note.setPadding(0, px(4), 0, 0);
            texts.addView(kind);
            texts.addView(title);
            texts.addView(sub);
            texts.addView(note);
            addView(texts, share(16));
        }

        /** key: tên hình trong res, hoặc "app:" + tên gói để lấy icon của app đó. */
        void put(String key, String k, String t, String s, String n) {
            if (!key.equals(logoKey)) {
                logoKey = key;
                Drawable d = null;
                if (key.startsWith("app:")) {
                    try { d = a.getPackageManager().getApplicationIcon(key.substring(4)); } catch (Exception ignored) {}
                    if (d == null) d = drawable("logo_game");
                } else d = drawable(key);
                logo.setImageDrawable(d);
            }
            set(kind, k);
            set(title, t);
            set(sub, s);
            set(note, n);
        }
    }

    /** Công tắc giống app trên máy tính: có viền khi tắt, màu nhấn khi bật. */
    static final class Toggle extends CompoundButton {
        private final Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final float dp;
        private final int accent;
        private float pos;          // 0..1, vị trí núm

        Toggle(Context c, float dp, int accent, boolean on) {
            super(c);
            this.dp = dp;
            this.accent = accent;
            setButtonDrawable(null);
            setBackground(null);
            setClickable(true);
            setFocusable(true);
            setChecked(on);
            pos = on ? 1 : 0;
        }

        @Override public CharSequence getAccessibilityClassName() { return "android.widget.Switch"; }

        @Override public void setChecked(boolean on) {
            boolean change = on != isChecked();
            super.setChecked(on);
            if (change) postInvalidateOnAnimation();
        }

        @Override protected void onMeasure(int w, int h) { setMeasuredDimension(Math.round(48 * dp), Math.round(32 * dp)); }

        @Override protected void onDraw(Canvas cv) {
            float to = isChecked() ? 1 : 0;
            if (pos != to) {
                float step = 0.14f;                     // khoảng 7 khung hình, tương đương 120 ms
                pos = isLaidOut() ? (to > pos ? Math.min(to, pos + step) : Math.max(to, pos - step)) : to;
                if (pos != to) postInvalidateOnAnimation();
            }
            float w = 44 * dp, h = 22 * dp, x = (getWidth() - w) / 2, y = (getHeight() - h) / 2, r = h / 2;
            p.setStyle(Paint.Style.FILL);
            p.setColor(mix(0xFF282828, accent, pos));
            cv.drawRoundRect(x, y, x + w, y + h, r, r, p);
            p.setStyle(Paint.Style.STROKE);
            p.setStrokeWidth(dp);
            p.setColor(mix(T3, accent, pos));
            cv.drawRoundRect(x + dp / 2, y + dp / 2, x + w - dp / 2, y + h - dp / 2, r, r, p);
            p.setStyle(Paint.Style.FILL);
            p.setColor(mix(T2, Color.BLACK, pos));
            cv.drawCircle(x + r + (w - h) * pos, y + r, 7 * dp, p);
        }

        private static int mix(int from, int to, float t) {
            return Color.rgb(Math.round(Color.red(from) + (Color.red(to) - Color.red(from)) * t),
                    Math.round(Color.green(from) + (Color.green(to) - Color.green(from)) * t),
                    Math.round(Color.blue(from) + (Color.blue(to) - Color.blue(from)) * t));
        }
    }

    Toggle toggle(boolean on) { return new Toggle(a, dp, accent, on); }
}
