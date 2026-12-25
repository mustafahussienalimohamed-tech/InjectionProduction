package eg.gharabawy.production;
import android.app.*; import android.os.Bundle; import android.webkit.*; import android.widget.*; import java.net.URI;
public class MainActivity extends Activity {
 WebView web; String origin;
 public void onCreate(Bundle b){super.onCreate(b);origin=getPreferences(0).getString("origin","");if(origin.isEmpty())setup();else open();}
 void setup(){EditText field=new EditText(this);field.setHint("https://server.example.com");new AlertDialog.Builder(this).setTitle("عنوان خادم الشركة HTTPS").setView(field).setPositiveButton("اتصال",(d,w)->{try{URI u=new URI(field.getText().toString().trim());if(!"https".equals(u.getScheme())||u.getHost()==null||u.getUserInfo()!=null)throw new Exception();origin="https://"+u.getAuthority();getPreferences(0).edit().putString("origin",origin).apply();open();}catch(Exception e){Toast.makeText(this,"أدخل عنوان HTTPS صحيحاً",Toast.LENGTH_LONG).show();setup();}}).setCancelable(false).show();}
 void open(){web=new WebView(this);web.getSettings().setJavaScriptEnabled(true);web.getSettings().setDomStorageEnabled(true);web.setWebViewClient(new WebViewClient(){public boolean shouldOverrideUrlLoading(WebView v,WebResourceRequest r){return !r.getUrl().toString().startsWith(origin+"/");}});setContentView(web);web.loadUrl(origin+"/");}
 public boolean onCreateOptionsMenu(android.view.Menu m){m.add("تغيير الخادم");return true;}
 public void onBackPressed(){if(web!=null&&web.canGoBack())web.goBack();else new AlertDialog.Builder(this).setMessage("تغيير عنوان الخادم؟").setPositiveButton("نعم",(d,w)->{getPreferences(0).edit().remove("origin").apply();if(web!=null){android.webkit.CookieManager.getInstance().removeAllCookies(null);web.destroy();web=null;}setup();}).setNegativeButton("لا",null).show();}
}
