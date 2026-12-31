using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace Uragirimono.BoothLibrary
{
    /// <summary>Booth 상품 주소에서 이름·상점·썸네일을 받아 온다.</summary>
    public static class BoothFetcher
    {
        public class Result
        {
            public bool ok;
            public string error;
            public string itemId;
            public string name;
            public string shopName;
            public string shopUrl;
            public string price;
            public string boothCategory;
            public string[] tags;
            public byte[] image;
        }

        [Serializable] class ItemJson
        {
            public string name;
            public string price;
            public CategoryJson category;
            public ImageJson[] images;
            public ShopJson shop;
            public TagJson[] tags;
        }
        [Serializable] class CategoryJson { public string name; }
        [Serializable] class ImageJson { public string original; public string resized; }
        [Serializable] class ShopJson { public string name; public string url; }
        [Serializable] class TagJson { public string name; }

        static readonly Regex ItemRe = new Regex(@"booth\.pm/(?:[a-zA-Z]{2}(?:-[a-zA-Z]{2})?/)?items/(\d+)", RegexOptions.IgnoreCase);

        public static bool TryGetItemId(string url, out string id)
        {
            id = null;
            if (string.IsNullOrEmpty(url)) return false;
            var m = ItemRe.Match(url);
            if (!m.Success) return false;
            id = m.Groups[1].Value;
            return true;
        }

        public static void Fetch(string itemId, Action<Result> done)
        {
            var req = UnityWebRequest.Get("https://booth.pm/ja/items/" + itemId + ".json");
            req.SetRequestHeader("Accept", "application/json");
            req.SetRequestHeader("Cookie", "adult=t");
            req.timeout = 20;
            req.SendWebRequest().completed += _ =>
            {
                var r = new Result { itemId = itemId };
                var urls = new List<string>();
                try
                {
                    if (req.result != UnityWebRequest.Result.Success)
                    {
                        r.error = req.responseCode == 404 ? L.T("상품을 찾을 수 없음 (비공개이거나 삭제됨)") : L.T("받아 오지 못함: ") + req.error;
                        done(r);
                        return;
                    }
                    var j = JsonUtility.FromJson<ItemJson>(req.downloadHandler.text);
                    if (j == null || string.IsNullOrEmpty(j.name))
                    {
                        r.error = L.T("상품 정보를 읽지 못함");
                        done(r);
                        return;
                    }
                    r.ok = true;
                    r.name = j.name;
                    r.price = j.price;
                    if (j.shop != null) { r.shopName = j.shop.name; r.shopUrl = j.shop.url; }
                    if (j.category != null) r.boothCategory = j.category.name;
                    if (j.tags != null)
                    {
                        r.tags = new string[j.tags.Length];
                        for (int i = 0; i < j.tags.Length; i++) r.tags[i] = j.tags[i] != null ? j.tags[i].name : "";
                    }
                    if (j.images != null && j.images.Length > 0 && j.images[0] != null)
                    {
                        var img = j.images[0];
                        if (!string.IsNullOrEmpty(img.resized) && img.resized.Contains("/c/72x72_a2_g5/"))
                            urls.Add(img.resized.Replace("/c/72x72_a2_g5/", "/c/300x300_a2_g5/"));
                        if (!string.IsNullOrEmpty(img.original)) urls.Add(img.original);
                        if (!string.IsNullOrEmpty(img.resized)) urls.Add(img.resized);
                    }
                }
                catch (Exception ex)
                {
                    r.ok = false;
                    r.error = L.T("상품 정보를 읽지 못함: ") + ex.Message;
                    done(r);
                    return;
                }
                finally
                {
                    req.Dispose();
                }
                DownloadImage(urls, 0, r, done);
            };
        }

        static void DownloadImage(List<string> urls, int index, Result r, Action<Result> done)
        {
            if (index >= urls.Count)
            {
                done(r);
                return;
            }
            var req = UnityWebRequest.Get(urls[index]);
            req.timeout = 20;
            req.SendWebRequest().completed += _ =>
            {
                byte[] bytes = null;
                if (req.result == UnityWebRequest.Result.Success) bytes = req.downloadHandler.data;
                req.Dispose();
                var thumb = bytes != null ? NormalizeThumb(bytes) : null;
                if (thumb == null)
                {
                    DownloadImage(urls, index + 1, r, done);
                    return;
                }
                r.image = thumb;
                done(r);
            };
        }

        /// <summary>그림 하나를 받아 썸네일 크기로 돌려준다. 실패하면 null.</summary>
        public static void FetchImage(string url, Action<byte[]> done)
        {
            var req = UnityWebRequest.Get(url);
            req.timeout = 20;
            req.SendWebRequest().completed += _ =>
            {
                byte[] bytes = null;
                if (req.result == UnityWebRequest.Result.Success) bytes = req.downloadHandler.data;
                req.Dispose();
                byte[] thumb = null;
                try { if (bytes != null) thumb = NormalizeThumb(bytes); } catch { }
                done(thumb);
            };
        }

        /// <summary>긴 변이 max 를 넘으면 줄여서 JPG 로 돌려준다. 그림이 아니면 null.</summary>
        public static byte[] NormalizeThumb(byte[] raw, int max = 320)
        {
            if (raw == null || raw.Length < 4) return null;
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            Texture2D dst = null;
            try
            {
                if (!src.LoadImage(raw, false)) return null;
                int w = src.width, h = src.height;
                if (w <= 8 && h <= 8) return null;
                float s = Mathf.Min(1f, (float)max / Mathf.Max(w, h));
                bool isJpg = raw[0] == 0xFF && raw[1] == 0xD8;
                if (s >= 1f) return isJpg ? raw : src.EncodeToJPG(90);

                int nw = Mathf.Max(1, Mathf.RoundToInt(w * s)), nh = Mathf.Max(1, Mathf.RoundToInt(h * s));
                src.filterMode = FilterMode.Trilinear;
                var rt = RenderTexture.GetTemporary(nw, nh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var prev = RenderTexture.active;
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                dst = new Texture2D(nw, nh, TextureFormat.RGBA32, false);
                dst.ReadPixels(new Rect(0, 0, nw, nh), 0, 0);
                dst.Apply();
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                return dst.EncodeToJPG(90);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(src);
                if (dst != null) UnityEngine.Object.DestroyImmediate(dst);
            }
        }

        /// <summary>Booth 분류·태그·이름으로 우리 분류를 짐작한다. 목록에 없으면 "".</summary>
        public static string SuggestCategory(Result r, List<string> categories)
        {
            var text = (r.name ?? "").ToLowerInvariant();
            if (r.tags != null) foreach (var t in r.tags) text += " " + (t ?? "").ToLowerInvariant();
            var bc = r.boothCategory ?? "";
            var title = (r.name ?? "").ToLowerInvariant();

            bool hair = Has(text, "髪", "ヘア", "헤어", "ウィッグ") || Regex.IsMatch(text, @"(?<![a-z])hair(?![a-z])");
            bool shader = Has(text, "shader", "シェーダー", "셰이더");
            bool makeup = Has(text, "メイク", "makeup", "make up", "메이크업", "テクスチャ", "texture", "ネイル", "nail", "瞳", "アイテクスチャ");

            string pick;
            if (Has(title, "makeup", "make up", "メイク", "メイクアップ", "eye texture", "eye fix", "フィックス", "메이크업")) pick = "텍스처·메이크업";
            else if (Has(title, "ギミック", "gimmick", "システム", "system", "기믹")) pick = "기믹";
            else if (bc.Contains("キャラクター")) pick = "아바타";
            else if (bc.Contains("衣装")) pick = hair && !Has(text, "衣装", "服", "outfit", "costume") ? "머리" : "옷";
            else if (bc.Contains("装飾品")) pick = hair ? "머리" : "액세서리";
            else if (bc.Contains("モーション")) pick = "모션·포즈";
            else if (bc.Contains("テクスチャ")) pick = "텍스처·메이크업";
            else if (bc.Contains("ツール")) pick = shader ? "셰이더" : "기믹";
            else if (bc.Contains("小道具") || bc.Contains("環境") || bc.Contains("ワールド")) pick = "소품·월드";
            else if (hair) pick = "머리";
            else if (shader) pick = "셰이더";
            else if (makeup) pick = "텍스처·메이크업";
            else if (Has(title, "衣装", "コーデ", "dress", "jacket", "bikini", "bodysuit", "outfit", "sweater", "shirt", "skirt", "ジャージ", "セーラー", "バニー", "メイド")) pick = "옷";
            else if (Has(title, "pose", "ポーズ", "motion", "モーション")) pick = "모션·포즈";
            else if (Has(title, "earring", "necklace", "glasses", "piercing", "ピアス", "ネックレス", "眼鏡", "アクセサリー")) pick = "액세서리";
            else if (Has(title, "world", "ワールド", "chair", "furniture", "room", "椅子")) pick = "소품·월드";
            else pick = "기타";

            return categories != null && categories.Contains(pick) ? pick : "";
        }

        static bool Has(string text, params string[] words)
        {
            foreach (var w in words) if (text.Contains(w)) return true;
            return false;
        }
    }
}
