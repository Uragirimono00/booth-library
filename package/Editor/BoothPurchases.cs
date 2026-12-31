using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    /// <summary>
    /// Booth 구매 목록. 사용자 폴더(%LOCALAPPDATA%/BoothLibrary)에 두어 모든 프로젝트가 같이 쓴다.
    /// </summary>
    [InitializeOnLoad]
    public static class BoothPurchases
    {
        public const string LibraryUrl = "https://accounts.booth.pm/library";

        [Serializable]
        public class Item
        {
            public string itemId;
            public string name;
            public string shopName;
            public string shopUrl;
            public string price;
            public string boothCategory;
            public string thumbUrl;
            public bool gift;
            public string purchasedAt;
            public int purchaseOrder;
            public bool purchaseOrderKnown;
            public bool infoFetched;
            public List<string> tags = new List<string>();
            public List<string> files = new List<string>();
            public List<BoothDownload> downloads = new List<BoothDownload>();
            public bool fileManifestKnown;
            public int fileRevision;
            public string lastCheckedAt;
            public string lastFilesChangedAt;
            public List<string> previousFiles = new List<string>();

            public string Url { get { return "https://booth.pm/ja/items/" + itemId; } }
        }

        [Serializable]
        class FileData
        {
            public string fetchedAt;
            public string fullFetchedAt;
            public List<Item> items = new List<Item>();
        }

        [Serializable]
        public class PageResult
        {
            public bool ok;
            public bool login;
            public int status;
            public string html;
            public List<PageItem> items = new List<PageItem>();
        }

        [Serializable]
        public class PageItem
        {
            public string id;
            public string name;
            public string thumb;
            public string shop;
            public string shopUrl;
            public bool gift;
            public string purchasedAt;
            public List<string> files = new List<string>();
            public List<BoothDownload> downloads = new List<BoothDownload>();
        }

        static string _dirOverride;
        static FileData _data;
        static long observedFileTicks;
        static double nextSharedPoll;
        static CancellationTokenSource _cts;
        static FileStream syncLease;
        static readonly Dictionary<string, Texture2D> _thumbs = new Dictionary<string, Texture2D>();

        public static bool Busy { get; private set; }
        static string statusKey = "";
        static object[] statusArguments = new object[0];
        public static string Status { get { return L.F(statusKey, statusArguments); } }
        public static int Version { get; private set; }
        public static event Action Changed;
        static double nextDailyCheck;
        public static bool DailyChecks
        {
            get { return EditorPrefs.GetBool("BoothLibrary.dailyChecks", true); }
            set { EditorPrefs.SetBool("BoothLibrary.dailyChecks", value); }
        }

        public static void CheckIfDue()
        {
            if (Busy || BoothDownloads.Busy || !DailyChecks || Items.Count == 0) return;
            DateTime last;
            if (DateTime.TryParse(FullFetchedAt, out last) && (DateTime.Now - last).TotalHours < 24) return;
            string attempt = EditorPrefs.GetString("BoothLibrary.lastAutoCheckUtc", "");
            if (DateTime.TryParse(attempt, null, System.Globalization.DateTimeStyles.RoundtripKind, out last) && (DateTime.UtcNow - last.ToUniversalTime()).TotalHours < 24) return;
            var browser = BoothBrowser.Selected;
            if (browser == null || !Directory.Exists(browser.ProfileDir)) return;
            EditorPrefs.SetString("BoothLibrary.lastAutoCheckUtc", DateTime.UtcNow.ToString("o"));
            Sync(true, true);
        }

        // 에디터가 비활성 상태여도 비동기 작업을 에디터 스레드에서 이어 간다.
        sealed class EditorContext : SynchronizationContext
        {
            readonly ConcurrentQueue<Action> jobs = new ConcurrentQueue<Action>();
            public override SynchronizationContext CreateCopy() { return this; }
            public override void Post(SendOrPostCallback callback, object state) { jobs.Enqueue(() => callback(state)); }
            public void Tick()
            {
                Action job;
                int limit = 64;
                while (limit-- > 0 && jobs.TryDequeue(out job))
                {
                    var previous = Current;
                    SetSynchronizationContext(this);
                    try { job(); }
                    finally { SetSynchronizationContext(previous); }
                }
            }
        }
        static readonly EditorContext Context = new EditorContext();

        static BoothPurchases()
        {
            EditorApplication.update += Context.Tick;
            EditorApplication.update += () =>
            {
                if (EditorApplication.timeSinceStartup >= nextSharedPoll)
                {
                    nextSharedPoll = EditorApplication.timeSinceStartup + 5;
                    if (!Busy && _data != null && File.Exists(FilePath))
                    {
                        long stamp = File.GetLastWriteTimeUtc(FilePath).Ticks;
                        if (stamp != observedFileTicks)
                            try
                            {
                                var shared = JsonUtility.FromJson<FileData>(File.ReadAllText(FilePath, Encoding.UTF8));
                                if (shared != null && shared.items != null) { _data = shared; observedFileTicks = stamp; ClearThumbCache(); Version++; BoothAutoCatalog.AddMissingPurchases(); if (Changed != null) Changed(); }
                            }
                            catch (IOException) { }
                            catch (ArgumentException) { }
                    }
                }
                if (EditorApplication.timeSinceStartup < nextDailyCheck) return;
                nextDailyCheck = EditorApplication.timeSinceStartup + 3600;
                if (Resources.FindObjectsOfTypeAll<BoothLibraryWindow>().Length > 0) CheckIfDue();
            };
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                if (_cts != null) _cts.Cancel();
                if (syncLease != null) { syncLease.Dispose(); syncLease = null; }
                ClearThumbCache();
            };
        }

        static string Dir { get { return _dirOverride ?? BoothBrowser.UserDir; } }
        static string FilePath { get { return Path.Combine(Dir, "purchases.json"); } }
        static string ThumbDir { get { return Path.Combine(Dir, "purchase-thumbs"); } }

        public static void OverrideDir(string dir)
        {
            _dirOverride = dir;
            _data = null;
            Version++;
            ClearThumbCache();
        }

        static FileData Data
        {
            get
            {
                if (_data != null) return _data;
                try
                {
                    if (File.Exists(FilePath)) _data = JsonUtility.FromJson<FileData>(File.ReadAllText(FilePath, Encoding.UTF8));
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[부스 라이브러리] 구매 목록을 읽지 못했습니다: " + ex.Message);
                }
                if (_data == null) _data = new FileData();
                if (_data.items == null) _data.items = new List<Item>();
                observedFileTicks = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath).Ticks : 0;
                return _data;
            }
        }

        public static List<Item> Items { get { return Data.items; } }

        public static string FetchedAt { get { return Data.fetchedAt ?? ""; } }

        // 목록 전체를 마지막으로 읽은 때. 판매 파일이 바뀌었는지는 전체를 읽어야 알 수 있다.
        static string FullFetchedAt { get { return string.IsNullOrEmpty(Data.fullFetchedAt) ? FetchedAt : Data.fullFetchedAt; } }

        public static Item Find(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return null;
            foreach (var i in Data.items) if (i.itemId == itemId) return i;
            return null;
        }

        static void Save()
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(Data, true), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
            else File.Move(tmp, FilePath);
            observedFileTicks = File.GetLastWriteTimeUtc(FilePath).Ticks;
        }

        static void Notify(string status, params object[] arguments)
        {
            statusKey = status ?? "";
            statusArguments = arguments ?? new object[0];
            Version++;
            if (Changed != null) Changed();
        }

        // ---------- 불러오기 ----------

        public static void Cancel()
        {
            if (_cts != null) _cts.Cancel();
        }

        /// <summary>새로 산 상품만 읽는다. 로그인이 필요할 때만 브라우저 창을 띄워 로그인을 기다린다.</summary>
        public static void Sync() { Sync(false, false); }

        /// <summary>구매 목록을 처음부터 끝까지 다시 읽어 판매 파일이 바뀌었는지도 확인한다.</summary>
        public static void SyncAll() { Sync(false, true); }

        public static void Sync(bool headless, bool all)
        {
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(Context);
            try { SyncCore(headless, all); }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }

        public static void OnEditorContext(Action action)
        {
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(Context);
            try { action(); }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }

        static async void SyncCore(bool headless, bool all)
        {
            if (Busy || BoothDownloads.Busy) return;
            Busy = true;
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            BoothBrowser browser = null;
            bool merged = false;
            try
            {
                Directory.CreateDirectory(Dir);
                try { syncLease = new FileStream(Path.Combine(Dir, "purchases-sync.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { throw new IOException(L.T("다른 Unity 프로젝트에서 구매 목록을 동기화 중입니다.")); }
                _data = null;
                // 로그인이 남아 있으면 창 없이 읽고, 로그인이 필요할 때만 창을 띄운다.
                var selected = BoothBrowser.Selected;
                bool background = headless || (selected != null && Directory.Exists(selected.ProfileDir));
                Notify(background ? "구매 목록 여는 중…" : "브라우저 여는 중…");
                browser = await BoothBrowser.Launch(LibraryUrl, background, null, ct);
                if (background && !await BoothDownloads.WaitForDownloadSession(browser, ct))
                {
                    if (headless) throw new IOException(L.T("로그인이 필요합니다. 구매 목록 불러오기에서 로그인해 주세요."));
                    await browser.Close(); browser = null;
                    ct.ThrowIfCancellationRequested();
                    Notify("브라우저 여는 중…");
                    browser = await BoothBrowser.Launch(LibraryUrl, false, null, ct);
                    background = false;
                }
                if (!background) await WaitForLogin(browser, ct);
                bool newOnly = !all && Items.Count > 0;
                var found = await ReadAll(browser, ct, n => Notify("구매 목록 읽는 중… {0}개", n), newOnly);
                await browser.Close();
                browser = null;

                if (found.Count == 0)
                {
                    Notify("구매 목록에서 상품을 찾지 못했습니다");
                    return;
                }
                string lastFull = FullFetchedAt;
                int added = Merge(found); merged = true;
                Data.fetchedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                Data.fullFetchedAt = newOnly ? lastFull : Data.fetchedAt;
                Save();
                await FetchInfo(ct);
                Notify("폴더 연결 중…");
                var report = BoothAutoCatalog.Run();
                if (newOnly) Notify("새 상품 {0}개 · 폴더 {1}개 자동 연결 · 확인 필요 {2}개", added, report.linked, report.pending);
                else Notify("구매 {0}개 · 폴더 {1}개 자동 연결 · 확인 필요 {2}개", report.products, report.linked, report.pending);
            }
            catch (OperationCanceledException)
            {
                Notify("취소됨");
            }
            catch (Exception ex)
            {
                bool closed = ex is IOException || ex is System.Net.WebSockets.WebSocketException;
                if (closed && browser != null && !browser.Alive) Notify("브라우저 창이 닫혀서 멈춤");
                else Notify("실패: {0}", ex.Message);
                if (!closed) Debug.LogWarning("[부스 라이브러리] 구매 목록 불러오기 실패: " + ex);
            }
            finally
            {
                if (browser != null) browser.Dispose();
                if (merged) try { Save(); } catch { }
                if (syncLease != null) { syncLease.Dispose(); syncLease = null; }
                Busy = false;
                _cts = null;
                Notify(statusKey, statusArguments);
            }
        }

        public static async Task WaitForLogin(BoothBrowser browser, CancellationToken ct, Action<string> status = null)
        {
            var deadline = DateTime.UtcNow.AddMinutes(15);
            var lastNav = DateTime.MinValue;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var href = await browser.Eval("location.href") ?? "";
                if (href.StartsWith(LibraryUrl, StringComparison.OrdinalIgnoreCase))
                {
                    var ready = await browser.Eval("document.readyState") ?? "";
                    if (ready != "loading") return;
                }
                else
                {
                    if (status != null) status(L.T("브라우저 창에서 Booth 에 로그인해 주세요"));
                    else Notify("브라우저 창에서 Booth 에 로그인해 주세요");
                    // 로그인 뒤 다른 Booth 페이지로 돌아왔으면 구매 목록으로 보낸다.
                    if (IsLoggedInLanding(href) && (DateTime.UtcNow - lastNav).TotalSeconds > 5)
                    {
                        lastNav = DateTime.UtcNow;
                        await browser.Navigate(LibraryUrl);
                    }
                }
                if (DateTime.UtcNow > deadline) throw new TimeoutException(L.T("로그인을 기다리다 시간이 지났습니다."));
                await Task.Delay(1000, ct);
            }
        }

        internal static bool IsLoggedInLanding(string href)
        {
            Uri u;
            if (!Uri.TryCreate(href, UriKind.Absolute, out u)) return false;
            var host = u.Host.ToLowerInvariant();
            if (host == "booth.pm") return !u.AbsolutePath.Contains("sign_in");
            if (host == "accounts.booth.pm") return !u.AbsolutePath.StartsWith("/users") && !u.AbsolutePath.Contains("sign_in");
            return false;
        }

        /// <summary>로그인된 브라우저에서 구매 목록·선물 목록을 읽는다. newOnly 면 새 상품이 없는 쪽에서 멈춘다.</summary>
        public static async Task<List<PageItem>> ReadAll(BoothBrowser browser, CancellationToken ct, Action<int> progress, bool newOnly = false)
        {
            var found = new List<PageItem>();
            var seen = new HashSet<string>();
            foreach (var path in new[] { "/library", "/library/gifts" })
            {
                // 목록은 최근 것부터 나오므로, 한 쪽이 전부 아는 상품이면 그 뒤는 읽지 않는다.
                bool gifts = path != "/library";
                var known = newOnly ? new HashSet<string>(Data.items.Where(i => gifts || !i.gift).Select(i => i.itemId)) : null;
                string prev = null;
                for (int page = 1; page <= 400; page++)
                {
                    ct.ThrowIfCancellationRequested();
                    bool firstPage = path == "/library" && page == 1;
                    var json = await browser.Eval(PageScript(path + "?page=" + page, firstPage), true, 40000);
                    var r = string.IsNullOrEmpty(json) ? null : JsonUtility.FromJson<PageResult>(json);
                    if (r == null) throw new IOException(L.T("구매 목록 페이지를 읽지 못했습니다."));
                    if (!r.login) throw new IOException(L.T("로그인이 풀렸습니다. 다시 불러와 주세요."));
                    if (!r.ok)
                    {
                        if (path == "/library" && page == 1) throw new IOException(L.F("구매 목록 페이지가 열리지 않습니다 ({0}).", r.status));
                        break;
                    }
                    // 첫 쪽에서 상품이나 파일 이름을 못 찾았으면 페이지 구조가 다른 것이라, 원인을 볼 수 있게 남겨 둔다.
                    if (firstPage && !string.IsNullOrEmpty(r.html))
                    {
                        try
                        {
                            Directory.CreateDirectory(Dir);
                            File.WriteAllText(Path.Combine(Dir, "library-page-debug.html"), r.html, new UTF8Encoding(false));
                        }
                        catch { }
                    }
                    if (r.items == null || r.items.Count == 0) break;
                    var sig = string.Join(",", r.items.Select(i => i.id));
                    if (sig == prev) break;
                    prev = sig;
                    foreach (var it in r.items)
                    {
                        if (string.IsNullOrEmpty(it.id) || !seen.Add(it.id)) continue;
                        it.gift = path != "/library";
                        found.Add(it);
                    }
                    if (progress != null) progress(found.Count);
                    if (known != null && r.items.All(i => known.Contains(i.id))) break;
                    await Task.Delay(400, ct);
                }
            }
            return found;
        }

        /// <summary>구매 목록 한 쪽을 받아 상품 번호·이름·상점·파일 이름을 뽑는 스크립트.</summary>
        public static string PageScript(string pathAndQuery, bool keepPageIfNoFiles = false)
        {
            var complete = keepPageIfNoFiles ? "items.length && items.some(i => i.files.length)" : "items.length";
            return "(async () => {\n" +
                   "  const r = await fetch(" + BoothBrowser.Quote(pathAndQuery) + ", { credentials: 'include' });\n" +
                   "  const login = new URL(r.url).pathname.startsWith('/library');\n" +
                   "  if (!login || !r.ok) return JSON.stringify({ ok: false, login: login, status: r.status, items: [] });\n" +
                   "  const html = await r.text();\n" +
                   "  const doc = new DOMParser().parseFromString(html, 'text/html');\n" +
                   "  const items = (" + ExtractFunction + ")(doc);\n" +
                   "  return JSON.stringify({ ok: true, login: true, status: r.status, items: items, html: (" + complete + ") ? '' : html.slice(0, 800000) });\n" +
                   "})()";
        }

        // 클래스 이름에 기대지 않고 상품 링크(/items/번호)와 받기 단추(/downloadables/번호, 링크이거나 data-href)만으로 읽는다.
        public const string ExtractFunction = @"function (doc) {
  const idOf = a => { const m = /\/items\/(\d+)/.exec(a.getAttribute('href') || ''); return m ? m[1] : null; };
  const links = Array.from(doc.querySelectorAll('a[href*=""/items/""]')).filter(idOf);
  const first = new Map();
  for (const a of links) { const id = idOf(a); if (!first.has(id)) first.set(id, a); }
  const out = [];
  for (const [id, a] of first) {
    let block = a;
    while (block.parentElement && block.parentElement !== doc.body) {
      const p = block.parentElement;
      if (Array.from(p.querySelectorAll('a[href*=""/items/""]')).some(x => { const o = idOf(x); return o && o !== id; })) break;
      block = p;
    }
    let name = '', thumb = '';
    for (const x of block.querySelectorAll('a[href*=""/items/""]')) {
      if (idOf(x) !== id) continue;
      const t = (x.textContent || '').replace(/\s+/g, ' ').trim();
      if (t.length > name.length) name = t;
      const img = x.querySelector('img');
      if (img && !thumb) thumb = img.getAttribute('src') || img.getAttribute('data-src') || '';
    }
    let shop = '', shopUrl = '';
    for (const x of block.querySelectorAll('a[href]')) {
      let u; try { u = new URL(x.getAttribute('href'), 'https://accounts.booth.pm'); } catch (e) { continue; }
      if (!/^[a-z0-9-]+\.booth\.pm$/i.test(u.hostname) || /^(accounts|www|manage|checkout|asset)\./i.test(u.hostname)) continue;
      if (u.pathname !== '/' && u.pathname !== '') continue;
      const t = (x.textContent || '').replace(/\s+/g, ' ').trim();
      if (!t) continue;
      shop = t; shopUrl = u.origin + '/'; break;
    }
    const files = [], downloads = [];
    const dlSel = 'a[href*=""/downloadables/""], [data-href*=""/downloadables/""]';
    const dlId = d => { const m = /\/downloadables\/(\d+)/.exec(d.getAttribute('href') || d.getAttribute('data-href') || ''); return m ? m[1] : null; };
    const seenDl = new Set();
    for (const d of block.querySelectorAll(dlSel)) {
      const did = dlId(d);
      if (!did || seenDl.has(did)) continue;
      seenDl.add(did);
      let row = d;
      while (row.parentElement && row !== block) {
        const p = row.parentElement;
        if (p === block || p.querySelector('a[href*=""/items/""]')) break;
        if (Array.from(p.querySelectorAll(dlSel)).some(x => { const o = dlId(x); return o && o !== did; })) break;
        row = p;
      }
      const c = row.cloneNode(true);
      c.querySelectorAll('a[href*=""/downloadables/""], [data-href], [data-dropdown-items], button, script, style').forEach(x => x.remove());
      const text = (c.textContent || '').replace(/\s+/g, ' ').trim();
      if (text && text.length <= 200) {
        if (files.indexOf(text) < 0) files.push(text);
        const time = row.querySelector('time[itemprop=""dateModified""], time[data-updated-at]');
        downloads.push({ id: did, name: text, updatedAt: d.getAttribute('data-updated-at') || (time ? (time.getAttribute('data-updated-at') || time.getAttribute('datetime')) : '') || '' });
      }
    }
    const purchased = block.querySelector('time[itemprop=""datePurchased""], [data-purchased-at]');
    const purchasedAt = purchased ? (purchased.getAttribute('data-purchased-at') || purchased.getAttribute('datetime') || '') : '';
    out.push({ id: id, name: name, thumb: thumb, shop: shop, shopUrl: shopUrl, purchasedAt: purchasedAt, files: files, downloads: downloads });
  }
  return out;
}";

        static int Merge(List<PageItem> found)
        {
            // 이번에 읽지 않은 옛 상품은 원래 순서대로 같은 목록(구매·선물) 뒤에 잇는다.
            var read = new HashSet<string>(found.Select(p => p.id));
            var rest = Data.items.Where(i => i.purchaseOrderKnown && !read.Contains(i.itemId)).OrderBy(i => i.purchaseOrder).ToList();
            var fresh = new List<Item>();
            int added = 0;
            foreach (var p in found)
            {
                var item = Find(p.id);
                if (item == null)
                {
                    item = new Item { itemId = p.id };
                    Data.items.Add(item);
                    added++;
                }
                fresh.Add(item);
                if (!item.infoFetched || string.IsNullOrEmpty(item.name))
                {
                    if (!string.IsNullOrEmpty(p.name)) item.name = p.name;
                    if (!string.IsNullOrEmpty(p.shop)) item.shopName = p.shop;
                    if (!string.IsNullOrEmpty(p.shopUrl)) item.shopUrl = p.shopUrl;
                }
                if (!string.IsNullOrEmpty(p.thumb)) item.thumbUrl = p.thumb;
                item.gift = p.gift;
                if (!string.IsNullOrEmpty(p.purchasedAt)) item.purchasedAt = p.purchasedAt;
                BoothVersions.UpdateRemote(item, p, DateTime.UtcNow.ToString("o"));
            }
            int order = 0;
            foreach (bool gift in new[] { false, true })
                foreach (var item in fresh.Concat(rest))
                    if (item.gift == gift) { item.purchaseOrder = order++; item.purchaseOrderKnown = true; }
            return added;
        }

        // 공개 상품 정보(분류·태그·썸네일)를 채운다. 비공개가 된 상품은 구매 목록에 있던 이름과 그림을 쓴다.
        public static async Task FetchInfo(CancellationToken ct)
        {
            var todo = Data.items.Where(i => !i.infoFetched || !File.Exists(ThumbPath(i.itemId))).ToList();
            var gate = new SemaphoreSlim(3);
            var tasks = new List<Task>();
            int started = 0;
            foreach (var item in todo)
            {
                ct.ThrowIfCancellationRequested();
                await gate.WaitAsync(ct);
                tasks.Add(EnrichGated(item, gate));
                started++;
                if (started % 5 == 0 || started == todo.Count) Notify("상품 정보 받는 중… {0} / {1}", started, todo.Count);
                if (started % 25 == 0) Save();
            }
            await Task.WhenAll(tasks);
            Save();
        }

        static async Task EnrichGated(Item item, SemaphoreSlim gate)
        {
            try { await EnrichOne(item); }
            finally { gate.Release(); }
        }

        static Task EnrichOne(Item item)
        {
            var tcs = new TaskCompletionSource<bool>();
            BoothFetcher.Fetch(item.itemId, r =>
            {
                try
                {
                    if (r.ok)
                    {
                        item.name = r.name;
                        item.shopName = r.shopName ?? item.shopName;
                        item.shopUrl = r.shopUrl ?? item.shopUrl;
                        item.price = r.price ?? "";
                        item.boothCategory = r.boothCategory ?? "";
                        item.tags = r.tags != null ? r.tags.ToList() : new List<string>();
                        if (r.image != null) WriteThumb(item.itemId, r.image);
                        item.infoFetched = true;
                        tcs.TrySetResult(true);
                        return;
                    }
                    item.infoFetched = true;
                    if (string.IsNullOrEmpty(item.thumbUrl))
                    {
                        tcs.TrySetResult(false);
                        return;
                    }
                    BoothFetcher.FetchImage(item.thumbUrl, bytes =>
                    {
                        try { if (bytes != null) WriteThumb(item.itemId, bytes); } catch { }
                        tcs.TrySetResult(false);
                    });
                }
                catch
                {
                    tcs.TrySetResult(false);
                }
            });
            return tcs.Task;
        }

        /// <summary>브라우저에 남은 로그인 정보를 지운다.</summary>
        public static void ForgetLogin()
        {
            try
            {
                var root = Path.GetDirectoryName(BoothBrowser.ProfileRoot);
                if (!Directory.Exists(root)) return;
                foreach (var dir in Directory.GetDirectories(root, Path.GetFileName(BoothBrowser.ProfileRoot) + "*")) Directory.Delete(dir, true);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[부스 라이브러리] 로그인 정보를 지우지 못했습니다 (브라우저 창이 열려 있으면 닫아 주세요): " + ex.Message);
            }
        }

        public static void ClearList()
        {
            Data.items.Clear();
            Data.fetchedAt = "";
            Data.fullFetchedAt = "";
            Save();
            try { if (Directory.Exists(ThumbDir)) Directory.Delete(ThumbDir, true); } catch { }
            ClearThumbCache();
            Notify("");
        }

        // ---------- 시험용 ----------

        public static void SetItemsForTest(List<Item> items)
        {
            Data.items = items;
            Version++;
        }

        // ---------- 썸네일 ----------

        static string ThumbPath(string itemId) { return Path.Combine(ThumbDir, itemId + ".jpg"); }

        static void WriteThumb(string itemId, byte[] bytes)
        {
            Directory.CreateDirectory(ThumbDir);
            File.WriteAllBytes(ThumbPath(itemId), bytes);
            Texture2D old;
            if (_thumbs.TryGetValue(itemId, out old) && old != null) UnityEngine.Object.DestroyImmediate(old);
            _thumbs.Remove(itemId);
        }

        public static byte[] ThumbBytes(string itemId)
        {
            try
            {
                var p = ThumbPath(itemId);
                return File.Exists(p) ? File.ReadAllBytes(p) : null;
            }
            catch
            {
                return null;
            }
        }

        public static Texture2D GetThumb(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return null;
            Texture2D tex;
            if (_thumbs.TryGetValue(itemId, out tex)) return tex;
            tex = BoothLibraryDB.LoadTexture(ThumbBytes(itemId));
            _thumbs[itemId] = tex;
            return tex;
        }

        static void ClearThumbCache()
        {
            foreach (var t in _thumbs.Values) if (t != null) UnityEngine.Object.DestroyImmediate(t);
            _thumbs.Clear();
        }
    }
}
