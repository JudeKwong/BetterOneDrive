using System;
using System.Text.Json;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Desktop.Services;

internal static class WebView2TokenReader
{
    /// <summary>
    /// Reads the access token that Microsoft's own OneDrive page keeps for its _api/v2.0 calls.
    /// The script runs inside the authenticated onedrive.live.com origin and returns only the
    /// token value and its expiry to the native app.
    /// </summary>
    public const string Script = """
        (() => {
          try {
            for (const key of Object.keys(localStorage)) {
              if (!key.startsWith('Identity.OAuth.')) continue;
              if (!key.toLowerCase().includes('https://api.onedrive.com')) continue;
              const raw = localStorage.getItem(key);
              if (!raw) continue;
              const parsed = JSON.parse(raw);
              if (!parsed || typeof parsed.value !== 'string' || parsed.value.length === 0) continue;
              return { token: parsed.value, expiration: parsed.expiration || 0 };
            }
          } catch {}
          return null;
        })()
        """;

    /// <summary>
    /// Injected once per document. It pushes the token to the native host instead of waiting for
    /// ExecuteScriptAsync, which can stall while Microsoft's login page is navigating.
    /// </summary>
    public const string BridgeScript = """
        (() => {
          if (window.__betterOneDriveAuthBridge) return;
          window.__betterOneDriveAuthBridge = true;

          const readToken = () => {
            try {
              for (const key of Object.keys(localStorage)) {
                if (!key.startsWith('Identity.OAuth.')) continue;
                if (!key.toLowerCase().includes('https://api.onedrive.com')) continue;
                const raw = localStorage.getItem(key);
                if (!raw) continue;
                const parsed = JSON.parse(raw);
                if (!parsed || typeof parsed.value !== 'string' || parsed.value.length === 0) continue;
                return { token: parsed.value, expiration: parsed.expiration || 0 };
              }
            } catch {}
            return null;
          };

          const push = () => {
            const token = readToken();
            if (!token) return;
            try {
              if (window.chrome && window.chrome.webview) {
                window.chrome.webview.postMessage(token);
              }
            } catch {}
          };

          push();
          setInterval(push, 900);
        })();
        """;

    public static WebAuthSession? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json == "null")
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("token", out var tokenValue)
                || tokenValue.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var token = tokenValue.GetString();
            if (string.IsNullOrWhiteSpace(token))
            {
                return null;
            }

            long expiration = 0;
            if (root.TryGetProperty("expiration", out var expirationValue))
            {
                if (expirationValue.ValueKind == JsonValueKind.Number)
                {
                    expirationValue.TryGetInt64(out expiration);
                }
                else if (expirationValue.ValueKind == JsonValueKind.String
                         && long.TryParse(expirationValue.GetString(), out var parsed))
                {
                    expiration = parsed;
                }
            }

            return WebAuthSession.FromMilliseconds(token, expiration);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}