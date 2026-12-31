using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    /// <summary>프로젝트 폴더와 구매한 상품을 이름으로 맞춰 본다.</summary>
    [InitializeOnLoad]
    public static class BoothMatcher
    {
        public class Candidate
        {
            public BoothPurchases.Item item;
            public float score;
        }

        public class Suggestion
        {
            public string folder;
            public bool sure;
            /// <summary>상점 이름을 빼고 이름만으로 맞은 정도.</summary>
            public float nameBest;
            public List<Candidate> candidates = new List<Candidate>();
            public Candidate Best { get { return candidates.Count > 0 ? candidates[0] : null; } }
        }

        public struct Evidence
        {
            public string text;
            public float weight;
            public Evidence(string text, float weight) { this.text = text; this.weight = weight; }
        }

        class Keys
        {
            public string shop = "", shopSub = "", core = "", shopId = "";
            public bool avatarProduct;
            public List<string> quoted = new List<string>();
            public List<string> tokens = new List<string>();
            public List<string> files = new List<string>();
            // 받기 파일이 여럿일 때 이름에 공통으로 든 부분 ("옷이름_아바타.zip" 들의 옷이름)
            public List<string> fileCommon = new List<string>();
        }

        // 폴더 안의 하위 폴더·프리팹 이름은 "이 아바타용 옷"처럼 남의 이름일 때가 많아서 낮게 친다.
        const float SureScore = 0.8f, SureGap = 0.12f, ListScore = 0.4f, ShowScore = 0.72f, SubWeight = 0.7f, PrefabWeight = 0.6f, PartialFile = 0.7f;

        static readonly Regex ArchiveRe = new Regex(@"^(.+?)\.(?:zip|unitypackage|rar|7z)$", RegexOptions.IgnoreCase);
        static readonly Regex BracketRe = new Regex(@"【[^】]*】|\[[^\]]*\]|\([^\)]*\)|（[^）]*）|［[^］]*］");
        static readonly Regex QuotedRe = new Regex(@"[「『]([^」』]+)[」』]");
        static readonly Regex FileAvatarRe = new Regex(@"(?i)(?:^|[ _\-\.])(?:for[ _\-]*)?(?:manuka|moe|maya|kikyo|shinano|kaguya|airi|mizuki|rurune|milltina|milfy|eku|chiffon|lime|selestia|celestia|koyuki|karin|rindo|minase|grus|usasaki|sio|lasyusha|hakka|桔梗|萌|森羅|マヌカ|舞夜|愛莉|セレスティア|輝夜|ミルティナ|ルルネ)(?=$|[ _\-\.])");
        static readonly HashSet<string> AvatarNames = new HashSet<string> { "manuka", "moe", "maya", "kikyo", "shinano", "kaguya", "airi", "mizuki", "rurune", "milltina", "milfy", "eku", "chiffon", "lime", "selestia", "celestia", "rindo", "minase", "karin", "grus", "桔梗", "萌", "森羅", "マヌカ", "舞夜", "愛莉", "セレスティア", "輝夜" };
        static readonly Regex VersionRe = new Regex(@"[\s_\-\.\(\[]*(?:v(?:er(?:sion)?)?\.?\s*)?\d+(?:[\._]\d+)*[a-z]?[\)\]]*$", RegexOptions.IgnoreCase);

        static readonly HashSet<string> GenericWords = new HashSet<string>
        {
            "3d", "vrchat", "vrc", "unity", "model", "original", "avatar", "avatars", "ver", "version", "for", "set", "fullset", "full",
            "gimmick", "pbgimmick", "swimsuit", "bikini", "bodysuit", "vrcfury", "modularavatar", "lib", "custom", "free", "pb", "physbone", "physbones", "the", "and", "with", "new", "sale", "pack", "package", "data", "file", "files",
            "アニメーション", "テクスチャ", "マテリアル", "プレハブ", "シェーダー", "設定済み", "モデル", "オリジナル", "オリジナル3dモデル", "3dモデル", "対応", "衣装", "アバター", "無料", "想定", "専用", "セット", "向け", "用", "販売",
            "fbx", "prefab", "prefabs", "texture", "textures", "tex", "material", "materials", "mat", "animation", "animations", "anim",
            "shader", "shaders", "script", "scripts", "editor", "mesh", "meshes", "models", "scene", "scenes", "psd", "readme", "menu",
            "icon", "icons", "sound", "sounds", "audio", "plugins", "resources", "common", "assets", "asset", "main", "sample", "samples",
            "hair", "body", "face", "cloth", "clothes", "costume", "outfit", "accessory", "accessories", "shoes", "license", "terms",
        };

        static readonly Dictionary<string, List<Evidence>> _evidenceCache = new Dictionary<string, List<Evidence>>();
        static readonly Dictionary<string, Keys> _keysCache = new Dictionary<string, Keys>();
        static int _keysVersion = -1;

        static BoothMatcher()
        {
            EditorApplication.projectChanged += () => _evidenceCache.Clear();
        }

        // ---------- 글자 다듬기 ----------

        public static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            var sb = new StringBuilder(s.Length);
            foreach (var c in s) if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }

        public static string StripVersion(string stem)
        {
            for (int i = 0; i < 3; i++)
            {
                var next = VersionRe.Replace(stem, "");
                if (next == stem || next.Length < 3) break;
                stem = next;
            }
            return stem;
        }

        static List<string> NameTokens(string name)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(name)) return list;
            var s = name.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
            var sb = new StringBuilder();
            Action flush = () =>
            {
                var t = sb.ToString();
                sb.Length = 0;
                if (t.Length < 3 || GenericWords.Contains(t) || list.Contains(t)) return;
                list.Add(t);
                var stripped = StripVersion(t);
                if (stripped != t && stripped.Length >= 3 && !GenericWords.Contains(stripped) && !list.Contains(stripped)) list.Add(stripped);
            };
            foreach (var c in s)
            {
                if (char.IsLetterOrDigit(c)) sb.Append(c);
                else flush();
            }
            flush();
            return list;
        }

        static Keys KeysFor(BoothPurchases.Item item)
        {
            if (_keysVersion != BoothPurchases.Version)
            {
                _keysCache.Clear();
                _keysVersion = BoothPurchases.Version;
            }
            Keys k;
            if (_keysCache.TryGetValue(item.itemId, out k)) return k;
            var rawName = item.name ?? "";
            k = new Keys { shop = Norm(item.shopName), tokens = NameTokens(rawName),
                avatarProduct = (item.boothCategory ?? "").Contains("キャラクター") && !Regex.IsMatch(rawName, @"(?i)texture|makeup|system|ギミック|システム|フィックス|メイク") };
            // 【対応アバター】 같은 꾸밈말을 뺀 이름, 「」 안의 이름
            k.core = Norm(StripVersion(BracketRe.Replace(rawName, " ").Trim()));
            if (GenericWords.Contains(k.core)) k.core = "";
            foreach (Match m in QuotedRe.Matches(rawName))
            {
                var q = Norm(m.Groups[1].Value);
                if (q.Length >= 3 && !k.quoted.Contains(q)) k.quoted.Add(q);
            }
            // 【商品名】や英語の引用符にも商品名が入る。
            foreach (Match m in Regex.Matches(rawName, "【([^】]+)】|\"([^\"]+)\"|“([^”]+)”"))
            {
                var phrase = m.Groups.Cast<Group>().Skip(1).FirstOrDefault(g => g.Success);
                if (phrase == null || Regex.IsMatch(phrase.Value, @"(?i)対応|アバター|avatars?|sale|無料|update|liltoon|vrchat|3d")) continue;
                var alias = Norm(phrase.Value);
                if (alias.Length >= 4 && !GenericWords.Contains(alias) && !AvatarNames.Contains(alias) && !k.quoted.Contains(alias)) k.quoted.Add(alias);
            }
            Uri u;
            if (!string.IsNullOrEmpty(item.shopUrl) && Uri.TryCreate(item.shopUrl, UriKind.Absolute, out u))
            {
                var host = u.Host.ToLowerInvariant();
                if (host.EndsWith(".booth.pm")) k.shopSub = Norm(host.Substring(0, host.Length - ".booth.pm".Length));
            }
            k.shopId = k.shopSub.Length > 0 ? k.shopSub : k.shop;
            if (item.files != null)
                foreach (var f in item.files)
                {
                    foreach (Match m in ArchiveRe.Matches(f ?? ""))
                    {
                        var stem = Norm(StripVersion(m.Groups[1].Value));
                        if (stem.Length >= 3 && !GenericWords.Contains(stem) && !k.files.Contains(stem)) k.files.Add(stem);
                        var cleaned = StripVersion(m.Groups[1].Value);
                        for (int pass = 0; pass < 2; pass++) cleaned = FileAvatarRe.Replace(cleaned, " ");
                        cleaned = Norm(StripVersion(cleaned.Trim(' ', '_', '-', '.')));
                        if (cleaned.Length >= 4 && !GenericWords.Contains(cleaned) && !AvatarNames.Contains(cleaned) && !cleaned.All(char.IsDigit) && !k.fileCommon.Contains(cleaned)) k.fileCommon.Add(cleaned);
                    }
                }
            if (k.files.Count >= 2)
            {
                foreach (var common in new[] { CommonPart(k.files, true), CommonPart(k.files, false) })
                    if (common.Length >= 3 && !GenericWords.Contains(common) && !common.All(char.IsDigit) && !k.fileCommon.Contains(common)) k.fileCommon.Add(common);
            }
            _keysCache[item.itemId] = k;
            return k;
        }

        static string CommonPart(List<string> list, bool prefix)
        {
            var first = list[0];
            int n = first.Length;
            foreach (var s in list)
            {
                int i = 0;
                while (i < n && i < s.Length && (prefix ? s[i] == first[i] : s[s.Length - 1 - i] == first[first.Length - 1 - i])) i++;
                n = i;
            }
            return prefix ? first.Substring(0, n) : first.Substring(first.Length - n);
        }

        // ---------- 점수 ----------

        static float Sim(string a, string b)
        {
            if (a.Length == 0 || b.Length == 0) return 0f;
            if (a == b) return 1f;
            var s = a.Length <= b.Length ? a : b;
            var l = a.Length <= b.Length ? b : a;
            if (s.Length < 4 || !l.Contains(s)) return 0f;
            // 긴 이름 속에 짧은 이름이 조금 들어 있는 것("…_아바타이름")은 낮게.
            return 0.4f + 0.6f * s.Length / l.Length;
        }

        static float Score(Keys k, List<Evidence> evidence, string parentNorm, bool shopSingle, out bool shopHit, out float nameScore)
        {
            float best = 0f;
            // 이름에 낱말이 많은 상품(대응 아바타를 죽 적은 옷 등)은 낱말 하나가 같아도 약하게 본다.
            float tokenWeight = k.tokens.Count <= 3 ? 0.75f : 0.6f;
            foreach (var e in evidence)
            {
                if (e.text.Length < 3 || GenericWords.Contains(e.text) || (AvatarNames.Contains(e.text) && !k.avatarProduct)) continue;
                if (k.avatarProduct && AvatarNames.Contains(e.text) && parentNorm.Length > 0 && parentNorm != "avatars" && parentNorm != "characters" && ShopSim(parentNorm, k) < 0.8f && !ShopPrefix(parentNorm, k)) continue;
                // 파일 이름은 통째로 같을 때만 확실하게 친다. 일부만 같은 것("옷이름_아바타.zip" 속 아바타 이름)은 약하게.
                foreach (var f in k.files) best = Mathf.Max(best, e.weight * (e.text == f ? 1f : Mathf.Min(PartialFile, Sim(e.text, f))));
                foreach (var f in k.fileCommon) best = Mathf.Max(best, e.weight * Sim(e.text, f));
                foreach (var q in k.quoted) best = Mathf.Max(best, e.weight * Sim(e.text, q));
                best = Mathf.Max(best, e.weight * Sim(e.text, k.core));
                // 낱말 하나만 같은 것은 후보로만 올린다.
                foreach (var t in k.tokens) best = Mathf.Max(best, e.weight * tokenWeight * Sim(e.text, t));
            }
            nameScore = best;
            var folderName = evidence.Count > 0 ? evidence[0].text : "";
            bool own = ShopSim(folderName, k) >= 0.8f;
            bool strong = own || ShopSim(parentNorm, k) >= 0.8f;
            // 상점 이름과 주소가 앞부분만 같은 경우("Kyubi closet" / kyubihome)는 약한 근거로만 쓴다.
            bool weak = !strong && (ShopPrefix(folderName, k) || ShopPrefix(parentNorm, k));
            shopHit = strong || weak;
            // "그 상점에서 산 것이 하나뿐"은 상점 이름으로 된 폴더 자신에게만 쓴다 (그 아래 폴더에는 쓰지 않는다).
            if (strong) best = Mathf.Min(1f, Mathf.Max(best + 0.15f, shopSingle && own ? 0.9f : 0.45f));
            else if (weak && best > 0f) best = Mathf.Min(1f, best + 0.15f);
            return best;
        }

        static float ShopSim(string text, Keys k)
        {
            if (string.IsNullOrEmpty(text) || text.Length < 3) return 0f;
            return Mathf.Max(Sim(text, k.shop), Sim(text, k.shopSub));
        }

        static bool ShopPrefix(string text, Keys k)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var shop in new[] { k.shop, k.shopSub })
            {
                int n = 0;
                while (n < text.Length && n < shop.Length && text[n] == shop[n]) n++;
                if (n >= 5 && n * 2 >= Math.Min(text.Length, shop.Length)) return true;
            }
            return false;
        }

        static List<Evidence> EvidenceFor(string folder)
        {
            List<Evidence> list;
            if (_evidenceCache.TryGetValue(folder, out list)) return list;
            list = new List<Evidence> { new Evidence(Norm(Path.GetFileName(folder)), 1f) };
            var seen = new HashSet<string> { list[0].text };
            var noVersion = Norm(StripVersion(Path.GetFileName(folder)));
            if (noVersion.Length >= 3 && seen.Add(noVersion)) list.Add(new Evidence(noVersion, 1f));
            int n = 0;
            foreach (var sub in AssetDatabase.GetSubFolders(folder))
            {
                var t = Norm(Path.GetFileName(sub));
                if (t.Length < 3 || GenericWords.Contains(t) || !seen.Add(t)) continue;
                list.Add(new Evidence(t, SubWeight));
                if (++n >= 12) break;
            }
            n = 0;
            foreach (var guid in AssetDatabase.FindAssets("", new[] { folder }).Take(1200))
            {
                var assetPath = AssetDatabase.GUIDToAssetPath(guid);
                var ext = Path.GetExtension(assetPath).ToLowerInvariant();
                if (ext != ".prefab" && ext != ".fbx" && ext != ".cs" && ext != ".shader" && ext != ".unitypackage" && ext != ".controller") continue;
                var t = Norm(StripVersion(Path.GetFileNameWithoutExtension(assetPath)));
                if (t.Length < 3 || GenericWords.Contains(t) || !seen.Add(t)) continue;
                list.Add(new Evidence(t, AvatarNames.Contains(t) ? PrefabWeight : 0.86f));
                if (++n >= 100) break;
            }
            _evidenceCache[folder] = list;
            return list;
        }

        static Suggestion Suggest(string folder, List<Evidence> evidence, string parentNorm, IList<BoothPurchases.Item> purchases, Dictionary<string, int> shopCount, out bool multiItemShop, out bool anyShop)
        {
            var s = new Suggestion { folder = folder };
            bool multi = false;
            anyShop = false;
            foreach (var item in purchases)
            {
                var k = KeysFor(item);
                int c;
                shopCount.TryGetValue(k.shopId, out c);
                bool shopHit;
                float nameScore;
                float score = Score(k, evidence, parentNorm, c == 1, out shopHit, out nameScore);
                if (nameScore > s.nameBest) s.nameBest = nameScore;
                if (shopHit) anyShop = true;
                if (shopHit && c > 1) multi = true;
                if (score < ListScore) continue;
                s.candidates.Add(new Candidate { item = item, score = score });
            }
            s.candidates.Sort((a, b) => b.score.CompareTo(a.score));
            if (s.candidates.Count > 12) s.candidates.RemoveRange(12, s.candidates.Count - 12);
            var best = s.Best;
            s.sure = best != null && best.score >= SureScore && (s.candidates.Count < 2 || best.score - s.candidates[1].score >= SureGap);
            multiItemShop = multi;
            // 점수가 낮은 것만 있으면 후보로 보여 주지 않는다.
            if (best != null && best.score < ShowScore) s.candidates.Clear();
            return s;
        }

        /// <summary>
        /// 폴더마다 맞을 만한 구매 상품을 점수순으로 돌려준다.
        /// 상점 이름으로 된 폴더에 상품이 여럿이면 그 아래 폴더로 나눠서 맞춘다.
        /// </summary>
        public static List<Suggestion> Build(IList<string> folders, IList<BoothPurchases.Item> purchases,
            Func<string, List<Evidence>> evidenceOf = null, Func<string, string[]> subFoldersOf = null)
        {
            if (evidenceOf == null) evidenceOf = EvidenceFor;
            if (subFoldersOf == null) subFoldersOf = AssetDatabase.GetSubFolders;

            var shopCount = new Dictionary<string, int>();
            foreach (var item in purchases)
            {
                var id = KeysFor(item).shopId;
                if (id.Length == 0) continue;
                int c;
                shopCount.TryGetValue(id, out c);
                shopCount[id] = c + 1;
            }

            var result = new List<Suggestion>();
            Action<string, int> visit = null;
            visit = (folder, depth) =>
            {
                var parent = Norm(Path.GetFileName(Path.GetDirectoryName(folder) ?? ""));
                if (parent == "assets") parent = "";
                bool multi, shop;
                var row = Suggest(folder, evidenceOf(folder), parent, purchases, shopCount, out multi, out shop);
                float ownBest = purchases.Count > 0 ? purchases.Max(item => OwnNameScore(KeysFor(item), folder)) : 0f;
                if (depth < 3 && ownBest < SureScore)
                {
                    var children = subFoldersOf(folder).Where(f => !GenericWords.Contains(Norm(Path.GetFileName(f)))).ToArray();
                    bool split = false;
                    foreach (var sub in children)
                    {
                        bool m, h;
                        var child = Suggest(sub, evidenceOf(sub), Norm(Path.GetFileName(folder)), purchases, shopCount, out m, out h);
                        if (child.sure && child.nameBest >= SureScore) split = true;
                    }
                    if (split)
                    {
                        foreach (var sub in children) visit(sub, depth + 1);
                        return;
                    }
                }
                result.Add(row);
            };
            foreach (var folder in folders) visit(folder, 0);

            // 한 상품이 여러 폴더에서 "확실"이면 가장 점수 높은 곳만 남긴다.
            var top = new Dictionary<string, Suggestion>();
            foreach (var s in result)
            {
                if (!s.sure) continue;
                Suggestion other;
                if (top.TryGetValue(s.Best.item.itemId, out other))
                {
                    if (other.Best.score >= s.Best.score) { s.sure = false; continue; }
                    other.sure = false;
                }
                top[s.Best.item.itemId] = s;
            }
            return result;
        }

        /// <summary>임포트한 패키지 이름과 폴더로 구매 상품을 찾는다. 확실할 때만 돌려준다.</summary>
        public static BoothPurchases.Item MatchPackage(string packageName, IList<string> roots, IList<BoothPurchases.Item> purchases)
        {
            if (purchases == null || purchases.Count == 0) return null;
            var evidence = new List<Evidence>();
            var packageStem = Regex.Replace(packageName ?? "", @"(?i)\.(unitypackage|zip|rar|7z)$", "");
            var pkg = Norm(StripVersion(packageStem));
            if (pkg.Length >= 3) evidence.Add(new Evidence(pkg, 1f));
            string parent = "";
            if (roots != null)
                foreach (var r in roots)
                {
                    foreach (var e in EvidenceFor(r))
                        if (!evidence.Any(x => x.text == e.text)) evidence.Add(e);
                    var p = Norm(Path.GetFileName(Path.GetDirectoryName(r) ?? ""));
                    if (p != "assets" && p.Length > 0) parent = p;
                }
            if (evidence.Count == 0) return null;

            var shopCount = new Dictionary<string, int>();
            bool multiItemShop, anyShop;
            var s = Suggest("", evidence, parent, purchases, shopCount, out multiItemShop, out anyShop);
            return s.sure ? s.Best.item : null;
        }

        /// <summary>
        /// 상점 폴더째로 등록된 항목 가운데, 그 아래 폴더 하나가 상품 이름과 맞는 것을 찾는다.
        /// 그 폴더로 연결하면 항목이 그 폴더로 좁혀지고, 옆의 다른 상품 폴더를 따로 등록할 수 있게 된다.
        /// </summary>
        public static List<Suggestion> Narrow(IList<BoothPurchases.Item> purchases, Func<string, string[]> subFoldersOf = null)
        {
            if (subFoldersOf == null) subFoldersOf = AssetDatabase.GetSubFolders;
            var result = new List<Suggestion>();
            var byId = new Dictionary<string, BoothPurchases.Item>();
            foreach (var p in purchases) byId[p.itemId] = p;
            var ignored = BoothLibraryDB.Data.ignoredFolders;
            foreach (var e in BoothLibraryDB.Data.entries)
            {
                string id;
                BoothPurchases.Item item;
                if (!BoothFetcher.TryGetItemId(e.boothUrl, out id) || !byId.TryGetValue(id, out item)) continue;
                var k = KeysFor(item);
                foreach (var folder in BoothLibraryDB.ExistingFolders(e))
                {
                    if (OwnNameScore(k, folder) >= SureScore) continue;
                    var subs = subFoldersOf(folder);
                    if (subs.Length < 2) continue;
                    string hit = null;
                    float best = 0f;
                    foreach (var sub in subs)
                    {
                        var guid = AssetDatabase.AssetPathToGUID(sub);
                        if (BoothLibraryDB.FindByGuid(guid) != null || ignored.Contains(guid)) continue;
                        float sc = OwnNameScore(k, sub);
                        if (sc >= SureScore && sc > best) { hit = sub; best = sc; }
                    }
                    if (hit == null) continue;
                    var s = new Suggestion { folder = hit, sure = true, nameBest = best };
                    s.candidates.Add(new Candidate { item = item, score = best });
                    result.Add(s);
                }
            }
            return result;
        }

        static float OwnNameScore(Keys k, string folder)
        {
            var name = Path.GetFileName(folder);
            var ev = new List<Evidence> { new Evidence(Norm(name), 1f), new Evidence(Norm(StripVersion(name)), 1f) };
            bool shopHit;
            float nameScore;
            Score(k, ev, "", false, out shopHit, out nameScore);
            return nameScore;
        }

        // ---------- 연결 ----------

        public static void ApplyTo(BoothEntry e, BoothPurchases.Item item)
        {
            e.name = item.name;
            e.boothUrl = item.Url;
            e.shopName = item.shopName ?? "";
            e.shopUrl = item.shopUrl ?? "";
            e.price = item.price ?? "";
            var r = new BoothFetcher.Result { name = item.name, boothCategory = item.boothCategory, tags = item.tags != null ? item.tags.ToArray() : null };
            var cat = BoothFetcher.SuggestCategory(r, BoothLibraryDB.Data.categories);
            if (!string.IsNullOrEmpty(cat) || string.IsNullOrEmpty(e.category)) e.category = cat;
        }

        /// <summary>폴더를 구매 상품에 연결한다. 그 상품이 이미 등록돼 있으면 폴더만 더한다.</summary>
        public static BoothEntry Link(string folder, BoothPurchases.Item item, bool save)
        {
            var guid = AssetDatabase.AssetPathToGUID(folder);
            if (string.IsNullOrEmpty(guid)) return null;
            BoothEntry e = null;
            foreach (var x in BoothLibraryDB.Data.entries)
            {
                string id;
                if (BoothFetcher.TryGetItemId(x.boothUrl, out id) && id == item.itemId) { e = x; break; }
            }
            byte[] thumb = null;
            if (e == null)
            {
                e = new BoothEntry();
                ApplyTo(e, item);
                thumb = BoothPurchases.ThumbBytes(item.itemId);
            }
            // 더 안쪽 폴더로 연결하면, 그 폴더를 품고 있던 상위 폴더는 뺀다.
            for (int i = e.folderGuids.Count - 1; i >= 0; i--)
            {
                var p = AssetDatabase.GUIDToAssetPath(e.folderGuids[i]);
                if (string.IsNullOrEmpty(p) || !folder.StartsWith(p + "/")) continue;
                e.folderGuids.RemoveAt(i);
                if (i < e.folderPaths.Count) e.folderPaths.RemoveAt(i);
            }
            if (!e.folderGuids.Contains(guid))
            {
                e.folderGuids.Add(guid);
                e.folderPaths.Add(folder);
            }
            BoothLibraryDB.Upsert(e, thumb, save);
            return e;
        }
    }
}
