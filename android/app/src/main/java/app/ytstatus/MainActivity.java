package app.ytstatus;

import android.app.Activity;
import android.app.AlertDialog;
import android.app.StatusBarManager;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.ComponentName;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.Icon;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.PowerManager;
import android.provider.Settings;
import android.service.notification.NotificationListenerService;
import android.text.InputType;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.util.HashSet;
import java.util.List;
import java.util.Set;

/**
 * Bốn trang giống app trên máy tính: Trạng thái, Chia sẻ, Kết nối, Cài đặt; chuyển trang ở thanh dưới.
 *
 * Hiệu năng: chỉ làm mới mỗi 1,5 giây khi đang mở app (dừng hẳn khi rời app), và chỉ đổi chữ
 * khi nội dung thật sự khác.
 */
public class MainActivity extends Activity {
    private static final String REPO = "https://github.com/hoang7ong/DiscordMobileStatus";

    private final Handler h = new Handler(Looper.getMainLooper());
    private Ui ui;
    private final ScrollView[] pages = new ScrollView[4];
    private final LinearLayout[] tabs = new LinearLayout[4];
    private int page;

    private Ui.Toggle master, masterToo;       // cùng một công tắc, có ở hai trang
    private Ui.Now now, game;
    private Ui.Row rNeed, rMusic, rApps, rPick, rNotify, rUsage, rBattery, rServer;
    private Ui.Row[] shared;
    private Ui.Toggle games;
    private TextView code;

    private final Runnable tick = new Runnable() {
        @Override public void run() { refresh(false); h.postDelayed(this, 1500); }
    };

    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        ui = new Ui(this);
        getWindow().setStatusBarColor(Ui.BASE);
        getWindow().setNavigationBarColor(Ui.BAR);

