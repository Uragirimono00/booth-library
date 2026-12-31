using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    [Serializable]
    public class BoothCachedDownload
    {
        public string itemId, downloadId, filename, path, downloadedAt;
        public int revision;
        public long bytes;
    }

    [Serializable]
    public class BoothArchiveOption
    {
        public string entry;
        public long bytes;
        public bool nestedZip;
    }

    [InitializeOnLoad]
    public static class BoothDownloads
    {
        [Serializable] class PendingImport
        {
            public string entryId, itemId, package, sourceName, requestedAt;
            public int revision;
        }
        const string PendingKey = "BoothLibrary.downloadImport";
        const long MaxPackageBytes = 8L * 1024 * 1024 * 1024;
        static string cacheOverride, statusKey = "";
        static object[] statusArguments = new object[0];
        static CancellationTokenSource cancellation;
        static BoothBrowser activeBrowser;
        public static bool Busy { get; private set; }
        public static string Status { get { return L.F(statusKey, statusArguments); } }
        public static float Progress { get; private set; }
        public static event Action Changed;
        public static string CacheDir { get { return cacheOverride ?? Path.Combine(BoothBrowser.UserDir, "Downloads"); } }

        static BoothDownloads()
        {
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                if (cancellation != null) cancellation.Cancel();
                if (activeBrowser != null) activeBrowser.Dispose();
            };
        }

        public static void OverrideCache(string path) { cacheOverride = path; }
        static void Notify(string key, params object[] arguments)
        {
            statusKey = key; statusArguments = arguments;
            if (Changed != null) Changed();
        }
        public static bool Supported(string name) { return Regex.IsMatch(name ?? "", @"(?i)\.(unitypackage|zip|rar|7z)$"); }
        public static bool IsArchive(string name) { return Regex.IsMatch(name ?? "", @"(?i)\.(zip|rar|7z)$"); }
        public static void Cancel() { if (cancellation != null) cancellation.Cancel(); }

        public static void Start(BoothEntry entry, BoothDownload file, bool force = false)
        {
            if (Busy || BoothPurchases.Busy || entry == null || file == null || !Supported(file.name)) return;
            var item = BoothVersions.Purchase(entry);
            if (item == null || item.downloads == null || !item.downloads.Any(d => d.id == file.id)) return;
            var ready = !force ? Cached(item.itemId).FirstOrDefault(c => c.downloadId == file.id && c.revision == item.fileRevision && string.Equals(c.filename, file.name, StringComparison.OrdinalIgnoreCase)) : null;
            if (ready != null) { BoothDownloadWindow.ShowCached(entry.id, ready); return; }
            BoothPurchases.OnEditorContext(() => StartCore(entry.id, item.itemId, item.fileRevision, file));
        }

        static async void StartCore(string entryId, string itemId, int revision, BoothDownload selected)
        {
            Busy = true; Progress = 0;
            cancellation = new CancellationTokenSource();
            try
            {
                if (!Regex.IsMatch(selected.id ?? "", @"^\d{1,20}$") || !Regex.IsMatch(itemId ?? "", @"^\d{1,20}$")) throw new IOException(L.T("다운로드 파일 정보를 읽지 못했습니다."));
                Notify("백그라운드 다운로드 준비 중…");
                activeBrowser = await BoothBrowser.Launch(BoothPurchases.LibraryUrl, true, null, cancellation.Token);
                if (!await WaitForDownloadSession(activeBrowser, cancellation.Token))
                {
                    await activeBrowser.Close(); activeBrowser = null;
                    cancellation.Token.ThrowIfCancellationRequested();
                    Notify("다운로드하려면 브라우저에서 다시 로그인해 주세요.");
                    activeBrowser = await BoothBrowser.Launch(BoothPurchases.LibraryUrl, false, null, cancellation.Token);
                    await BoothPurchases.WaitForLogin(activeBrowser, cancellation.Token, message => Notify("{0}", message));
                }
                string folder = Path.Combine(CacheDir, itemId, selected.id, Guid.NewGuid().ToString("N"));
                Notify("다운로드 중… {0}", selected.name);
                var downloaded = await activeBrowser.DownloadFile("https://booth.pm/downloadables/" + selected.id, folder, (received, total) =>
                {
                    Progress = total > 0 ? (float)Math.Min(1, received / total) : 0;
                    Notify("다운로드 중… {0} / {1} MB", (received / 1048576).ToString("0.0"), total > 0 ? (total / 1048576).ToString("0.0") : "?");
                }, cancellation.Token);
                await activeBrowser.Close(); activeBrowser = null;
                var name = SafeName(string.IsNullOrEmpty(downloaded.name) ? selected.name : downloaded.name);
                if (!Supported(name)) throw new IOException(L.T("지원하는 Unity 패키지 또는 압축 파일이 아닙니다."));
                string target = Path.Combine(folder, name);
                File.Move(downloaded.path, target);
                var cached = new BoothCachedDownload
                {
                    itemId = itemId, downloadId = selected.id, filename = name, path = target, bytes = downloaded.bytes,
                    downloadedAt = DateTime.UtcNow.ToString("o"),
                    revision = string.Equals(name, selected.name, StringComparison.OrdinalIgnoreCase) ? revision : -1
                };
                await Task.Run(() => ValidateContainer(target));
                File.WriteAllText(Path.Combine(folder, "download.json"), JsonUtility.ToJson(cached, true));
                Progress = 1;
                Notify("다운로드 완료 · 임포트할 패키지를 선택하세요.");
                BoothDownloadWindow.ShowCached(entryId, cached, false);
            }
            catch (OperationCanceledException) { Notify("취소됨"); }
            catch (Exception ex) { Notify("다운로드 실패: {0}", ex.Message); }
            finally
            {
                if (activeBrowser != null) { try { await activeBrowser.Close(); } catch { activeBrowser.Dispose(); } }
                activeBrowser = null; Busy = false;
                cancellation.Dispose(); cancellation = null;
                if (Changed != null) Changed();
            }
        }

        internal static int DownloadSessionState(string url, string ready)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != "https") return 0;
            if (uri.Host.Equals("accounts.booth.pm", StringComparison.OrdinalIgnoreCase))
            {
                if ((uri.AbsolutePath == "/library" || uri.AbsolutePath.StartsWith("/library/", StringComparison.Ordinal)) && ready != "loading") return 1;
                if (uri.AbsolutePath.StartsWith("/users", StringComparison.Ordinal) || uri.AbsolutePath.Contains("sign_in")) return 2;
            }
            if (uri.Host.Equals("booth.pm", StringComparison.OrdinalIgnoreCase) && (uri.AbsolutePath.StartsWith("/users", StringComparison.Ordinal) || uri.AbsolutePath.Contains("sign_in"))) return 2;
            if (uri.Host.Equals("pixiv.net", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".pixiv.net", StringComparison.OrdinalIgnoreCase)) return 2;
            return 0;
        }

        internal static async Task<bool> WaitForDownloadSession(BoothBrowser browser, CancellationToken token, int timeoutMs = 35000)
        {
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            var lastNavigation = DateTime.MinValue;
            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();
                string url = await browser.Eval("String(location.href)");
                string ready = await browser.Eval("String(document.readyState)");
                int state = DownloadSessionState(url, ready);
                if (state == 1) return true;
                if (state == 2) return false;
                if (ready != "loading" && BoothPurchases.IsLoggedInLanding(url ?? "") && (DateTime.UtcNow - lastNavigation).TotalSeconds > 5)
                {
                    lastNavigation = DateTime.UtcNow;
                    await browser.Navigate(BoothPurchases.LibraryUrl);
                }
                await Task.Delay(250, token);
            }
            token.ThrowIfCancellationRequested();
            throw new TimeoutException(L.T("구매 목록의 로그인 상태를 확인하는 시간이 초과되었습니다."));
        }

        public static string SafeName(string name)
        {
            name = (name ?? "").Replace('\\', '/');
            name = name.Substring(name.LastIndexOf('/') + 1);
            name = Regex.Replace(name, @"[<>:""/\\|?*\x00-\x1f]", "_").Trim(' ', '.');
            if (name.Length == 0) name = "download";
            if (Regex.IsMatch(name, @"(?i)^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)")) name = "_" + name;
            if (name.Length > 180)
            {
                string extension = Path.GetExtension(name);
                if (extension.Length > 32) extension = "";
                name = name.Substring(0, 180 - extension.Length) + extension;
            }
            return name;
        }

        public static void ValidateContainer(string path)
        {
            if (IsArchive(path)) { ListArchive(path); return; }
            if (!path.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase)) throw new IOException(L.T("지원하는 Unity 패키지 또는 압축 파일이 아닙니다."));
            using (var stream = File.OpenRead(path))
                if (stream.ReadByte() != 31 || stream.ReadByte() != 139 || stream.ReadByte() != 8) throw new InvalidDataException(L.T("유효한 Unity 패키지가 아닙니다."));
        }

        public static bool SafeZipPath(string name)
        {
            var normalized = (name ?? "").Replace('\\', '/');
            return normalized.Length > 0 && !normalized.StartsWith("/") && !normalized.Contains(":") && !normalized.Contains("\0")
                && !normalized.Split('/').Any(p => p == "..") && !normalized.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase)
                && !Path.GetFileName(normalized).StartsWith("._", StringComparison.Ordinal);
        }

        public static void ValidateSize(long length, long compressed)
        {
            if (length < 0 || length > MaxPackageBytes || (length > 512L * 1024 * 1024 && compressed > 0 && length / compressed > 1000))
                throw new InvalidDataException(L.T("압축을 풀 파일 크기가 허용 범위를 넘었습니다."));
        }

        public static List<BoothArchiveOption> ListArchive(string path)
        {
            if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return BoothArchive.List(path);
            using (var stream = File.OpenRead(path))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                if (archive.Entries.Count > 20000) throw new InvalidDataException(L.T("압축 파일 안의 항목이 너무 많습니다."));
                return archive.Entries.Where(e => e.Name.Length > 0 && SafeZipPath(e.FullName) && Supported(e.Name))
                    .Select(e => new BoothArchiveOption { entry = e.FullName, bytes = e.Length, nestedZip = IsArchive(e.Name) })
                    .OrderBy(e => e.entry, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        public static Task<string> Extract(string archivePath, string entryName, CancellationToken token)
        {
            return Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (!InsideCache(archivePath) || !SafeZipPath(entryName) || !Supported(entryName)) throw new InvalidDataException(L.T("허용되지 않는 압축 파일 경로입니다."));
                var archive = new FileInfo(archivePath);
                string identity = archive.FullName + "|" + archive.Length + "|" + archive.LastWriteTimeUtc.Ticks + "|" + entryName;
                string key;
                using (var sha = System.Security.Cryptography.SHA256.Create()) key = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(identity))).Replace("-", "").Substring(0, 20);
                string directory = Path.Combine(archive.DirectoryName, "Extracted", key); Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, SafeName(entryName)), marker = Path.Combine(directory, "ready.txt");
                FileStream lease = null; var deadline = DateTime.UtcNow.AddMinutes(10);
                while (lease == null)
                {
                    token.ThrowIfCancellationRequested();
                    try { lease = new FileStream(Path.Combine(directory, "extract.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                    catch (IOException) { if (DateTime.UtcNow >= deadline) throw; token.WaitHandle.WaitOne(100); }
                }
                using (lease)
                {
                    if (File.Exists(path) && File.Exists(marker))
                    {
                        var file = new FileInfo(path);
                        if (File.ReadAllText(marker) == file.Length + "|" + file.LastWriteTimeUtc.Ticks) { ValidateContainer(path); return path; }
                    }
                    if (File.Exists(path)) File.Delete(path);
                    if (File.Exists(marker)) File.Delete(marker);
                    try
                    {
                        string result = ExtractFresh(archivePath, entryName, token, directory);
                        var file = new FileInfo(result); File.WriteAllText(marker, file.Length + "|" + file.LastWriteTimeUtc.Ticks); return result;
                    }
                    catch
                    {
                        if (File.Exists(path + ".partial")) File.Delete(path + ".partial");
                        if (File.Exists(path)) File.Delete(path);
                        throw;
                    }
                }
            }, token);
        }

        static string ExtractFresh(string archivePath, string entryName, CancellationToken token, string directory)
        {
                if (!InsideCache(archivePath) || !SafeZipPath(entryName) || !Supported(entryName)) throw new InvalidDataException(L.T("허용되지 않는 압축 파일 경로입니다."));
                if (!archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return BoothArchive.Extract(archivePath, entryName, token, directory);
                using (var input = File.OpenRead(archivePath))
                using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
                {
                    var entry = archive.GetEntry(entryName);
                    if (entry == null) throw new FileNotFoundException(L.T("압축 파일 안에서 패키지를 찾지 못했습니다."));
                    ValidateSize(entry.Length, entry.CompressedLength);
                    string dir = directory;
                    Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, SafeName(entry.Name));
                    using (var source = entry.Open())
                    using (var target = new FileStream(path + ".partial", FileMode.CreateNew))
                    {
                        var buffer = new byte[131072];
                        long written = 0; int count;
                        while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            token.ThrowIfCancellationRequested();
                            written += count; if (written > MaxPackageBytes || written > entry.Length) throw new InvalidDataException(L.T("압축 파일 크기가 일치하지 않습니다."));
                            target.Write(buffer, 0, count);
                        }
                        if (written != entry.Length) throw new InvalidDataException(L.T("압축 파일 크기가 일치하지 않습니다."));
                    }
                    token.ThrowIfCancellationRequested();
                    File.Move(path + ".partial", path);
                    ValidateContainer(path);
                    return path;
                }
        }

        public static List<BoothCachedDownload> Cached(string itemId)
        {
            var list = new List<BoothCachedDownload>();
            if (!Regex.IsMatch(itemId ?? "", @"^\d{1,20}$")) return list;
            var root = Path.Combine(CacheDir, itemId);
            if (!Directory.Exists(root)) return list;
            foreach (var path in Directory.EnumerateFiles(root, "download.json", SearchOption.AllDirectories))
                try
                {
                    var cached = JsonUtility.FromJson<BoothCachedDownload>(File.ReadAllText(path));
                    if (cached != null && cached.itemId == itemId && File.Exists(cached.path) && InsideCache(cached.path)) list.Add(cached);
                }
                catch (Exception) { }
            return list.OrderByDescending(c => c.downloadedAt)
                .GroupBy(c => c.downloadId + "|" + c.revision + "|" + c.filename)
                .Select(g => g.First()).ToList();
        }

        public static bool InsideCache(string path)
        {
            return Path.GetFullPath(path).StartsWith(Path.GetFullPath(CacheDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar,
                Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        public static void Import(string entryId, BoothCachedDownload source, string package, bool interactive = true)
        {
            if (!InsideCache(package) || !File.Exists(package)) throw new IOException(L.T("다운로드한 파일을 찾지 못했습니다."));
            if (!package.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase)) throw new IOException(L.T("임포트할 Unity 패키지를 선택하세요."));
            ValidateContainer(package);
            var owner = BoothLibraryDB.FindById(entryId);
            var purchase = owner == null ? null : BoothVersions.Purchase(owner);
            if (source == null || purchase == null || purchase.itemId != source.itemId) throw new IOException(L.T("다운로드 상품이 일치하지 않습니다."));
            var pending = new PendingImport { entryId = entryId, itemId = source.itemId, package = Path.GetFileName(package), sourceName = source.filename, revision = source.revision, requestedAt = DateTime.UtcNow.ToString("o") };
            SessionState.SetString(PendingKey, JsonUtility.ToJson(pending));
            try { AssetDatabase.ImportPackage(package, interactive); }
            catch { SessionState.EraseString(PendingKey); throw; }
        }

        static bool SamePackage(string a, string b)
        {
            Func<string, string> clean = value => Regex.Replace(Path.GetFileName((value ?? "").Replace('\\', '/')), @"(?i)\.unitypackage$", "");
            return string.Equals(clean(a), clean(b), StringComparison.OrdinalIgnoreCase);
        }
        static PendingImport ReadPending()
        {
            var value = SessionState.GetString(PendingKey, "");
            if (value.Length == 0) return null;
            try
            {
                var pending = JsonUtility.FromJson<PendingImport>(value);
                DateTime at;
                if (DateTime.TryParse(pending.requestedAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out at) && (DateTime.UtcNow - at.ToUniversalTime()).TotalMinutes < 30) return pending;
            }
            catch (Exception) { }
            SessionState.EraseString(PendingKey); return null;
        }
        public static void ImportStarted(string package)
        {
            var pending = ReadPending();
            if (pending != null && !SamePackage(package, pending.package)) SessionState.EraseString(PendingKey);
        }
        public static void ImportCancelled(string package)
        {
            var pending = ReadPending();
            if (pending != null && SamePackage(package, pending.package)) SessionState.EraseString(PendingKey);
        }
        public static BoothEntry CompleteImport(string package, List<string> roots)
        {
            var pending = ReadPending();
            if (pending == null || !SamePackage(package, pending.package)) return null;
            SessionState.EraseString(PendingKey);
            var entry = BoothLibraryDB.FindById(pending.entryId);
            var item = BoothPurchases.Find(pending.itemId);
            if (entry == null || item == null) return null;
            foreach (var root in roots)
            {
                if (!AssetDatabase.IsValidFolder(root) || new[] { "plugins", "editor", "shaders", "resources" }.Contains(Path.GetFileName(root).ToLowerInvariant())) continue;
                var owner = BoothLibraryDB.FindOwner(root);
                if (owner != null && owner.id != entry.id) continue;
                entry = BoothMatcher.Link(root, item, false) ?? entry;
            }
            BoothVersions.RecordDownloadImport(entry, pending.sourceName, pending.package, pending.revision);
            BoothLibraryDB.Upsert(entry, null, true);
            Notify("임포트 완료 · 설치 버전을 기록했습니다.");
            return entry;
        }
    }
}
