package com.hyh.juhejianji;

import android.app.Activity;
import android.content.Intent;
import android.graphics.Color;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Bundle;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

/** 安卓版首页：和 Windows 版一样先落在首页，再进编辑器。 */
public class HomeActivity extends Activity {

    private static final int BG = Color.parseColor("#0e0c13");
    private static final int CARD = Color.parseColor("#191521");
    private static final int CARD_HI = Color.parseColor("#241d38");
    private static final int ACCENT = Color.parseColor("#7a5cff");
    private static final int TEXT = Color.parseColor("#f3f0f8");
    private static final int MUTED = Color.parseColor("#a39caf");

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().setStatusBarColor(BG);
        getWindow().setNavigationBarColor(BG);

        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(BG);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setPadding(dp(20), dp(28), dp(20), dp(24));
        scroll.addView(root);

        TextView brand = new TextView(this);
        brand.setText("聚合剪辑");
        brand.setTextColor(TEXT);
        brand.setTextSize(28);
        root.addView(brand);

        TextView sub = new TextView(this);
        sub.setText("Android 版 · 本地处理，不上传素材");
        sub.setTextColor(MUTED);
        sub.setTextSize(13);
        sub.setPadding(0, dp(4), 0, dp(26));
        root.addView(sub);

        root.addView(card("开始剪辑", "新建一个项目，进时间线剪视频",
                "打开编辑器", ACCENT, TEXT, v -> {
                    startActivity(new Intent(this, EditorActivity.class));
                }));

        root.addView(card("快速剪切", "选一段视频，掐头去尾无损导出",
                "用快速剪切", CARD, TEXT, v -> {
                    startActivity(new Intent(this, TrimActivity.class));
                }));

        root.addView(card("官网", "看版本、下载 Windows 版",
                "打开官网", CARD, TEXT, v -> {
                    startActivity(new Intent(Intent.ACTION_VIEW,
                            Uri.parse("https://hyh7891.github.io/juhejianji/")));
                }));

        TextView foot = new TextView(this);
        foot.setText("版本 1.12.0 · 聚合剪辑");
        foot.setTextColor(MUTED);
        foot.setTextSize(11);
        foot.setGravity(Gravity.CENTER);
        foot.setPadding(0, dp(28), 0, 0);
        root.addView(foot);

        setContentView(scroll);
    }

    private View card(String title, String desc, String action, int bg, int fg, View.OnClickListener onClick) {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        box.setBackground(rounded(bg, 18));
        box.setPadding(dp(18), dp(16), dp(18), dp(14));
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.setMargins(0, 0, 0, dp(14));
        box.setLayoutParams(lp);

        TextView t = new TextView(this);
        t.setText(title);
        t.setTextColor(TEXT);
        t.setTextSize(18);
        box.addView(t);

        TextView d = new TextView(this);
        d.setText(desc);
        d.setTextColor(bg == ACCENT ? Color.parseColor("#e2dbff") : MUTED);
        d.setTextSize(13);
        d.setPadding(0, dp(4), 0, dp(12));
        box.addView(d);

        TextView a = new TextView(this);
        a.setText(action + "  →");
        a.setTextColor(fg);
        a.setTextSize(14);
        if (bg == ACCENT) {
            FrameLayout chip = new FrameLayout(this);
            chip.setBackground(rounded(Color.parseColor("#ffffff"), 12));
            TextView ct = new TextView(this);
            ct.setText(action);
            ct.setTextColor(ACCENT);
            ct.setTextSize(14);
            ct.setPadding(dp(14), dp(9), dp(14), dp(9));
            chip.addView(ct);
            LinearLayout.LayoutParams clp = new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
            box.addView(chip, clp);
        } else {
            box.addView(a);
        }

        box.setOnClickListener(onClick);
        box.setClickable(true);
        return box;
    }

    private GradientDrawable rounded(int color, int radiusDp) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color);
        d.setCornerRadius(dp(radiusDp));
        d.setStroke(dp(1), Color.parseColor("#2a2438"));
        return d;
    }

    private int dp(int value) {
        return (int) (value * getResources().getDisplayMetrics().density + 0.5f);
    }
}