        LinearLayout root = ui.box(true);
        root.setBackgroundColor(Ui.BASE);
        FrameLayout body = new FrameLayout(this);
        root.addView(body, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));
        LinearLayout bar = ui.box(false);
        bar.setBackgroundColor(Ui.BAR);
        root.addView(bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ui.px(64)));

        String[] icons = { "ic_home", "ic_share", "ic_link", "ic_settings" };
        String[] names = { tr("Trạng thái", "Status"), tr("Chia sẻ", "Sharing"), tr("Kết nối", "Connect"), tr("Cài đặt", "Settings") };
        for (int i = 0; i < 4; i++) {
            final int k = i;
            LinearLayout list = ui.box(true);
            list.setPadding(ui.px(16), ui.px(20), ui.px(16), ui.px(24));
            list.addView(ui.text(names[i], 26, Ui.T1, true));
            if (i == 0) buildStatus(list);
            else if (i == 1) buildShare(list);
            else if (i == 2) buildConnect(list);
            else buildSettings(list);
            pages[i] = new ScrollView(this);
            pages[i].setVerticalScrollBarEnabled(false);
            pages[i].addView(list);
            body.addView(pages[i]);
            tabs[i] = tab(icons[i], names[i]);
            tabs[i].setOnClickListener(v -> go(k));
            bar.addView(tabs[i], new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MATCH_PARENT, 1f));
        }
        setContentView(root);
        go(b == null ? 0 : b.getInt("page", 0));
    }

    @Override protected void onSaveInstanceState(Bundle b) { super.onSaveInstanceState(b); b.putInt("page", page); }

    @Override public void onBackPressed() {
        if (page != 0) go(0);
        else super.onBackPressed();
    }

    @Override protected void onResume() {
        super.onResume();
        if (listenerAllowed() && !NowListener.connected) {
            try { NotificationListenerService.requestRebind(new ComponentName(this, NowListener.class)); } catch (Exception ignored) {}
        }
        refresh(true);                  // kiểm tra quyền ngay (vừa cấp xong trong Cài đặt)
        GameWatcher.wake();             // ...và cho bộ dò game chạy luôn
        h.postDelayed(tick, 1500);
    }

    @Override protected void onPause() {
        h.removeCallbacks(tick);        // rời app -> không làm mới gì nữa
        super.onPause();
    }

    private LinearLayout tab(String icon, String name) {
        LinearLayout t = ui.box(true);
        t.setGravity(Gravity.CENTER);
        t.setBackground(Ui.press(null, 0));
        ImageView im = new ImageView(this);
        im.setImageDrawable(ui.drawable(icon));
        t.addView(im, new LinearLayout.LayoutParams(ui.px(24), ui.px(24)));
        TextView s = ui.text(name, 12, Ui.T2, false);
        s.setPadding(0, ui.px(4), 0, 0);
        t.addView(s, Ui.wrap());
        t.setContentDescription(name);
        return t;
    }

    private void go(int k) {
        page = k;
        for (int i = 0; i < 4; i++) {
            Ui.show(pages[i], i == k);
            int c = i == k ? ui.accent : Ui.T2;
            ((ImageView) tabs[i].getChildAt(0)).setImageTintList(ColorStateList.valueOf(c));
            ((TextView) tabs[i].getChildAt(1)).setTextColor(c);
            tabs[i].setSelected(i == k);
        }
    }

    // ------------------------------------------------------------- bốn trang
    private Ui.Toggle masterRow(LinearLayout list) {
        Ui.Toggle t = ui.toggle(Prefs.enabled(this));
        t.setOnCheckedChangeListener((v, on) -> {
            if (on == Prefs.enabled(this)) return;
            Prefs.put(this, "enabled", on);
            ToggleTile.refresh(this);
            refresh(true);
        });
        list.addView(ui.new Row("ic_send", tr("Chia sẻ lên Discord", "Share on Discord"), "", t), ui.wide(16));
        return t;
    }

    private void buildStatus(LinearLayout list) {
        master = masterRow(list);
        now = ui.new Now();
        list.addView(now, ui.wide(8));
        game = ui.new Now();
        list.addView(game, ui.wide(8));
        rNeed = ui.new Row("ic_bell", tr("Cần cấp quyền", "Permission needed"), tr("Để nhận nhạc và video đang phát", "To detect music and videos"),
                ui.button(tr("Cấp quyền", "Allow"), true, this::openListenerSettings));
        list.addView(rNeed, ui.wide(8));
        rMusic = ui.new Row("ic_note", tr("Nhạc và video", "Music and videos"), " ", null);
        list.addView(rMusic, ui.wide(8));
        rApps = ui.new Row("ic_apps", tr("Game, TikTok, Instagram", "Games, TikTok, Instagram"), " ", null);
        list.addView(rApps, ui.wide(4));
        list.addView(ui.new Row("ic_refresh", tr("Gửi lại sang máy tính", "Resend to PC"), "", ui.button(tr("Gửi", "Send"), false, () -> {
            if (NowListener.forceSend()) toast(tr("Đã gửi lại", "Sent again"));
            else toast(tr("Cần cấp quyền truy cập thông báo", "Notification access is needed"));
        })), ui.wide(4));
    }

    private Ui.Row shareRow(LinearLayout list, String logo, String name, String about, String key, boolean on) {
        Ui.Toggle t = ui.toggle(on);
        t.setOnCheckedChangeListener((v, c) -> { Prefs.put(this, key, c); refresh(true); });
        Ui.Row r = ui.new Row(logo, name, about, t);
        list.addView(r, ui.wide(4));
        return r;
    }

    private void buildShare(LinearLayout list) {
        masterToo = masterRow(list);
        Ui.Row g;
        shared = new Ui.Row[] {
                shareRow(list, "logo_ytmusic", "YouTube Music", "", "ytmusic", Prefs.ytmusic(this)),
                shareRow(list, "logo_youtube", "YouTube", "", "youtube", Prefs.youtube(this)),
                shareRow(list, "logo_soundcloud", "SoundCloud", "", "soundcloud", Prefs.soundcloud(this)),
                shareRow(list, "logo_tiktok", "TikTok", tr("Khi đang mở TikTok", "While TikTok is open"), "tiktok", Prefs.tiktok(this)),
                shareRow(list, "logo_instagram", "Instagram", tr("Khi đang mở Instagram, kể cả nhắn tin", "While Instagram is open, including messages"),
                        "instagram", Prefs.instagram(this)),
                g = shareRow(list, "logo_game", "Game", tr("Tên game và thời gian chơi", "Game name and play time"), "games", Prefs.games(this)),
        };
        games = (Ui.Toggle) g.tail;
        rPick = ui.new Row("ic_list", tr("Game được chia sẻ", "Shared games"), "", ui.button(tr("Chọn", "Choose"), false, this::pickGames));
        list.addView(rPick, ui.wide(4));
    }

    private void buildConnect(LinearLayout list) {
        LinearLayout card = ui.box(true);
        card.setBackground(Ui.box(Ui.CARD, ui.px(8)));
        card.setPadding(ui.px(16), ui.px(18), ui.px(16), ui.px(16));
        card.addView(ui.text(tr("Mã kết nối", "Pairing code"), 13, Ui.T2, false));
        code = ui.text(Prefs.channel(this), 22, Ui.T1, false);
        code.setTypeface(Typeface.MONOSPACE);
        code.setPadding(0, ui.px(6), 0, ui.px(6));
        code.setTextIsSelectable(true);
        card.addView(code);
        card.addView(ui.text(tr("Nhập mã này ở trang Nguồn của app trên máy tính. Không đăng mã công khai.",
                "Enter this code on the Sources page of the PC app. Do not post it publicly."), 13, Ui.T2, false));
        LinearLayout row = ui.box(false);
        row.addView(ui.button(tr("Sao chép", "Copy"), true, this::copyCode), ui.share(0));
        row.addView(ui.button(tr("Gửi qua app khác", "Send via app"), false, this::shareCode), ui.share(8));
        card.addView(row, ui.wide(14));
        list.addView(card, ui.wide(16));
        list.addView(ui.new Row("ic_key", tr("Tạo mã mới", "New code"), tr("Máy tính phải nhập lại mã", "The PC must enter it again"),
                ui.button(tr("Tạo", "Create"), false, this::newCode)), ui.wide(8));
        rServer = ui.new Row("ic_server", tr("Máy chủ trung gian", "Relay server"), " ", ui.button(tr("Đổi", "Change"), false, this::editServer));
        list.addView(rServer, ui.wide(4));
    }

    private void buildSettings(LinearLayout list) {
        String open = tr("Mở", "Open");
        rNotify = ui.new Row("ic_bell", tr("Truy cập thông báo", "Notification access"), " ", ui.button(open, false, this::openListenerSettings));
        list.addView(rNotify, ui.wide(16));
        rUsage = ui.new Row("ic_apps", tr("Truy cập dữ liệu sử dụng", "Usage access"), " ", ui.button(open, false, this::openUsageSettings));
        list.addView(rUsage, ui.wide(4));
        rBattery = ui.new Row("ic_battery", tr("Chạy ngầm ổn định", "Stay active in background"), " ", ui.button(open, false, this::askBattery));
        list.addView(rBattery, ui.wide(4));
        View add = Build.VERSION.SDK_INT >= 33 ? ui.button(tr("Thêm", "Add"), false, this::addTile) : null;
        list.addView(ui.new Row("ic_tiles", tr("Ô cài đặt nhanh", "Quick settings tile"), tr("Bật hoặc tắt chia sẻ bằng một chạm", "Turn sharing on or off with one tap"), add), ui.wide(8));
        list.addView(ui.new Row("ic_globe", tr("Ngôn ngữ", "Language"), Prefs.en(this) ? "English" : "Tiếng Việt", ui.button(tr("Đổi", "Change"), false, this::pickLang)), ui.wide(4));
        String v = "";
        try { v = getPackageManager().getPackageInfo(getPackageName(), 0).versionName; } catch (Exception ignored) {}
        list.addView(ui.new Row("ic_info", "Discord Mobile Status", tr("Phiên bản ", "Version ") + v, ui.button("GitHub", false, () -> openLink(REPO))), ui.wide(4));
    }

    // ------------------------------------------------------------- làm mới
    /** fresh = true: kiểm tra quyền ngay (không dùng kết quả nhớ). */
    private void refresh(boolean fresh) {
        boolean on = Prefs.enabled(this), notify = listenerAllowed(), usage = Games.hasUsageAccess(this, fresh);
        if (master.isChecked() != on) master.setChecked(on);              // vừa bật / tắt ở trang kia hoặc ở ô cài đặt nhanh
        if (masterToo.isChecked() != on) masterToo.setChecked(on);
        for (Ui.Row r : shared) r.enable(on);
        rPick.enable(on);
        Ui.show(rPick, games.isChecked());
        Ui.show(rNeed, !notify);

        // nhạc / video
        Sender.Snap s = Sender.lastSnap;
        String sent = Sender.lastStatus == null ? "" : Sender.lastStatus;
        if (!on) now.put("ic_note", "", tr("Đang tắt chia sẻ", "Sharing is off"), tr("Bạn bè không thấy gì trên Discord", "Friends see nothing on Discord"), "");
        else if (s == null) now.put("ic_note", "", tr("Không phát gì", "Nothing playing"), tr("Phát nhạc hoặc video để chia sẻ", "Play music or a video to share it"), "");
        else {
            boolean yt = "youtube".equals(s.app);
            String app = yt ? "YouTube" : "soundcloud".equals(s.app) ? "SoundCloud" : "YouTube Music";
            String kind = !s.playing ? tr("Tạm dừng · ", "Paused · ") : yt ? tr("Đang xem ", "Watching ") : tr("Đang nghe ", "Listening to ");
            now.put("logo_" + s.app, kind + app, s.title, s.artist, sent);
        }
        line(rMusic, !notify ? tr("Chưa cấp quyền", "Not allowed") : !NowListener.connected ? tr("Đang khởi động", "Starting")
                : on ? tr("Đang theo dõi", "Watching for playback") : tr("Đang tắt", "Off"), !notify ? Ui.RED : on && NowListener.connected ? Ui.GREEN : Ui.T3);

        // game / TikTok / Instagram
        String g = GameWatcher.current, kind = GameWatcher.currentKind, pkg = GameWatcher.currentPkg;
        boolean playing = on && g != null && !g.isEmpty();
        Ui.show(game, playing);
        if (playing) {
            boolean social = !"game".equals(kind);
            game.put(social ? "logo_" + kind : "app:" + pkg, social ? tr("Đang lướt", "Scrolling") : tr("Đang chơi", "Playing"), g, "",
                    Sender.lastGameStatus == null ? "" : Sender.lastGameStatus);
        }
        boolean want = on && Prefs.watchApps(this);
        String st; int c = Ui.T3;
        if (!want) st = tr("Đang tắt", "Off");
        else if (!usage) { st = tr("Chưa cấp quyền truy cập dữ liệu sử dụng", "Usage access not allowed"); c = Ui.RED; }
        else if (!notify || GameWatcher.state.isEmpty()) st = tr("Chờ quyền truy cập thông báo", "Waiting for notification access");
        else { st = tr("Đang theo dõi", "Watching for apps"); c = Ui.GREEN; }
        line(rApps, st, c);

        // kết nối, cài đặt
        line(rServer, Uri.parse(Prefs.server(this)).getAuthority(), Ui.T2);
        String no = tr("Chưa cấp", "Not allowed"), yes = tr("Đã cấp", "Allowed");
        String blocked = Build.VERSION.SDK_INT >= 33 ? tr(". Nếu bị mờ: Cài đặt › Ứng dụng › Discord Mobile Status › ⋮ › Cho phép cài đặt bị hạn chế.",
                ". If greyed out: Settings › Apps › Discord Mobile Status › ⋮ › Allow restricted settings.") : "";
        line(rNotify, notify ? yes : no + blocked, notify ? Ui.GREEN : Ui.RED);
        line(rUsage, usage ? yes : tr("Chưa cấp. Cần cho game, TikTok, Instagram.", "Not allowed. Needed for games, TikTok and Instagram."), usage ? Ui.GREEN : Ui.T2);
        boolean free = batteryFree();
        line(rBattery, free ? tr("Đã tắt tối ưu pin", "Battery optimization is off") : tr("Nên tắt tối ưu pin cho app này", "Turn off battery optimization for this app"),
                free ? Ui.GREEN : Ui.T2);
    }

    private static void line(Ui.Row r, String s, int color) {
        Ui.set(r.desc, s);
        Ui.color(r.desc, color);
    }

    // ------------------------------------------------------------- việc của các nút
    private void copyCode() {
        ClipboardManager cm = (ClipboardManager) getSystemService(CLIPBOARD_SERVICE);
        cm.setPrimaryClip(ClipData.newPlainText("Discord Mobile Status", Prefs.channel(this)));
        toast(tr("Đã sao chép mã", "Code copied"));
    }

    private void shareCode() {
        Intent i = new Intent(Intent.ACTION_SEND);
        i.setType("text/plain");
        i.putExtra(Intent.EXTRA_TEXT, Prefs.channel(this));
        startActivity(Intent.createChooser(i, tr("Gửi mã sang máy tính", "Send the code to your PC")));
    }

    private void newCode() {
        new AlertDialog.Builder(this)
                .setTitle(tr("Tạo mã mới?", "Create a new code?"))
                .setMessage(tr("Mã cũ ngừng hoạt động. Máy tính chỉ nhận lại sau khi bạn nhập mã mới.",
                        "The old code stops working. Your PC receives again only after you enter the new code."))
                .setPositiveButton(tr("Tạo", "Create"), (d, w) -> {
                    code.setText(Prefs.newChannel(this));
                    NowListener.forceSend();
                    toast(tr("Đã tạo mã mới", "New code created"));
                })
                .setNegativeButton(tr("Huỷ", "Cancel"), null)
                .show();
    }

    private void editServer() {
        LinearLayout box = ui.box(true);
        box.setPadding(ui.px(24), ui.px(8), ui.px(24), 0);
        box.addView(ui.text(tr("Chỉ đổi nếu bạn tự dựng máy chủ ntfy. Để trống là ntfy.sh. Máy tính phải dùng cùng máy chủ.",
                "Only change this if you run your own ntfy server. Leave empty for ntfy.sh. The PC must use the same server."), 14, Ui.T2, false));
        EditText e = new EditText(this);
        e.setHint(Prefs.DEFAULT_SERVER);
        e.setSingleLine(true);
        e.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_URI);
        String s = Prefs.server(this);
        e.setText(s.equals(Prefs.DEFAULT_SERVER) ? "" : s);
        box.addView(e, ui.wide(8));
        new AlertDialog.Builder(this)
                .setTitle(tr("Máy chủ trung gian", "Relay server"))
                .setView(box)
                .setPositiveButton(tr("Lưu", "Save"), (d, w) -> {
                    Prefs.put(this, "server", e.getText().toString());
                    NowListener.forceSend();
                    refresh(false);
                })
                .setNegativeButton(tr("Huỷ", "Cancel"), null)
                .show();
    }

    private void pickLang() {
        new AlertDialog.Builder(this)
                .setTitle(tr("Ngôn ngữ", "Language"))
                .setSingleChoiceItems(new String[] { "Tiếng Việt", "English" }, Prefs.en(this) ? 1 : 0, (d, i) -> {
                    d.dismiss();
                    if ((i == 1) == Prefs.en(this)) return;
                    Prefs.setEn(this, i == 1);
                    ToggleTile.refresh(this);
                    recreate();
                })
                .show();
    }

    private void addTile() {
        if (Build.VERSION.SDK_INT < 33) return;
        StatusBarManager sb = (StatusBarManager) getSystemService(STATUS_BAR_SERVICE);
        int id = getResources().getIdentifier("ic_tile", "drawable", getPackageName());
        try {
            sb.requestAddTileService(new ComponentName(this, ToggleTile.class), "Discord Status", Icon.createWithResource(this, id), getMainExecutor(), r -> {
                if (r == StatusBarManager.TILE_ADD_REQUEST_RESULT_TILE_ALREADY_ADDED) toast(tr("Ô này đã có sẵn", "The tile is already there"));
            });
        } catch (Exception e) {
            toast(tr("Máy này không cho thêm tự động", "This phone does not allow adding it automatically"));
        }
    }

    private void openLink(String url) {
        try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(url))); } catch (Exception e) { toast(url); }
    }

    private boolean listenerAllowed() {
        String flat = Settings.Secure.getString(getContentResolver(), "enabled_notification_listeners");
        return flat != null && flat.contains(getPackageName() + "/");
    }

    private void openListenerSettings() {
        try {
            if (Build.VERSION.SDK_INT >= 30) {
                Intent i = new Intent("android.settings.NOTIFICATION_LISTENER_DETAIL_SETTINGS");
                i.putExtra("android.provider.extra.NOTIFICATION_LISTENER_COMPONENT_NAME",
                        new ComponentName(this, NowListener.class).flattenToString());
                startActivity(i);
                return;
            }
        } catch (Exception ignored) {}
        startActivity(new Intent("android.settings.ACTION_NOTIFICATION_LISTENER_SETTINGS"));
    }

    private void openUsageSettings() {
        try {
            Intent i = new Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS);
            if (Build.VERSION.SDK_INT >= 29) i.setData(Uri.parse("package:" + getPackageName()));
            startActivity(i);
        } catch (Exception e) {
            try { startActivity(new Intent(Settings.ACTION_USAGE_ACCESS_SETTINGS)); } catch (Exception ignored) {}
        }
    }

    private boolean batteryFree() {
        PowerManager pm = (PowerManager) getSystemService(POWER_SERVICE);
        return pm != null && pm.isIgnoringBatteryOptimizations(getPackageName());
    }

    private void askBattery() {
        try {
            if (batteryFree()) startActivity(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS));
            else startActivity(new Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:" + getPackageName())));
        } catch (Exception e) {
            try { startActivity(new Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)); } catch (Exception ignored) {}
        }
    }

    /** Danh sách app: game (tự nhận) bật sẵn, app khác tắt sẵn; tick để chia sẻ. Đọc danh sách trên luồng nền. */
    private void pickGames() {
        Button b = (Button) rPick.tail;
        b.setEnabled(false);
        Thread th = new Thread(() -> {
            final List<Games.App> apps = Games.launcherApps(this);
            h.post(() -> {
                b.setEnabled(true);
                if (isFinishing() || isDestroyed()) return;
                final Set<String> off = Games.off(this), extra = Games.extra(this);
                String[] names = new String[apps.size()];
                boolean[] checked = new boolean[apps.size()];
                for (int i = 0; i < apps.size(); i++) {
                    Games.App a = apps.get(i);
                    names[i] = a.label;
                    checked[i] = a.game ? !off.contains(a.pkg) : extra.contains(a.pkg);
                }
                new AlertDialog.Builder(this)
                        .setTitle(tr("Game được chia sẻ", "Shared games"))
                        .setMultiChoiceItems(names, checked, (d, which, on) -> checked[which] = on)
                        .setPositiveButton(tr("Lưu", "Save"), (d, w) -> {
                            Set<String> newOff = new HashSet<>(), newExtra = new HashSet<>();
                            for (int i = 0; i < apps.size(); i++) {
                                Games.App a = apps.get(i);
                                if (a.game && !checked[i]) newOff.add(a.pkg);
                                if (!a.game && checked[i]) newExtra.add(a.pkg);
                            }
                            Prefs.sp(this).edit().putStringSet("game_off", newOff).putStringSet("game_extra", newExtra).apply();
                        })
                        .setNegativeButton(tr("Huỷ", "Cancel"), null)
                        .show();
            });
        }, "dms-apps");
        th.setPriority(Thread.MIN_PRIORITY);
        th.start();
    }

    private String tr(String vi, String en) { return Prefs.t(this, vi, en); }

    private void toast(String s) { Toast.makeText(this, s, Toast.LENGTH_SHORT).show(); }
}
