package com.hyh.juhejianji;

import android.app.Activity;
import android.content.ContentValues;
import android.content.Intent;
import android.database.Cursor;
import android.graphics.Color;
import android.media.MediaCodec;
import android.media.MediaExtractor;
import android.media.MediaFormat;
import android.media.MediaMuxer;
import android.media.MediaScannerConnection;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.ParcelFileDescriptor;
import android.provider.MediaStore;
import android.provider.OpenableColumns;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.SeekBar;
import android.widget.TextView;
import android.widget.Toast;
import android.widget.VideoView;

import java.io.File;
import java.io.IOException;
import java.nio.ByteBuffer;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

/**
 * 聚合剪辑 Android 版（第一版）：导入本地视频 → 预览 → 设定入点/出点 → 无损导出 MP4。
 * 导出走 MediaExtractor + MediaMuxer，不转码，所以速度快、画质不损失。
 */
public class TrimActivity extends Activity {

    private static final int PICK_VIDEO = 11;
    private static final int BG = Color.parseColor("#0e0c13");
    private static final int CARD = Color.parseColor("#191521");
    private static final int ACCENT = Color.parseColor("#7a5cff");
    private static final int TEXT = Color.parseColor("#f3f0f8");
    private static final int MUTED = Color.parseColor("#a39caf");

    private VideoView videoView;
    private SeekBar startBar;
    private SeekBar endBar;
    private Button playButton;
    private Button exportButton;
    private TextView statusText;
    private TextView rangeText;
    private ProgressBar progressBar;

    private Uri videoUri;
    private String videoName = "";
    private int durationMs = 0;
    private boolean exporting;

    private final Handler ui = new Handler(Looper.getMainLooper());
    private final ExecutorService pool = Executors.newSingleThreadExecutor();
    private final Runnable ticker = new Runnable() {
        @Override
        public void run() {
            if (videoView != null && durationMs > 0) {
                int pos = videoView.getCurrentPosition();
                int end = endBar != null ? endBar.getProgress() : durationMs;
                if (videoView.isPlaying() && pos >= end) {
                    videoView.pause();
                    playButton.setText("播放");
                    videoView.seekTo(startBar.getProgress());
                }
            }
            ui.postDelayed(this, 200);
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().setStatusBarColor(BG);
        getWindow().setNavigationBarColor(BG);
        buildUi();
        handleIntentVideo(getIntent());
        ui.post(ticker);
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        handleIntentVideo(intent);
    }

    private void buildUi() {
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(BG);
        root.setPadding(dp(16), dp(12), dp(16), dp(16));

        TextView title = new TextView(this);
        title.setText("聚合剪辑");
        title.setTextColor(TEXT);
        title.setTextSize(22);
        root.addView(title);

        TextView sub = new TextView(this);
        sub.setText("导入视频 · 选入点出点 · 无损导出");
        sub.setTextColor(MUTED);
        sub.setTextSize(13);
        sub.setPadding(0, dp(2), 0, dp(10));
        root.addView(sub);

        FrameLayout previewBox = new FrameLayout(this);
        previewBox.setBackgroundColor(Color.BLACK);
        previewBox.setLayoutParams(new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f));
        videoView = new VideoView(this);
        previewBox.addView(videoView, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        root.addView(previewBox);

        rangeText = new TextView(this);
        rangeText.setText("还没有选择视频");
        rangeText.setTextColor(MUTED);
        rangeText.setTextSize(13);
        rangeText.setPadding(0, dp(10), 0, dp(2));
        root.addView(rangeText);

        startBar = makeSeekBar();
        endBar = makeSeekBar();
        root.addView(labelled("入点", startBar));
        root.addView(labelled("出点", endBar));

        LinearLayout actions = new LinearLayout(this);
        actions.setOrientation(LinearLayout.HORIZONTAL);
        actions.setPadding(0, dp(10), 0, 0);

        Button openButton = makeButton("选择视频", ACCENT, TEXT);
        playButton = makeButton("播放", CARD, TEXT);
        exportButton = makeButton("导出", CARD, TEXT);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(0,
                ViewGroup.LayoutParams.WRAP_CONTENT, 1f);
        lp.setMargins(dp(4), 0, dp(4), 0);
        actions.addView(openButton, lp);
        actions.addView(playButton, lp);
        actions.addView(exportButton, lp);
        root.addView(actions);

        progressBar = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        progressBar.setMax(1000);
        progressBar.setProgress(0);
        progressBar.setVisibility(View.GONE);
        LinearLayout.LayoutParams pbParams = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, dp(6));
        pbParams.setMargins(0, dp(12), 0, dp(6));
        root.addView(progressBar, pbParams);

        statusText = new TextView(this);
        statusText.setText("先选一个视频。导出为无损剪切，切点会对齐到最近的关键帧，文件存到相册「聚合剪辑」。");
        statusText.setTextColor(MUTED);
        statusText.setTextSize(13);
        root.addView(statusText);

        setContentView(root);

        openButton.setOnClickListener(v -> pickVideo());
        playButton.setOnClickListener(v -> togglePlay());
        exportButton.setOnClickListener(v -> startExport());
        startBar.setOnSeekBarChangeListener(new SimpleSeekListener() {
            @Override
            public void onProgressChanged(SeekBar seekBar, int value, boolean fromUser) {
                if (fromUser && endBar.getProgress() <= value) {
                    endBar.setProgress(Math.min(durationMs, value + 200));
                }
                updateRangeText();
                if (fromUser && videoView.isPlaying()) videoView.seekTo(value);
            }
        });
        endBar.setOnSeekBarChangeListener(new SimpleSeekListener() {
            @Override
            public void onProgressChanged(SeekBar seekBar, int value, boolean fromUser) {
                if (fromUser && startBar.getProgress() >= value) {
                    startBar.setProgress(Math.max(0, value - 200));
                }
                updateRangeText();
            }
        });
    }

