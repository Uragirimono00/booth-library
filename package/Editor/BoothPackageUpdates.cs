using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Networking;
using VRC.PackageManagement.Core.Types;
using VRC.PackageManagement.Core.Types.Providers;
using VRC.PackageManagement.Core;
using SemVersion = SemanticVersioning.Version;

namespace Uragirimono.BoothLibrary
{
    [InitializeOnLoad]
    public static class BoothPackageUpdates
    {
        public const string PackageId = "io.github.uragirimono00.booth-library";
        public sealed class Release { public string version, url, hash, changelog, repositoryJson; }
        public static Release Latest { get; private set; }
        public static bool Busy { get; private set; }
        public static string Error { get; private set; }
        public static string Status { get { return L.T(status); } }
        public static event Action Changed;
        static string status = "", root;
        static JObject manifest;
        static double nextCheck;
        public static string Root
        {
            get
            {
                if (root != null) return root;
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(BoothPackageUpdates).Assembly);
                if (package != null && package.name == PackageId) return root = package.resolvedPath;
                string script = AssetDatabase.FindAssets("BoothPackageUpdates t:MonoScript").Select(AssetDatabase.GUIDToAssetPath).First(p => Path.GetFileName(p) == "BoothPackageUpdates.cs");
                return root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(script), ".."));
            }
        }
        static JObject Manifest { get { return manifest ?? (manifest = JObject.Parse(File.ReadAllText(Path.Combine(Root, "package.json")))); } }
        public static string Version { get { return (string)Manifest["version"]; } }
        public static bool Managed { get { return Directory.GetParent(Root).Name == "Packages"; } }
        public static string Source { get { return EditorPrefs.GetString("BoothLibrary.updateSource", (string)Manifest["repo"]); } }
        public static void SetSource(string value) { EditorPrefs.SetString("BoothLibrary.updateSource", value.Trim()); Latest = null; Error = null; }
        public static bool AutoCheck { get { return EditorPrefs.GetBool("BoothLibrary.toolAutoCheck", true); } set { EditorPrefs.SetBool("BoothLibrary.toolAutoCheck", value); } }
        static BoothPackageUpdates()
        {
            Error = SessionState.GetString("BoothLibrary.toolUpdateError", "");
            if (!string.IsNullOrEmpty(Error)) status = "도구 업데이트 실패";
            else if (!string.IsNullOrEmpty(SessionState.GetString("BoothLibrary.lastToolUpdate", ""))) status = "도구 업데이트 완료";
            EditorApplication.update += () =>
            {
                if (EditorApplication.timeSinceStartup < nextCheck) return;
                nextCheck = EditorApplication.timeSinceStartup + 3600;
                if (!AutoCheck || Busy || Resources.FindObjectsOfTypeAll<BoothLibraryWindow>().Length == 0) return;
                DateTime at;
                if (DateTime.TryParse(EditorPrefs.GetString("BoothLibrary.toolCheckedAt", ""), out at) && DateTime.UtcNow - at.ToUniversalTime() < TimeSpan.FromDays(1)) return;
                Check();
            };
        }
        public static bool ValidUrl(string value, bool allowFile = false)
        {
            Uri uri;
            return Uri.TryCreate(value, UriKind.Absolute, out uri) && string.IsNullOrEmpty(uri.UserInfo)
                && (uri.Scheme == "https" || (uri.Scheme == "http" && uri.IsLoopback) || (allowFile && uri.IsFile));
        }
        public static Release SelectRelease(string json)
        {
            if (json.Length > 5 * 1024 * 1024) throw new InvalidDataException(L.T("업데이트 목록이 너무 큽니다."));
            var versions = JObject.Parse(json)["packages"]?[PackageId]?["versions"] as JObject;
            if (versions == null) throw new InvalidDataException(L.T("이 저장소에 Booth Library 패키지가 없습니다."));
            Release best = null;
            foreach (var property in versions.Properties())
            {
                var m = property.Value as JObject; SemVersion parsed;
                if (m == null || !SemVersion.TryParse(property.Name, out parsed) || property.Name.Contains("-") || (string)m["name"] != PackageId || (string)m["version"] != property.Name) continue;
                var unity = (string)m["unity"];
                if (!string.IsNullOrEmpty(unity) && BoothVersions.Compare(unity, string.Join(".", Application.unityVersion.Split('.').Take(2))) > 0) continue;
                string url = (string)m["url"], hash = (string)m["zipSHA256"];
                if (!ValidUrl(url) || !System.Text.RegularExpressions.Regex.IsMatch(hash ?? "", "^[a-fA-F0-9]{64}$")) continue;
                if (best == null || BoothVersions.Compare(property.Name, best.version) > 0)
                    best = new Release { version = property.Name, url = url, hash = hash, changelog = (string)m["changelogUrl"], repositoryJson = json };
            }
            if (best == null) throw new InvalidDataException(L.T("호환되는 안정 버전을 찾지 못했습니다."));
            return best;
        }
        static Task<string> Fetch(string source)
        {
            if (File.Exists(source)) return Task.FromResult(File.ReadAllText(source));
            if (!ValidUrl(source, true)) throw new IOException(L.T("HTTPS 저장소 주소 또는 로컬 index.json을 선택하세요."));
            if (new Uri(source).IsFile) return Task.FromResult(File.ReadAllText(new Uri(source).LocalPath));
            var done = new TaskCompletionSource<string>();
            var request = UnityWebRequest.Get(source); request.timeout = 30;
            request.SendWebRequest().completed += _ =>
            {
                try
                {
                    if (request.result != UnityWebRequest.Result.Success) throw new IOException(request.responseCode == 404 ? L.T("배포된 업데이트 목록이 없습니다. 저장소 게시 후 다시 확인하세요.") : request.error);
                    done.SetResult(request.downloadHandler.text);
                }
                catch (Exception ex) { done.SetException(ex); }
                finally { request.Dispose(); }
            };
            return done.Task;
        }
        public static void Check() { if (!Busy && !BoothPurchases.Busy && !BoothDownloads.Busy) BoothPurchases.OnEditorContext(CheckCore); }
        static void Notify() { if (Changed != null) Changed(); }
        static async void CheckCore()
        {
            Busy = true; Error = null; SessionState.EraseString("BoothLibrary.toolUpdateError"); status = "도구 업데이트 확인 중…"; Notify();
            try
            {
                Latest = SelectRelease(await Fetch(Source));
                status = BoothVersions.Compare(Latest.version, Version) > 0 ? "새 도구 버전이 있습니다." : "최신 버전입니다.";
            }
            catch (Exception ex) { Latest = null; Error = ex.Message; status = "업데이트 확인 실패"; }
            finally { EditorPrefs.SetString("BoothLibrary.toolCheckedAt", DateTime.UtcNow.ToString("o")); Busy = false; Notify(); }
        }
        public static void ValidateArchive(string file, Release release)
        {
            using (var stream = File.OpenRead(file))
            using (var sha = SHA256.Create())
                if (!string.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""), release.hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(L.T("업데이트 파일의 체크섬이 일치하지 않습니다."));
            using (var zip = ZipFile.OpenRead(file))
            {
                if (zip.Entries.Count > 20000 || zip.Entries.Sum(e => e.Length) > 256L * 1024 * 1024 || zip.Entries.Any(e => !BoothDownloads.SafeZipPath(e.FullName) || ((e.ExternalAttributes >> 16) & 0xf000) == 0xa000)) throw new InvalidDataException(L.T("업데이트 패키지의 경로 또는 크기가 유효하지 않습니다."));
                var manifest = zip.GetEntry("package.json");
                if (manifest == null) throw new InvalidDataException(L.T("업데이트 패키지의 정보가 일치하지 않습니다."));
                using (var reader = new StreamReader(manifest.Open()))
                {
                    var m = JObject.Parse(reader.ReadToEnd());
                    if ((string)m["name"] != PackageId || (string)m["version"] != release.version) throw new InvalidDataException(L.T("업데이트 패키지의 정보가 일치하지 않습니다."));
                    var legacy = m["legacyFolders"] as JObject;
                    if ((legacy != null && legacy.Properties().Any(p => p.Name.Replace('\\', '/').TrimEnd('/') != "Assets/Uragirimono/BoothLibrary" || (string)p.Value != "8a7339ecfd48aac43a61be8a86b15441"))
                        || (m["legacyFiles"] != null && m["legacyFiles"].HasValues) || (m["legacyPackages"] != null && m["legacyPackages"].HasValues))
                        throw new InvalidDataException(L.T("업데이트 패키지의 정보가 일치하지 않습니다."));
                    if (!string.IsNullOrEmpty(release.repositoryJson))
                    {
                        var listed = JObject.Parse(release.repositoryJson)["packages"]?[PackageId]?["versions"]?[release.version];
                        foreach (var field in new[] { "legacyFolders", "legacyFiles", "legacyPackages", "dependencies", "vpmDependencies", "unity" })
                            if (!JToken.DeepEquals(m[field], listed?[field])) throw new InvalidDataException(L.T("업데이트 패키지의 정보가 일치하지 않습니다."));
                    }
                }
            }
        }
        public static void Apply()
        {
            if (Busy || Latest == null || BoothVersions.Compare(Latest.version, Version) < 0 || BoothDownloads.Busy || BoothPurchases.Busy || EditorApplication.isCompiling || EditorApplication.isPlayingOrWillChangePlaymode) return;
            BoothPurchases.OnEditorContext(ApplyCore);
        }
        static async void ApplyCore()
        {
            Busy = true; Error = null; status = "도구 업데이트 다운로드 중…"; Notify();
            bool locked = false, writesStarted = false;
            string backup = null, previousRoot = null, projectPath = null;
            try
            {
                var release = Latest;
                string updateDir = Path.Combine(BoothBrowser.UserDir, "Updates"); Directory.CreateDirectory(updateDir);
                string listing = Path.Combine(updateDir, "repository-" + Guid.NewGuid().ToString("N") + ".json");
                File.WriteAllText(listing, release.repositoryJson);
                var provider = VPMPackageProvider.Create(listing, Source, VPMPackageProvider.GetRepoList(release.repositoryJson));
                var package = provider.GetPackage(PackageId, release.version);
                var archive = await provider.GetPackageArchive(package);
                await Task.Run(() => ValidateArchive(archive.FullName, release));
                projectPath = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
                var project = new UnityProject(projectPath);
                backup = Path.Combine(BoothLibraryDB.RootDir, "backups", "tool-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
                Directory.CreateDirectory(backup);
                previousRoot = Root;
                await Task.Run(() =>
                {
                    ZipFile.CreateFromDirectory(previousRoot, Path.Combine(backup, "previous-package.zip"));
                    if (File.Exists(previousRoot + ".meta")) File.Copy(previousRoot + ".meta", Path.Combine(backup, "previous-root.meta"));
                    foreach (var name in new[] { "manifest.json", "packages-lock.json", "vpm-manifest.json" })
                    { string file = Path.Combine(projectPath, "Packages", name); if (File.Exists(file)) File.Copy(file, Path.Combine(backup, name)); }
                });
                status = "도구 업데이트 적용 중…"; Notify();
                EditorApplication.LockReloadAssemblies(); AssetDatabase.DisallowAutoRefresh(); locked = true;
                writesStarted = true;
                bool installed = await Task.Run(() => project.AddVPMPackage(package, new IVRCPackageProvider[] { provider }.Concat(Repos.GetAll)));
                if (!installed) throw new IOException(L.T("VPM 업데이트가 완료되지 않았습니다. 백업과 오류를 확인하세요."));
                status = "도구 업데이트 완료";
                SessionState.SetString("BoothLibrary.lastToolUpdate", release.version);
                SessionState.EraseString("BoothLibrary.toolUpdateError");
            }
            catch (Exception ex)
            {
                Error = ex.Message; status = "도구 업데이트 실패";
                if (writesStarted && backup != null)
                {
                    try
                    {
                        string target = Path.Combine(projectPath, "Packages", PackageId);
                        if (Directory.Exists(target)) Directory.Move(target, Path.Combine(backup, "failed-package"));
                        if (Directory.Exists(previousRoot) && previousRoot != target) Directory.Move(previousRoot, Path.Combine(backup, "failed-legacy"));
                        Directory.CreateDirectory(previousRoot);
                        ZipFile.ExtractToDirectory(Path.Combine(backup, "previous-package.zip"), previousRoot);
                        if (File.Exists(Path.Combine(backup, "previous-root.meta"))) File.Copy(Path.Combine(backup, "previous-root.meta"), previousRoot + ".meta", true);
                        foreach (var name in new[] { "manifest.json", "packages-lock.json", "vpm-manifest.json" })
                            if (File.Exists(Path.Combine(backup, name))) File.Copy(Path.Combine(backup, name), Path.Combine(projectPath, "Packages", name), true);
                    }
                    catch (Exception restore) { Error += "\n" + restore.Message + "\n" + backup; }
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(Error)) SessionState.SetString("BoothLibrary.toolUpdateError", Error);
                Busy = false; Notify();
                if (locked) { AssetDatabase.AllowAutoRefresh(); EditorApplication.UnlockReloadAssemblies(); UnityEditor.PackageManager.Client.Resolve(); AssetDatabase.Refresh(); }
            }
        }
    }
    public class BoothPackageUpdateWindow : EditorWindow
    {
        string source;
        void OnEnable() { source = BoothPackageUpdates.Source; BoothPackageUpdates.Changed += Repaint; }
        void OnDisable() { BoothPackageUpdates.Changed -= Repaint; }
        public static void Open() { var w = GetWindow<BoothPackageUpdateWindow>(true, "Booth Library"); w.minSize = new Vector2(550, 300); w.Show(); }
        void OnGUI()
        {
            GUILayout.Space(12); GUILayout.Label("Booth Library", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(L.T("설치된 도구 버전"), BoothPackageUpdates.Version);
            EditorGUILayout.LabelField(L.T("설치 방식"), BoothPackageUpdates.Managed ? "VCC / VPM" : "Assets");
            if (BoothPackageUpdates.Latest != null) EditorGUILayout.LabelField(L.T("사용 가능한 버전"), BoothPackageUpdates.Latest.version);
            GUILayout.Space(8); source = EditorGUILayout.TextField(L.T("업데이트 저장소"), source ?? "");
            BoothPackageUpdates.AutoCheck = EditorGUILayout.ToggleLeft(L.T("도구 업데이트 하루 한 번 확인"), BoothPackageUpdates.AutoCheck);
            if (!string.IsNullOrEmpty(BoothPackageUpdates.Status)) EditorGUILayout.HelpBox(BoothPackageUpdates.Status, MessageType.None);
            if (!string.IsNullOrEmpty(BoothPackageUpdates.Error)) EditorGUILayout.HelpBox(BoothPackageUpdates.Error, MessageType.Warning);
            using (new EditorGUI.DisabledScope(BoothPackageUpdates.Busy || BoothDownloads.Busy || BoothPurchases.Busy))
            using (new GUILayout.HorizontalScope())
            {
                if (GUILayout.Button(L.T("업데이트 확인"))) { BoothPackageUpdates.SetSource(source); BoothPackageUpdates.Check(); }
                bool newer = BoothPackageUpdates.Latest != null && BoothVersions.Compare(BoothPackageUpdates.Latest.version, BoothPackageUpdates.Version) > 0;
                using (new EditorGUI.DisabledScope(BoothPackageUpdates.Latest == null || (BoothPackageUpdates.Latest != null && BoothVersions.Compare(BoothPackageUpdates.Latest.version, BoothPackageUpdates.Version) < 0) || (!newer && BoothPackageUpdates.Managed)))
                    if (GUILayout.Button(L.T(BoothPackageUpdates.Managed ? "지금 업데이트" : "VCC 패키지로 전환"))) BoothPackageUpdates.Apply();
                using (new EditorGUI.DisabledScope(!BoothPackageUpdates.ValidUrl(source)))
                    if (GUILayout.Button(L.T("VCC에 저장소 추가"))) Application.OpenURL("vcc://vpm/addRepo?url=" + Uri.EscapeDataString(source));
            }
        }
    }
}
