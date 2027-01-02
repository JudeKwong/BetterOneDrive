using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using BetterOneDrive.Core.Auth;
using Java.Interop;

namespace BetterOneDrive.Mobile;

/// <summary>
/// Microsoft official OneDrive sign-in in the Android WebView. The default mobile User-Agent is
/// kept so OneDrive serves its mobile web experience. A page bridge watches the page's storage
/// for the OneDrive web token (desktop or mobile layout) and, once the session cookie is also
/// present, saves an encrypted session and finishes.
/// </summary>
[Activity(
    Name = "BetterOneDrive.Mobile.LoginActivity",
    Exported = false,
    Label = "登录 Microsoft 账户",
    ConfigurationChanges = global::Android.Content.PM.ConfigChanges.Orientation | global::Android.Content.PM.ConfigChanges.ScreenSize | global::Android.Content.PM.ConfigChanges.KeyboardHidden)]
public sealed class LoginActivity : Activity
{
    /// <summary>
    /// Reads the web access token from localStorage or sessionStorage. On the mobile OneDrive
    /// site the storage key can differ from the desktop value, so any "Identity.OAuth.*" entry
    /// with a non-empty token value is accepted, preferring OneDrive / api.onedrive.com scopes.
    /// </summary>
    private const string BridgeScript = """
        (function(){
          if (window.__bodBridge) { return; }
          window.__bodBridge = true;
          function readFrom(storage) {
            try {
              if (!storage) { return null; }
              var fallback = null;
              var keys = Object.keys(storage);
              for (var i = 0; i < keys.length; i++) {
                var k = keys[i];
                if (k.indexOf('Identity.OAuth.') !== 0) { continue; }
                var raw = storage.getItem(k);
                if (!raw) { continue; }
                var p = null;
                try { p = JSON.parse(raw); } catch (e) { continue; }
                if (!p || typeof p.value !== 'string' || p.value.length === 0) { continue; }
                var item = { token: p.value, expiration: p.expiration || 0 };
                var kl = k.toLowerCase();
                if (kl.indexOf('api.onedrive.com') >= 0 || kl.indexOf('onedrive.live.com') >= 0) { return item; }
                if (!fallback) { fallback = item; }
              }
              return fallback;
            } catch (e) { return null; }
          }
          function readToken() {
            var t = null;
            try { t = readFrom(window.localStorage); } catch (e) {}
            if (!t) { try { t = readFrom(window.sessionStorage); } catch (e) {} }
            return t;
          }
          function push() {
            var t = readToken();
            if (!t) { return; }
            try { BetterOneDriveBridge.postMessage(JSON.stringify(t)); } catch (e) {}
          }
          push();
          setInterval(push, 800);
        })();
        """;

    private static readonly string[] CookieUrls =
    [
        "https://onedrive.live.com",
        "https://onedrive.live.com/",
        "https://login.live.com"
    ];

    private const string MobileSignInUrl =
        "https://login.live.com/login.srf?wa=wsignin1.0&rpsnv=13&rver=7.0.6737.0"
        + "&wp=MBI_SSL&wreply=https%3A%2F%2Fonedrive.live.com%2F&lc=1033&id=250206";

    private TextView? _status;
    private WebView? _webView;
    private bool _saving;
    private bool _completed;
    private bool _addAccount;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        _addAccount = Intent?.GetBooleanExtra("addAccount", false) ?? false;
        Window?.SetFlags(WindowManagerFlags.KeepScreenOn, WindowManagerFlags.KeepScreenOn);

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetPadding(36, 24, 24, 12);
        header.SetGravity(GravityFlags.CenterVertical);

