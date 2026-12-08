package com.hyh.juhejianji;

import android.app.Activity;
import android.content.ContentValues;
import android.content.Intent;
import android.database.Cursor;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.provider.MediaStore;
import android.util.Base64;
import android.view.ViewGroup;
import android.webkit.CookieManager;
import android.webkit.DownloadListener;
import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.FrameLayout;
import android.widget.ProgressBar;
import android.widget.Toast;

import java.io.File;
import java.io.FileOutputStream;
import java.io.OutputStream;

/** 在线编辑器容器：编辑器本体是官网上的网页版，这里只负责打开它、支持选素材和返回。 */
public class EditorActivity extends Activity {

    private static final String EDITOR_URL = "https://hyh7891.github.io/juhejianji/editor/";
    private static final int REQ_PICK_FILE = 21;

    private WebView webView;
    private ProgressBar progress;
    private ValueCallback<Uri[]> fileCallback;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().setStatusBarColor(Color.parseColor("#0e0c13"));
        getWindow().setNavigationBarColor(Color.parseColor("#0e0c13"));

        FrameLayout root = new FrameLayout(this);
        root.setBackgroundColor(Color.parseColor("#0e0c13"));

        webView = new WebView(this);
        webView.setBackgroundColor(Color.parseColor("#0e0c13"));
        webView.setLayoutParams(new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));

        WebSettings s = webView.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setDatabaseEnabled(true);
        s.setMediaPlaybackRequiresUserGesture(false);
        s.setLoadWithOverviewMode(true);
        s.setUseWideViewPort(true);
        s.setSupportZoom(false);
        s.setMixedContentMode(WebSettings.MIXED_CONTENT_COMPATIBILITY_MODE);
        s.setCacheMode(WebSettings.LOAD_DEFAULT);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.LOLLIPOP) {
            CookieManager.getInstance().setAcceptThirdPartyCookies(webView, true);
        }

        webView.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView view, String url) {
                if (url != null && url.startsWith("https://hyh7891.github.io/juhejianji")) return false;
                try {
                    startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(url)));
                } catch (Exception ignored) {
                }
                return true;
            }
        });

        webView.setWebChromeClient(new WebChromeClient() {
            @Override
            public boolean onShowFileChooser(WebView view, ValueCallback<Uri[]> callback,
                                             FileChooserParams params) {
                fileCallback = callback;
                try {
                    Intent intent = new Intent(Intent.ACTION_OPEN_DOCUMENT);
                    intent.addCategory(Intent.CATEGORY_OPENABLE);
                    String[] accept = params.getAcceptTypes();
                    intent.setType(accept != null && accept.length > 0 && accept[0].startsWith("video")
                            ? "video/*" : "*/*");
                    intent.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, params.getMode() == FileChooserParams.MODE_OPEN_MULTIPLE);
                    startActivityForResult(intent, REQ_PICK_FILE);
                    return true;
                } catch (Exception e) {
                    if (fileCallback != null) {
                        fileCallback.onReceiveValue(null);
                        fileCallback = null;
                    }
                    return false;
                }
            }
        });

        webView.setDownloadListener(new DownloadListener() {
            @Override
            public void onDownloadStart(String url, String userAgent, String contentDisposition,
                                        String mimetype, long contentLength) {
                // 导出的视频文件交给系统下载/浏览器处理
                try {
                    startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(url)));
                } catch (Exception ignored) {
                }
            }
        });

        progress = new ProgressBar(this, null, android.R.attr.progressBarStyleHorizontal);
        progress.setMax(100);
        FrameLayout.LayoutParams plp = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, dp(3));
        plp.gravity = android.view.Gravity.TOP;
        root.addView(webView);
        root.addView(progress, plp);

        webView.addJavascriptInterface(new SaveBridge(), "JuheBridge");
        setContentView(root);
        webView.loadUrl(EDITOR_URL);
    }

    /** 网页版导出时把成品流式交给系统相册，避免 WebView 存不了 blob 文件。 */
    private class SaveBridge {
        private File temp;
        private OutputStream out;

        @JavascriptInterface
        public String beginSave(String name, String mime) {
            try {
                endQuietly();
                temp = new File(getCacheDir(), "export_" + System.currentTimeMillis());
                out = new FileOutputStream(temp);
                return "ok";
            } catch (Exception e) {
                return "err:" + e.getMessage();
            }
        }

        @JavascriptInterface
        public boolean appendChunk(String base64) {
            if (out == null || base64 == null) return false;
            try {
                byte[] bytes = Base64.decode(base64, Base64.DEFAULT);
                out.write(bytes);
                return true;
            } catch (Exception e) {
                return false;
            }
        }

        @JavascriptInterface
        public String endSave(String name, String mime) {
            try {
                if (out == null) return "err:没有开始保存";
                out.flush();
                out.close();
                out = null;
                Uri uri = publish(name, mime, temp);
                temp.delete();
                temp = null;
                if (uri == null) return "err:写入相册失败";
                runOnUiThread(() -> Toast.makeText(EditorActivity.this,
                        "已保存到相册 Movies/聚合剪辑", Toast.LENGTH_LONG).show());
                return "ok:" + uri;
            } catch (Exception e) {
                endQuietly();
                return "err:" + e.getMessage();
            }
        }

        private void endQuietly() {
            try { if (out != null) out.close(); } catch (Exception ignored) { }
            out = null;
            try { if (temp != null && temp.exists()) temp.delete(); } catch (Exception ignored) { }
            temp = null;
        }
    }

    private Uri publish(String name, String mime, File src) {
        ContentValues values = new ContentValues();
        values.put(MediaStore.Video.Media.DISPLAY_NAME, name);
        values.put(MediaStore.Video.Media.MIME_TYPE,
                mime != null && mime.contains("mp4") ? "video/mp4" : "video/webm");
        values.put(MediaStore.Video.Media.RELATIVE_PATH, "Movies/聚合剪辑");
        values.put(MediaStore.Video.Media.IS_PENDING, 1);
        Uri collection = Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q
                ? MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
                : MediaStore.Video.Media.EXTERNAL_CONTENT_URI;
        Uri target = getContentResolver().insert(collection, values);
        if (target == null) return null;
        try (OutputStream os = getContentResolver().openOutputStream(target)) {
            if (os == null) return null;
            java.io.FileInputStream in = new java.io.FileInputStream(src);
            byte[] buf = new byte[8192];
            int n;
            while ((n = in.read(buf)) > 0) os.write(buf, 0, n);
            in.close();
        } catch (Exception e) {
            return null;
        }
        values.clear();
        values.put(MediaStore.Video.Media.IS_PENDING, 0);
        getContentResolver().update(target, values, null, null);
        return target;
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        if (requestCode == REQ_PICK_FILE) {
            if (fileCallback == null) { super.onActivityResult(requestCode, resultCode, data); return; }
            Uri[] result = null;
            if (resultCode == RESULT_OK && data != null) {
                if (data.getClipData() != null) {
                    int count = data.getClipData().getItemCount();
                    result = new Uri[count];
                    for (int i = 0; i < count; i++) result[i] = data.getClipData().getItemAt(i).getUri();
                } else if (data.getData() != null) {
                    result = new Uri[]{data.getData()};
                }
            }
            fileCallback.onReceiveValue(result);
            fileCallback = null;
            return;
        }
        super.onActivityResult(requestCode, resultCode, data);
    }

    @Override
    public void onBackPressed() {
        if (webView != null && webView.canGoBack()) webView.goBack();
        else super.onBackPressed();
    }

    @Override
    protected void onDestroy() {
        if (webView != null) {
            try { webView.loadUrl("about:blank"); webView.destroy(); } catch (Exception ignored) { }
            webView = null;
        }
        super.onDestroy();
    }

    private int dp(int value) {
        return (int) (value * getResources().getDisplayMetrics().density + 0.5f);
    }
}
