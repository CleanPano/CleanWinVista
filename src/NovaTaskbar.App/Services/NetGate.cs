using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;

namespace NovaTaskbar.App.Services;

/// <summary>
/// Único ponto de rede dos widgets. Só funciona com "Permitir widgets com internet" ligado, só HTTPS, com tempo-limite
/// curto, e registra no log apenas o host consultado (nunca chaves, nunca respostas) — inspirado no "privacy ledger"
/// do OpenDock; implementação própria.
/// </summary>
internal sealed class NetGate(SettingsService settings, ILogger<NetGate> log) : IDisposable
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(12),
        // Teto também para respostas sem Content-Length (chunked): o buffer nunca passa disso.
        MaxResponseContentBufferSize = 8 * 1024 * 1024,
    };

    public bool Allowed => settings.Current.Widgets.AllowNetwork;

    /// <summary>GET de texto; null se a rede estiver desligada, o endereço não for HTTPS ou a requisição falhar.</summary>
    public Task<string?> GetStringAsync(string url, IEnumerable<KeyValuePair<string, string>>? headers = null) =>
        SendAsync(HttpMethod.Get, url, headers, null);

    private async Task<string?> SendAsync(HttpMethod method, string url, IEnumerable<KeyValuePair<string, string>>? headers, HttpContent? body)
    {
        if (!Allowed || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
            return null;
        try
        {
            using var req = new HttpRequestMessage(method, uri) { Content = body };
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("CleanWinVista", "1.0"));
            foreach (var (k, v) in headers ?? []) req.Headers.TryAddWithoutValidation(k, v);
            using var res = await _http.SendAsync(req);
            log.LogInformation("Rede: {Host} → {Status}", uri.Host, (int)res.StatusCode);
            if (!res.IsSuccessStatusCode) return null;
            if (res.Content.Headers.ContentLength is > 4 * 1024 * 1024) return null;
            return await res.Content.ReadAsStringAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            log.LogInformation("Rede: {Host} falhou ({Error})", uri.Host, ex.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Home Assistant (ideia do CoolDock): mesmas regras, mas aceita http na rede de casa (IP privado, .local, .lan), porque a
    /// maioria das instalações não tem certificado. O endereço base é validado por <see cref="NovaTaskbar.Core.Tools.HomeAssistantRules.IsAllowedBase"/>.
    /// </summary>
    public async Task<string?> HomeAsync(string baseUrl, string path, string token, string? jsonBody = null)
    {
        if (!Allowed || !NovaTaskbar.Core.Tools.HomeAssistantRules.IsAllowedBase(baseUrl, out var baseUri) || baseUri is null || !path.StartsWith("/api/", StringComparison.Ordinal)) return null;
        var uri = new Uri(baseUri, path);
        if (uri.Host != baseUri.Host || uri.Scheme != baseUri.Scheme || uri.Port != baseUri.Port) return null;
        try
        {
            using var req = new HttpRequestMessage(jsonBody is null ? HttpMethod.Get : HttpMethod.Post, uri)
            {
                Content = jsonBody is null ? null : new StringContent(jsonBody, System.Text.Encoding.UTF8, "application/json"),
            };
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("CleanWinVista", "1.0"));
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
            using var res = await _http.SendAsync(req);
            log.LogInformation("Rede: {Host} → {Status}", uri.Host, (int)res.StatusCode);
            if (!res.IsSuccessStatusCode || res.Content.Headers.ContentLength is > 1024 * 1024) return null;
            return await res.Content.ReadAsStringAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            log.LogInformation("Rede: {Host} falhou ({Error})", uri.Host, ex.GetType().Name);
            return null;
        }
    }

    /// <summary>POST com corpo JSON (ex.: GraphQL do Linear); mesmas regras do GET.</summary>
    public Task<string?> PostJsonAsync(string url, string json, IEnumerable<KeyValuePair<string, string>>? headers = null) =>
        SendAsync(HttpMethod.Post, url, headers, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

    private readonly HttpClient _download = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromMinutes(10),
    };

    /// <summary>
    /// Baixa bytes (imagem, instalador). Segue até 4 redirecionamentos, todos HTTPS. <paramref name="widgetNetwork"/> = false
    /// para quem tem chave própria (atualizações), sem depender de "Permitir widgets com internet".
    /// </summary>
    public async Task<byte[]?> GetBytesAsync(string url, long maxBytes, bool widgetNetwork = true, IEnumerable<KeyValuePair<string, string>>? headers = null)
    {
        if (widgetNetwork && !Allowed) return null;
        for (int hop = 0; hop < 5; hop++)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo)) return null;
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                req.Headers.UserAgent.Add(new ProductInfoHeaderValue("CleanWinVista", "1.0"));
                foreach (var (k, v) in headers ?? []) req.Headers.TryAddWithoutValidation(k, v);
                using var res = await _download.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                log.LogInformation("Rede: {Host} → {Status}", uri.Host, (int)res.StatusCode);
                if ((int)res.StatusCode is >= 300 and < 400 && res.Headers.Location is { } loc)
                {
                    url = (loc.IsAbsoluteUri ? loc : new Uri(uri, loc)).ToString();
                    continue;
                }
                if (!res.IsSuccessStatusCode || res.Content.Headers.ContentLength > maxBytes) return null;
                await using var stream = await res.Content.ReadAsStreamAsync();
                using var ms = new MemoryStream();
                var buffer = new byte[81920];
                int n;
                while ((n = await stream.ReadAsync(buffer)) > 0)
                {
                    if (ms.Length + n > maxBytes) return null;
                    ms.Write(buffer, 0, n);
                }
                return ms.ToArray();
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
            {
                log.LogInformation("Rede: {Host} falhou ({Error})", uri.Host, ex.GetType().Name);
                return null;
            }
        }
        return null;
    }

    /// <summary>GET de texto sem depender de "Permitir widgets com internet" (atualizações, que têm opção própria).</summary>
    public async Task<string?> GetOwnStringAsync(string url, IEnumerable<KeyValuePair<string, string>>? headers = null)
    {
        var bytes = await GetBytesAsync(url, 4 * 1024 * 1024, widgetNetwork: false, headers);
        return bytes is null ? null : System.Text.Encoding.UTF8.GetString(bytes);
    }

    public void Dispose()
    {
        _http.Dispose();
        _download.Dispose();
    }
}
