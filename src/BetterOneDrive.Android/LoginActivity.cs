using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Services;
using Java.Interop;

namespace BetterOneDrive.Mobile;

/// <summary>
/// Microsoft official OneDrive web sign-in in an Android WebView. Once the OneDrive page stores
/// its web access token in localStorage and has a session cookie, the encrypted session is saved
/// to app-private storage and the activity finishes successfully.
/// </summary>
[Activity(
    Name = "BetterOneDrive.Mobile.LoginActivity",
    Exported = false,
    Label = "登录 Microsoft 账户",
    ConfigurationChanges = global::Android.Content.PM.ConfigChanges.Orientation | global::Android.Content.PM.ConfigChanges.ScreenSize | global::Android.Content.PM.ConfigChanges.KeyboardHidden)]
public sealed class LoginActivity : Activity
{
    private const string BridgeScript = """
        (function(){
          if (window.__bodBridge) { return; }
          window.__bodBridge = true;
          function readToken() {
            try {
              for (const k of Object.keys(localStorage)) {
                if (!k.startsWith('Identity.OAuth.')) continue;
                if (!k.toLowerCase().includes('https://api.onedrive.com')) continue;
                const raw = localStorage.getItem(k);
                if (!raw) continue;
                const p = JSON.parse(raw);
                if (p && typeof p.value === 'string' && p.value.length > 0) {
                  return { token: p.value, expiration: p.expiration || 0 };
                }
              }
            } catch (e) {}
            return null;
          }
          function push() {
            const t = readToken();
            if (!t) { return; }
            try { BetterOneDriveBridge.postMessage(JSON.stringify(t)); } catch (e) {}
          }
          push();
          setInterval(push, 900);
        })();
        """;

    private const string DesktopUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0";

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
        _status = new TextView(this) { Text = "请在下方登录 Microsoft 账户。登录完成后会自动返回。" };
        _status.SetPadding(36, 30, 36, 16);

        _webView = new WebView(this);
        var settings = _webView.Settings;
        if (settings is not null)
        {
            settings.JavaScriptEnabled = true;
            settings.DomStorageEnabled = true;
            settings.DatabaseEnabled = true;
            settings.UserAgentString = DesktopUserAgent;
        }

        CookieManager.Instance?.SetAcceptCookie(true);
        CookieManager.Instance?.SetAcceptThirdPartyCookies(_webView, true);
        _webView.SetWebViewClient(new LoginWebViewClient(this));
        _webView.AddJavascriptInterface(new AuthBridge(OnTokenPushed), "BetterOneDriveBridge");

        root.AddView(_status, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        root.AddView(_webView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        SetContentView(root);

        _webView.LoadUrl("https://onedrive.live.com/");
    }

    private void OnPageFinished(WebView? view, string? url)
    {
        if (_completed)
        {
            return;
        }

        _status?.Post(() =>
        {
            if (_status is not null && !_saving)
            {
                _status.Text = "正在检测 OneDrive 登录会话…";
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

        var cookie = CookieManager.Instance?.GetCookie("https://onedrive.live.com") ?? string.Empty;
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