    private SeekBar makeSeekBar() {
        SeekBar bar = new SeekBar(this);
        bar.setMax(1000);
        bar.setProgress(0);
        bar.setEnabled(false);
        return bar;
    }

    private LinearLayout labelled(String label, SeekBar bar) {
        LinearLayout box = new LinearLayout(this);
        box.setOrientation(LinearLayout.VERTICAL);
        TextView name = new TextView(this);
        name.setText(label);
        name.setTextColor(MUTED);
        name.setTextSize(12);
        box.addView(name);
        box.addView(bar);
        return box;
    }

    private Button makeButton(String text, int bg, int fg) {
        Button b = new Button(this);
        b.setText(text);
        b.setAllCaps(false);
        b.setTextColor(fg);
        b.setTextSize(14);
        b.setBackgroundColor(bg);
        return b;
    }

    private int dp(int value) {
        return (int) (value * getResources().getDisplayMetrics().density + 0.5f);
    }

    private void handleIntentVideo(Intent intent) {
        if (intent == null) return;
        Uri data = intent.getData();
        if (data == null) return;
        String scheme = data.getScheme();
        if ("file".equals(scheme) && data.getPath() != null && new File(data.getPath()).exists()) {
            File f = new File(data.getPath());
            loadVideo(Uri.fromFile(f), f.getName());
        } else if ("content".equals(scheme)) {
            loadVideo(data, queryName(data));
        }
    }

