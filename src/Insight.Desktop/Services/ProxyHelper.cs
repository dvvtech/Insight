using System.Net;
using System.Net.Http;
using Insight.Desktop.Models;

namespace Insight.Desktop.Services;

public static class ProxyHelper
{
    /// <summary>
    /// Возвращает адрес прокси для --proxy (с логином/паролем, если заданы) или null, если прокси выключен.
    /// </summary>
    public static string? BuildProxyUrl(AppSettings settings)
    {
        if (!settings.UseProxy || string.IsNullOrWhiteSpace(settings.ProxyUrl))
            return null;

        var raw = settings.ProxyUrl.Trim();
        var scheme = "http";
        if (raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            scheme = "https";
            raw = raw["https://".Length..];
        }
        else if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            raw = raw["http://".Length..];
        }
        else if (raw.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase))
        {
            scheme = "socks5";
            raw = raw["socks5://".Length..];
        }

        raw = raw.TrimEnd('/');

        var credentials = string.Empty;
        if (!string.IsNullOrWhiteSpace(settings.ProxyLogin))
        {
            credentials = string.IsNullOrWhiteSpace(settings.ProxyPassword)
                ? $"{Uri.EscapeDataString(settings.ProxyLogin)}@"
                : $"{Uri.EscapeDataString(settings.ProxyLogin)}:{Uri.EscapeDataString(settings.ProxyPassword)}@";
        }

        return $"{scheme}://{credentials}{raw}";
    }

    public static HttpClient CreateHttpClient(AppSettings settings, TimeSpan timeout)
    {
        var handler = new HttpClientHandler();

        if (settings.UseProxy && !string.IsNullOrWhiteSpace(settings.ProxyUrl))
        {
            var raw = settings.ProxyUrl.Trim();
            if (!raw.Contains("://", StringComparison.Ordinal))
                raw = "http://" + raw;

            var proxyUri = new Uri(raw);
            var proxy = new WebProxy(proxyUri);

            if (!string.IsNullOrWhiteSpace(settings.ProxyLogin))
            {
                proxy.Credentials = new NetworkCredential(settings.ProxyLogin, settings.ProxyPassword);
            }

            handler.Proxy = proxy;
            handler.UseProxy = true;
        }
        else
        {
            handler.UseProxy = false;
        }

        return new HttpClient(handler)
        {
            Timeout = timeout
        };
    }
}
