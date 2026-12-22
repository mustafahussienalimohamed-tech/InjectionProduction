package eg.gharabawy.production;

import android.app.Activity;
import android.app.AlertDialog;
import android.app.DownloadManager;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.os.Environment;
import android.print.PrintAttributes;
import android.print.PrintManager;
import android.view.WindowManager;
import android.webkit.CookieManager;
import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.EditText;
import android.widget.Toast;

import java.net.URI;

/** Thin shell around the company server's web app. All data and permissions live on the server. */
public class MainActivity extends Activity {
    private static final int PICK = 7;
    private WebView web;
    private String origin;
    private ValueCallback<Uri[]> chooser;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().setFlags(WindowManager.LayoutParams.FLAG_SECURE, WindowManager.LayoutParams.FLAG_SECURE);
        origin = getPreferences(MODE_PRIVATE).getString("origin", "");
        if (origin.isEmpty()) setup(); else open();
    }

    private void setup() {
        EditText field = new EditText(this);
        field.setHint("https://server.example.com");
        new AlertDialog.Builder(this).setTitle("عنوان خادم الشركة (HTTPS)").setView(field).setCancelable(false)
            .setPositiveButton("اتصال", (d, w) -> {
                try {
                    URI u = new URI(field.getText().toString().trim());
                    if (!"https".equals(u.getScheme()) || u.getHost() == null || u.getUserInfo() != null) throw new Exception();
                    origin = "https://" + u.getAuthority();
                    getPreferences(MODE_PRIVATE).edit().putString("origin", origin).apply();
                    open();
                } catch (Exception e) {
                    Toast.makeText(this, "أدخل عنوان HTTPS صحيحاً", Toast.LENGTH_LONG).show();
                    setup();
                }
            }).show();
    }

    private boolean inside(Uri u) {
        return u != null && (u.toString().equals(origin) || u.toString().startsWith(origin + "/"));
    }

    private void open() {
        web = new WebView(this);
        WebSettings s = web.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setAllowFileAccess(false);
        s.setAllowContentAccess(false);
        s.setMixedContentMode(WebSettings.MIXED_CONTENT_NEVER_ALLOW);
        web.addJavascriptInterface(new Object() {
            @JavascriptInterface public void print() { runOnUiThread(MainActivity.this::printPage); }
        }, "AndroidPrint");
        web.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView v, WebResourceRequest r) { return !inside(r.getUrl()); }
        });
        web.setWebChromeClient(new WebChromeClient() {
            @Override public boolean onShowFileChooser(WebView v, ValueCallback<Uri[]> cb, FileChooserParams p) {
                if (chooser != null) chooser.onReceiveValue(null);
                chooser = cb;
                try { startActivityForResult(p.createIntent(), PICK); } catch (Exception e) { chooser = null; return false; }
                return true;
            }
        });
        web.setDownloadListener((url, ua, cd, mime, len) -> {
            if (!inside(Uri.parse(url))) return;
            DownloadManager.Request r = new DownloadManager.Request(Uri.parse(url));
            r.addRequestHeader("Cookie", CookieManager.getInstance().getCookie(url));
            r.setMimeType(mime);
            r.setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED);
            r.setDestinationInExternalFilesDir(this, Environment.DIRECTORY_DOWNLOADS, android.webkit.URLUtil.guessFileName(url, cd, mime));
            ((DownloadManager) getSystemService(DOWNLOAD_SERVICE)).enqueue(r);
            Toast.makeText(this, "جار التنزيل", Toast.LENGTH_SHORT).show();
        });
        setContentView(web);
        web.loadUrl(origin + "/");
    }

    private void printPage() {
        PrintManager pm = (PrintManager) getSystemService(PRINT_SERVICE);
        pm.print("إنتاج الحقن", web.createPrintDocumentAdapter("injection"), new PrintAttributes.Builder().build());
    }

    @Override
    protected void onActivityResult(int code, int result, Intent data) {
        if (code == PICK && chooser != null) {
            chooser.onReceiveValue(android.webkit.WebChromeClient.FileChooserParams.parseResult(result, data));
            chooser = null;
        }
    }

    @Override
    public void onBackPressed() {
        if (web != null && web.canGoBack()) { web.goBack(); return; }
        new AlertDialog.Builder(this).setMessage("تغيير عنوان الخادم؟")
            .setPositiveButton("نعم", (d, w) -> {
                getPreferences(MODE_PRIVATE).edit().remove("origin").apply();
                CookieManager.getInstance().removeAllCookies(null);
                if (web != null) { web.destroy(); web = null; }
                setup();
            }).setNegativeButton("خروج من التطبيق", (d, w) -> finish()).show();
    }
}