    private void pickVideo() {
        Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        intent.addCategory(Intent.CATEGORY_OPENABLE);
        intent.setType("video/*");
        try {
            startActivityForResult(intent, PICK_VIDEO);
        } catch (Exception e) {
            Toast.makeText(this, "没有找到可用的文件选择器", Toast.LENGTH_SHORT).show();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != PICK_VIDEO || resultCode != RESULT_OK || data == null) return;
        Uri uri = data.getData();
        if (uri == null) return;
        try {
            getContentResolver().takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION);
        } catch (Exception ignored) {
        }
        loadVideo(uri, queryName(uri));
    }

    private String queryName(Uri uri) {
        try (Cursor c = getContentResolver().query(uri, new String[]{OpenableColumns.DISPLAY_NAME},
                null, null, null)) {
            if (c != null && c.moveToFirst()) {
                String name = c.getString(0);
                if (name != null) return name;
            }
        } catch (Exception ignored) {
        }
        String last = uri.getLastPathSegment();
        return last == null ? "视频" : last;
    }

    private void loadVideo(Uri uri, String name) {
        videoUri = uri;
        videoName = name;
        statusText.setText("正在读取：" + name);
        applyDurationProbe(uri);
        videoView.setVideoURI(uri);
        videoView.setOnPreparedListener(mp -> {
            if (durationMs <= 0) applyDuration(videoView.getDuration() > 0 ? videoView.getDuration() : 1);
            videoView.seekTo(1);
            updateRangeText();
            statusText.setText("已载入，时长 " + timeText(durationMs) + "。拖入点/出点后导出，切点按关键帧就近对齐。");
        });
        videoView.setOnErrorListener((mp, what, extra) -> {
            statusText.setText("这个视频无法预览（编码不受系统支持），仍可尝试直接导出。");
            return true;
        });
    }

    /** 用 MediaMetadataRetriever 先拿到时长：即使系统预览不了这个编码，也还能按时间点导出。 */
    private void applyDurationProbe(Uri uri) {
        pool.execute(() -> {
            android.media.MediaMetadataRetriever retriever = new android.media.MediaMetadataRetriever();
            int probed = 0;
            try {
                retriever.setDataSource(this, uri);
                String d = retriever.extractMetadata(
                        android.media.MediaMetadataRetriever.METADATA_KEY_DURATION);
                if (d != null) probed = Integer.parseInt(d);
            } catch (Exception ignored) {
            } finally {
                try { retriever.release(); } catch (Exception ignored) { }
            }
            final int duration = probed;
            if (duration <= 0) return;
            ui.post(() -> {
                if (videoUri == null || !videoUri.equals(uri)) return;
                if (durationMs > 0) return;
                applyDuration(duration);
                statusText.setText("已读取时长 " + timeText(duration) + "。拖入点和出点，然后点导出。");
            });
        });
    }

    private void applyDuration(int duration) {
        durationMs = Math.max(1, duration);
        startBar.setEnabled(true);
        endBar.setEnabled(true);
        startBar.setMax(durationMs);
        endBar.setMax(durationMs);
        startBar.setProgress(0);
        endBar.setProgress(durationMs);
        updateRangeText();
    }

    private void togglePlay() {
        if (videoUri == null) {
            Toast.makeText(this, "请先选择视频", Toast.LENGTH_SHORT).show();
            return;
        }
        if (videoView.isPlaying()) {
            videoView.pause();
            playButton.setText("播放");
            return;
        }
        int start = startBar.getProgress();
        if (videoView.getCurrentPosition() < start
                || videoView.getCurrentPosition() >= endBar.getProgress()) {
            videoView.seekTo(start);
        }
        videoView.start();
        playButton.setText("暂停");
    }

    private void updateRangeText() {
        if (durationMs <= 0) return;
        int start = startBar.getProgress();
        int end = endBar.getProgress();
        rangeText.setText("入点 " + timeText(start) + " · 出点 " + timeText(end)
                + " · 保留 " + timeText(Math.max(0, end - start)));
    }

    private static String timeText(int ms) {
        int totalSec = ms / 1000;
        return String.format(Locale.CHINA, "%02d:%02d", totalSec / 60, totalSec % 60);
    }

    private void startExport() {
        if (videoUri == null || durationMs <= 0) {
            Toast.makeText(this, "请先选择视频", Toast.LENGTH_SHORT).show();
            return;
        }
        if (exporting) return;
        int start = startBar.getProgress();
        int end = endBar.getProgress();
        if (end - start < 200) {
            Toast.makeText(this, "保留区间太短，至少 0.2 秒", Toast.LENGTH_SHORT).show();
            return;
        }

        exporting = true;
        exportButton.setEnabled(false);
        progressBar.setVisibility(View.VISIBLE);
        progressBar.setProgress(0);
        statusText.setText("正在导出…");

        Uri source = videoUri;
        pool.execute(() -> {
            try {
                String outName = "聚合剪辑_" + new SimpleDateFormat("yyyyMMdd_HHmmss", Locale.CHINA)
                        .format(new Date()) + ".mp4";
                Uri result = trim(source, start, end, outName);
                ui.post(() -> {
                    exporting = false;
                    exportButton.setEnabled(true);
                    progressBar.setVisibility(View.GONE);
                    statusText.setText("导出完成：" + outName + "，已存到相册的「聚合剪辑」文件夹。");
                    Toast.makeText(this, "导出完成，已存到相册", Toast.LENGTH_LONG).show();
                });
            } catch (Exception e) {
                ui.post(() -> {
                    exporting = false;
                    exportButton.setEnabled(true);
                    progressBar.setVisibility(View.GONE);
                    statusText.setText("导出失败：" + e.getMessage());
                });
            }
        });
    }

    private Uri trim(Uri src, int startMs, int endMs, String outName) throws IOException {
        if ("file".equals(src.getScheme())) {
            return trimToFile(src, startMs, endMs, outName);
        }
        return trimToGallery(src, startMs, endMs, outName);
    }

    private void mux(MediaExtractor extractor, MediaMuxer muxer, int startMs, int endMs) {
        int trackCount = extractor.getTrackCount();
        int[] map = new int[trackCount];
        for (int i = 0; i < trackCount; i++) {
            MediaFormat format = extractor.getTrackFormat(i);
            extractor.selectTrack(i);
            map[i] = muxer.addTrack(format);
        }
        muxer.start();

        long startUs = startMs * 1000L;
        long endUs = endMs * 1000L;
        extractor.seekTo(startUs, MediaExtractor.SEEK_TO_PREVIOUS_SYNC);

        // 每条轨各自从自己的第一个样本开始计时，音画相对关系保持不变，
        // 又不会因为音频比视频早/晚而出现整体错位。
        long[] originOf = new long[trackCount];
        for (int i = 0; i < trackCount; i++) originOf[i] = -1;

        ByteBuffer buffer = ByteBuffer.allocateDirect(16 * 1024 * 1024);
        MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();
        while (true) {
            int track = extractor.getSampleTrackIndex();
            if (track < 0) break;
            long time = extractor.getSampleTime();
            if (time < 0 || time > endUs) break;
            buffer.clear();
            int size = extractor.readSampleData(buffer, 0);
            if (size < 0) break;
            if (originOf[track] < 0) originOf[track] = time;
            info.offset = 0;
            info.size = size;
            info.presentationTimeUs = Math.max(0, time - originOf[track]);
            info.flags = extractor.getSampleFlags() & MediaCodec.BUFFER_FLAG_KEY_FRAME;
            muxer.writeSampleData(map[track], buffer, info);
            extractor.advance();
        }
    }

    private Uri trimToGallery(Uri src, int startMs, int endMs, String outName) throws IOException {
        MediaExtractor extractor = new MediaExtractor();
        MediaMuxer muxer = null;
        ParcelFileDescriptor pfd = null;
        try {
            extractor.setDataSource(this, src, null);
            ContentValues values = new ContentValues();
            values.put(MediaStore.Video.Media.DISPLAY_NAME, outName);
            values.put(MediaStore.Video.Media.MIME_TYPE, "video/mp4");
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                values.put(MediaStore.Video.Media.RELATIVE_PATH, "Movies/聚合剪辑");
                values.put(MediaStore.Video.Media.IS_PENDING, 1);
            }
            Uri outUri = getContentResolver().insert(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, values);
            if (outUri == null) throw new IOException("无法在相册创建文件");
            pfd = getContentResolver().openFileDescriptor(outUri, "w");
            if (pfd == null) throw new IOException("无法写入相册文件");
            muxer = new MediaMuxer(pfd.getFileDescriptor(), MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
            mux(extractor, muxer, startMs, endMs);
            muxer.stop();
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                ContentValues done = new ContentValues();
                done.put(MediaStore.Video.Media.IS_PENDING, 0);
                getContentResolver().update(outUri, done, null, null);
            }
            return outUri;
        } finally {
            try { if (muxer != null) muxer.release(); } catch (Exception ignored) { }
            try { if (pfd != null) pfd.close(); } catch (Exception ignored) { }
            extractor.release();
        }
    }

    private Uri trimToFile(Uri src, int startMs, int endMs, String outName) throws IOException {
        File dir = new File(getExternalFilesDir(null), "导出");
        if (!dir.exists()) dir.mkdirs();
        File out = new File(dir, outName);
        MediaExtractor extractor = new MediaExtractor();
        MediaMuxer muxer = null;
        try {
            extractor.setDataSource(src.getPath());
            muxer = new MediaMuxer(out.getAbsolutePath(), MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
            mux(extractor, muxer, startMs, endMs);
            muxer.stop();
        } finally {
            try { if (muxer != null) muxer.release(); } catch (Exception ignored) { }
            extractor.release();
        }
        MediaScannerConnection.scanFile(this, new String[]{out.getAbsolutePath()}, null, null);
        return Uri.fromFile(out);
    }

    private class SimpleSeekListener implements SeekBar.OnSeekBarChangeListener {
        @Override public void onProgressChanged(SeekBar seekBar, int progress, boolean fromUser) { }
        @Override public void onStartTrackingTouch(SeekBar seekBar) { }
        @Override public void onStopTrackingTouch(SeekBar seekBar) { }
    }

    @Override
    protected void onDestroy() {
        ui.removeCallbacks(ticker);
        try { videoView.stopPlayback(); } catch (Exception ignored) { }
        pool.shutdown();
        super.onDestroy();
    }
}


