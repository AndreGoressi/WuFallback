using System.Runtime.InteropServices;

namespace WuFallback.Core;

/// <summary>
/// Sucht und installiert Updates über die Windows Update Agent API (COM, spät gebunden).
/// Schlägt der normale Weg fehl, greifen Rückfall-Stufen (siehe InstallOneAsync).
/// </summary>
public sealed class UpdateEngine
{
    readonly dynamic _session;

    public UpdateEngine()
    {
        _session = Create("Microsoft.Update.Session");
    }

    internal static dynamic Create(string progId)
    {
        var type = Type.GetTypeFromProgID(progId, throwOnError: true)!;
        return Activator.CreateInstance(type)!;
    }

    static void Say(IProgress<string>? progress, string message)
    {
        Log.Write(message);
        progress?.Report(message.Trim());
    }

    // ───────────────────────── Suche ─────────────────────────

    public Task<List<UpdateItem>> SearchAsync(bool includeDrivers = false, CancellationToken ct = default) =>
        Task.Run(() => SearchCore(includeDrivers), ct);

    List<UpdateItem> SearchCore(bool includeDrivers)
    {
        var criteria = includeDrivers
            ? "IsInstalled=0 and IsHidden=0"
            : "IsInstalled=0 and IsHidden=0 and Type='Software'";

        try
        {
            // 2 = ssWindowsUpdate: direkt bei Microsoft suchen, auch wenn eine WSUS-Richtlinie gesetzt ist
            return SearchWith(criteria, serverSelection: 2);
        }
        catch (COMException ex)
        {
            Log.Write($"Suche über Windows-Update-Server fehlgeschlagen ({Hr.Hex(ex.HResult)}) – versuche Standardquelle …");
            return SearchWith(criteria, serverSelection: 0);
        }
    }

    List<UpdateItem> SearchWith(string criteria, int serverSelection)
    {
        dynamic searcher = _session.CreateUpdateSearcher();
        searcher.ServerSelection = serverSelection;
        dynamic result = searcher.Search(criteria);
        dynamic updates = result.Updates;
        int count = updates.Count;

        var list = new List<UpdateItem>(count);
        for (int i = 0; i < count; i++)
        {
            object o = updates.Item(i);
            list.Add(ToItem(o));
        }
        return list;
    }

    static UpdateItem ToItem(object o)
    {
        dynamic u = o;
        string title = u.Title;

        string kb = "";
        try
        {
            dynamic ids = u.KBArticleIDs;
            if ((int)ids.Count > 0) kb = "KB" + (string)ids.Item(0);
        }
        catch { }

        long size = 0;
        try { size = Convert.ToInt64((object)u.MaxDownloadSize); } catch { }

        bool isDriver = false;
        try { isDriver = (int)u.Type == 2; } catch { }

        bool downloaded = false;
        try { downloaded = (bool)u.IsDownloaded; } catch { }

        bool isUpgrade = false;
        try
        {
            dynamic cats = u.Categories;
            int n = cats.Count;
            for (int j = 0; j < n; j++)
            {
                string name = cats.Item(j).Name;
                if (name == "Upgrades") isUpgrade = true;
            }
        }
        catch { }

        bool isDefender = kb == "KB2267602"
            || title.Contains("Security Intelligence", StringComparison.OrdinalIgnoreCase);

        return new UpdateItem
        {
            Title = title,
            Kb = kb,
            Size = size,
            IsDriver = isDriver,
            IsUpgrade = isUpgrade,
            IsDefenderDefinition = isDefender,
            IsDownloaded = downloaded,
            Com = o,
        };
    }

    // ───────────────────────── Installation ─────────────────────────

