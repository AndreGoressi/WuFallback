namespace WuFallback.Core;

internal static class Net
{
    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
        {
            Timeout = TimeSpan.FromMinutes(30)
        };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("WuFallback/0.1");
        return c;
    }

    public static async Task DownloadAsync(string url, string destination, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var dst = File.Create(destination);
        await src.CopyToAsync(dst, ct).ConfigureAwait(false);
    }
}