        _status = new TextView(this) { Text = "正在打开 OneDrive 手机版登录页…" };
        header.AddView(_status, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var cancel = new Button(this) { Text = "取消", ContentDescription = "取消登录" };
        cancel.Click += (_, _) =>
        {
            SetResult(Result.Canceled);
            Finish();
        };
        header.AddView(cancel, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        root.AddView(header, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _webView = new WebView(this);
        var settings = _webView.Settings;
        if (settings is not null)
        {
            settings.JavaScriptEnabled = true;
            settings.DomStorageEnabled = true;
            settings.DatabaseEnabled = true;
            settings.LoadWithOverviewMode = true;
            settings.UseWideViewPort = true;
            settings.SetSupportZoom(false);
            settings.BuiltInZoomControls = false;
            settings.DisplayZoomControls = false;
            // Do not override UserAgentString: keep Android WebView's default mobile User-Agent
            // so OneDrive serves the mobile web site and Microsoft's mobile sign-in flow.
        }

        CookieManager.Instance?.SetAcceptCookie(true);
        CookieManager.Instance?.SetAcceptThirdPartyCookies(_webView, true);

        if (_addAccount)
        {
            // Adding another account must not silently reuse the previous account's web session.
            CookieManager.Instance?.RemoveAllCookies(null);
            CookieManager.Instance?.Flush();
            WebStorage.Instance?.DeleteAllData();
            _status.Text = "请登录要添加的 Microsoft 账户（已清除上一个网页登录状态）";
        }

        _webView.SetWebViewClient(new LoginWebViewClient(this));
        _webView.AddJavascriptInterface(new AuthBridge(OnTokenPushed), "BetterOneDriveBridge");
        root.AddView(_webView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        SetContentView(root);

        // Keep the mobile entry URL: onedrive.live.com serves the responsive mobile experience.
        // Open Microsoft's sign-in endpoint directly (not the OneDrive marketing landing page);
        // with the default mobile User-Agent this uses the mobile sign-in flow and returns to
        // onedrive.live.com afterwards.
        _webView.LoadUrl(MobileSignInUrl);
    }

    private void OnPageStarted(WebView? view, string? url, Android.Graphics.Bitmap? favicon)
    {
        if (_completed || _saving)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_status is not null)
            {
                _status.Text = "正在加载登录页…";
            }
        });
    }

    private void OnPageFinished(WebView? view, string? url)
    {
        if (_completed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_status is not null && !_saving)
            {
                _status.Text = "请在页面中完成登录，正在检测 OneDrive 会话…";
            }
        });
        view?.EvaluateJavascript(BridgeScript, null);
    }

    private void OnTokenPushed(string tokenJson)
    {
        RunOnUiThread(() => HandleTokenOnUiThread(tokenJson));
    }

    private async void HandleTokenOnUiThread(string tokenJson)
    {
        if (_saving || _completed)
        {
            return;
        }

        string? cookie = null;
        foreach (var url in CookieUrls)
        {
            var value = CookieManager.Instance?.GetCookie(url);
            if (!string.IsNullOrWhiteSpace(value))
            {
                cookie = value;
                break;
            }
        }

        if (string.IsNullOrWhiteSpace(cookie))
        {
            return;
        }

        var session = AndroidSessionJson.ParseToken(tokenJson, cookie);
        if (session is null)
        {
            return;
        }

        _saving = true;
        if (_status is not null)
        {
            _status.Text = "已检测到 OneDrive 会话，正在加密保存…";
        }

        try
        {
            var provider = new AndroidSessionProvider(FilesDir!.AbsolutePath);
            if (_addAccount)
            {
                await provider.AddAccountAsync(session, "Microsoft 账号").ConfigureAwait(true);
            }
            else
            {
                await provider.SaveActiveSessionAsync(session).ConfigureAwait(true);
            }

            _completed = true;
            SetResult(Result.Ok);
            Finish();
        }
        catch (Exception ex)
        {
            _saving = false;
            if (_status is not null)
            {
                _status.Text = "保存登录会话失败：" + ex.Message;
            }
        }
    }

    protected override void OnDestroy()
    {
        try
        {
            _webView?.StopLoading();
            _webView?.Destroy();
        }
        catch (Exception)
        {
            // The WebView may already be detached.
        }

        _webView = null;
        base.OnDestroy();
    }

    private sealed class LoginWebViewClient : WebViewClient
    {
        private readonly LoginActivity _owner;

        public LoginWebViewClient(LoginActivity owner)
        {
            _owner = owner;
        }

        public override void OnPageStarted(WebView? view, string? url, Android.Graphics.Bitmap? favicon)
        {
            base.OnPageStarted(view, url, favicon);
            _owner.OnPageStarted(view, url, favicon);
        }

        public override void OnPageFinished(WebView? view, string? url)
        {
            base.OnPageFinished(view, url);
            _owner.OnPageFinished(view, url);
        }
    }

    private sealed class AuthBridge : Java.Lang.Object
    {
        private readonly Action<string> _onToken;

        public AuthBridge(Action<string> onToken)
        {
            _onToken = onToken;
        }

        [JavascriptInterface]
        [Export("postMessage")]
        public void PostMessage(string? message)
        {
            if (!string.IsNullOrEmpty(message))
            {
                _onToken(message!);
            }
        }
    }
}