    public async Task<List<InstallOutcome>> InstallAsync(
        IReadOnlyList<UpdateItem> items, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var outcomes = new List<InstallOutcome>();
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            outcomes.Add(await InstallOneAsync(item, progress, ct).ConfigureAwait(false));
        }
        return outcomes;
    }

    async Task<InstallOutcome> InstallOneAsync(UpdateItem item, IProgress<string>? p, CancellationToken ct)
    {
        var problems = new List<string>();
        Say(p, $"▶ {item.Title}");

        // Stufe 1: normaler Weg (Download + Installation über die Windows Update Agent API)
        var r = await Task.Run(() => TryWua(item, p), ct).ConfigureAwait(false);
        if (r.Success) return r;
        problems.Add("Windows Update Agent: " + r.Detail);
        Say(p, "  ✖ " + r.Detail);

        // Stufe 2: Defender-Signaturen direkt über MpCmdRun bzw. mpam-fe.exe
        if (item.IsDefenderDefinition)
        {
            var d = await DefenderFallback.RunAsync(m => Say(p, m), ct).ConfigureAwait(false);
            if (d.Ok)
            {
                Say(p, "  ✔ " + d.Detail);
                return new InstallOutcome(item.Title, true, d.Detail, false);
            }
            problems.Add("Defender-Rückfall: " + d.Detail);
        }

        // Stufe 3: Dateien selbst laden, in den Update-Cache legen, dann erneut installieren
        var m3 = await TryManualDownloadAsync(item, p, ct).ConfigureAwait(false);
        if (m3.Success) return m3;
        problems.Add("Manueller Download: " + m3.Detail);

        var query = item.Kb.Length > 0 ? item.Kb : item.Title;
        var detail = string.Join(" | ", problems)
            + $" | Manuell: https://www.catalog.update.microsoft.com/Search.aspx?q={Uri.EscapeDataString(query)}";
        Say(p, $"✖ {item.Title} konnte nicht installiert werden.");
        return new InstallOutcome(item.Title, false, detail, false);
    }

    static InstallOutcome Fail(UpdateItem item, string detail) =>
        new(item.Title, false, detail.Trim(), false);

    InstallOutcome TryWua(UpdateItem item, IProgress<string>? p)
    {
        try
        {
            dynamic u = item.Com;
            try { if (!(bool)u.EulaAccepted) u.AcceptEula(); } catch { }

            dynamic coll = Create("Microsoft.Update.UpdateColl");
            coll.Add(u);

            if (!(bool)u.IsDownloaded)
            {
                Say(p, "  Download über Windows Update Agent …");
                dynamic downloader = _session.CreateUpdateDownloader();
                downloader.Updates = coll;
                dynamic dr = downloader.Download();
                int dcode = dr.ResultCode;            // 2 = erfolgreich
                if (dcode != 2 && !(bool)u.IsDownloaded)
                {
                    int hr = dr.HResult;
                    return Fail(item, $"Download fehlgeschlagen (Code {dcode}, {Hr.Hex(hr)}) {Hr.Hint(hr)}");
                }
            }

            Say(p, "  Installation …");
            dynamic installer = _session.CreateUpdateInstaller();
            installer.Updates = coll;
            installer.AllowSourcePrompts = false;
            try { installer.ForceQuiet = true; } catch { }
            dynamic ir = installer.Install();
            int icode = ir.ResultCode;                // 2 = erfolgreich
            if (icode == 2)
            {
                bool reboot = ir.RebootRequired;
                Say(p, "  ✔ installiert" + (reboot ? " (Neustart erforderlich)" : ""));
                return new InstallOutcome(item.Title, true, "über Windows Update Agent installiert", reboot);
            }

            int ihr = ir.HResult;
            return Fail(item, $"Installation fehlgeschlagen (Code {icode}, {Hr.Hex(ihr)}) {Hr.Hint(ihr)}");
        }
        catch (COMException ex)
        {
            return Fail(item, $"{Hr.Hex(ex.HResult)} {ex.Message.Trim()} {Hr.Hint(ex.HResult)}");
        }
        catch (Exception ex)
        {
            return Fail(item, ex.Message);
        }
    }

    /// <summary>
    /// Umgeht BITS/den WUA-Downloader: lädt die Update-Dateien per HTTP und legt sie mit
    /// IUpdate.CopyToCache in den Update-Cache. Die Hashprüfung übernimmt die Windows Update Agent API.
    /// Best effort – nicht für jedes Update stehen Download-URLs vorab zur Verfügung.
    /// </summary>
    async Task<InstallOutcome> TryManualDownloadAsync(UpdateItem item, IProgress<string>? p, CancellationToken ct)
    {
        string? tmp = null;
        try
        {
            var urls = CollectUrls(item.Com);
            if (urls.Count == 0) return Fail(item, "keine Download-URLs verfügbar");

            tmp = Directory.CreateTempSubdirectory("wufb_").FullName;
            var files = new List<string>();
            foreach (var url in urls)
            {
                ct.ThrowIfCancellationRequested();
                var name = Path.GetFileName(new Uri(url).LocalPath);
                var dest = Path.Combine(tmp, name);
                Say(p, $"  Lade {name} …");
                await Net.DownloadAsync(url, dest, ct).ConfigureAwait(false);
                files.Add(dest);
            }

            dynamic fileColl = Create("Microsoft.Update.StringColl");
            foreach (var f in files) fileColl.Add(f);
            dynamic u = item.Com;
            u.CopyToCache(fileColl);

            Say(p, "  Dateien im Update-Cache abgelegt – installiere …");
            return await Task.Run(() => TryWua(item, p), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (COMException ex)
        {
            return Fail(item, $"{Hr.Hex(ex.HResult)} {ex.Message.Trim()}");
        }
        catch (Exception ex)
        {
            return Fail(item, ex.Message);
        }
        finally
        {
            if (tmp != null)
            {
                try { Directory.Delete(tmp, recursive: true); } catch { }
            }
        }
    }

    static List<string> CollectUrls(object com)
    {
        var urls = new List<string>();
        AddUrls(com, urls);
        try
        {
            dynamic u = com;
            dynamic bundled = u.BundledUpdates;
            int n = bundled.Count;
            for (int i = 0; i < n; i++)
            {
                object b = bundled.Item(i);
                AddUrls(b, urls);
            }
        }
        catch { }
        return urls.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    static void AddUrls(object com, List<string> urls)
    {
        try
        {
            dynamic u = com;
            dynamic contents = u.DownloadContents;
            int n = contents.Count;
            for (int i = 0; i < n; i++)
            {
                dynamic c = contents.Item(i);
                try { if ((bool)c.IsDeltaCompressedContent) continue; } catch { }
                string url = c.DownloadUrl;
                if (!string.IsNullOrWhiteSpace(url)) urls.Add(url);
            }
        }
        catch { }
    }
}
