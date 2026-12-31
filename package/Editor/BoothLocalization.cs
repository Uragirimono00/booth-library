using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Uragirimono.BoothLibrary
{
    [InitializeOnLoad]
    static class L
    {
        const string Pref = "BoothLibrary.language";
        static readonly Dictionary<string, string[]> Text = new Dictionary<string, string[]>();
        static string language;
        public static event Action Changed;
        public static string Language
        {
            get
            {
                return language;
            }
        }
        static L()
        {
            var fallback = Application.systemLanguage == SystemLanguage.Korean ? "ko" : Application.systemLanguage == SystemLanguage.Japanese ? "ja" : "en";
            language = EditorPrefs.GetString(Pref, fallback);
            foreach (var line in Table.Split('\n'))
            {
                var fields = line.TrimEnd('\r').Split('\t');
                if (fields.Length == 3) Text[fields[0].Replace("\\n", "\n")] = new[] { fields[1].Replace("\\n", "\n"), fields[2].Replace("\\n", "\n") };
            }
        }
        public static string T(string source)
        {
            if (source == null) return "";
            if (Language == "ko") return source;
            string[] translated;
            return Text.TryGetValue(source, out translated) ? translated[Language == "ja" ? 0 : 1] : source;
        }
        public static string F(string source, params object[] args) { return string.Format(T(source), args); }
        public static void Set(string language)
        {
            EditorPrefs.SetString(Pref, language);
            L.language = language;
            if (Changed != null) Changed();
            foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (window is BoothLibraryWindow) window.titleContent = new GUIContent(T("부스 라이브러리"));
                if (window is BoothCategoryWindow) window.titleContent = new GUIContent(T("분류 관리"));
                if (window is BoothPurchasePicker) window.titleContent = new GUIContent(T("구매 목록"));
                window.Repaint();
            }
            EditorApplication.RepaintProjectWindow();
        }
        public static void AddLanguageMenu(GenericMenu menu)
        {
            var root = T("언어") + "/";
            menu.AddItem(new GUIContent(root + "한국어"), Language == "ko", () => Set("ko"));
            menu.AddItem(new GUIContent(root + "日本語"), Language == "ja", () => Set("ja"));
            menu.AddItem(new GUIContent(root + "English"), Language == "en", () => Set("en"));
        }
        const string Table = @"
업데이트 파일 보기	更新ファイルを見る	View update files
구버전으로 등록되어 있습니다. 업데이트할지는 직접 선택할 수 있습니다.	旧バージョンとして登録されています。更新するかどうかはご自身で選べます。	An older version is registered. You choose whether to update.
버전 등록하기	バージョンを登録	Register version
버전 기록 수정	バージョン記録を編集	Edit version record
버전 미등록	バージョン未登録	Version not registered
임포트됨 · 버전 미등록	インポート済み · バージョン未登録	Imported · version not registered
구버전 {0} → {1}	旧バージョン {0} → {1}	Outdated {0} → {1}
감지 {0} · 등록 필요	検出 {0} · 登録が必要	Detected {0} · register version
버전 정보 충돌 · 등록 필요	バージョン情報が不一致 · 要登録	Version conflict · registration needed
기존 폴더 버전 찾기	既存フォルダーのバージョンを検索	Find existing folder versions
폴더 {0}개 확인 · 버전 후보 {1}개 · 충돌 {2}개	{0}フォルダー確認 · 候補{1}件 · 不一致{2}件	{0} folders checked · {1} version candidates · {2} conflicts
비교할 판매 파일	比較する配布ファイル	Seller file to compare
비교 대상 선택…	比較対象を選択…	Choose comparison target…
폴더에서 찾은 버전	フォルダー内のバージョン情報	Version evidence in folder
폴더에서 다시 찾기	フォルダーを再検索	Rescan folder
폴더에서 찾은 근거를 확인한 뒤 버전을 등록하세요. 비교 대상 선택은 설치 버전을 바꾸지 않습니다.	フォルダー内の根拠を確認してから登録してください。比較対象を選んでも導入バージョンは変わりません。	Review folder evidence before registering. Choosing a comparison target does not change the installed version.
서로 다른 버전 정보가 있습니다. 근거를 보고 설치 버전을 선택하세요.	異なるバージョン情報があります。根拠を確認して導入版を選択してください。	Conflicting versions were found. Review the evidence and choose the installed version.
폴더에서 버전 정보를 찾지 못했습니다. 직접 입력할 수 있습니다.	バージョン情報が見つかりませんでした。手動で入力できます。	No version information was found in the folder. You can enter it manually.
이름에서 찾은 버전 후보입니다. 등록 전에 확인하세요.	名前から見つけた候補です。登録前に確認してください。	This candidate comes from a name. Verify it before registering.
부스 라이브러리	BOOTHライブラリ	Booth Library
언어	言語	Language
하루 한 번 업데이트 확인	1日1回更新を確認	Check for updates daily
전체	すべて	All
프로젝트에 있음	プロジェクト内	In project
폴더 미연결	未リンク	Not linked
등록 안 한 폴더	未登録フォルダー	Unlinked folders
분류 없음	未分類	Uncategorized
업데이트 있음	更新あり	Updates
미임포트	未インポート	Not imported
임포트 미확인	インポート未確認	Import not confirmed
임포트됨	インポート済み	Imported
임포트됨 · 버전 미확인	インポート済み · バージョン不明	Imported · version unknown
폴더 없음	フォルダーなし	Folder missing
판매 파일 변경	配布ファイル変更	Seller files changed
새 버전 {0}	新バージョン {0}	New version {0}
설치 {0} · 비교 미확인	導入 {0} · 比較不可	Installed {0} · not comparable
설치 {0} · 같은 버전	導入 {0} · 同じバージョン	Installed {0} · same version
설치 버전	導入バージョン	Installed version
설치 패키지	導入パッケージ	Installed package
마지막 임포트	最終インポート	Last import
버전·업데이트	バージョン・更新	Version & updates
판매 파일	配布ファイル	Seller files
파일 목록 기준	ファイル一覧の基準	File list baseline
변경 확인	変更を確認済みにする	Mark reviewed
변경 확인 시각	変更検知日時	Change detected
마지막 확인	最終確認	Last checked
변경 전 파일	変更前のファイル	Previous files
파일명·파일 ID 변경을 비교합니다. 같은 이름·ID로 내용만 교체된 파일은 감지하지 못할 수 있습니다.	ファイル名・ファイルIDの変更を比較します。同名・同IDで内容だけ差し替えられた場合は検出できないことがあります。	Compares file names and IDs. Content replaced under the same name and ID may not be detected.
기존 폴더의 버전은 자동으로 확정하지 않습니다. 알고 있는 설치 버전과 패키지 파일명을 기록할 수 있습니다.	既存フォルダーのバージョンは自動確定しません。導入済みのバージョンとパッケージ名を記録できます。	Existing folders do not establish a version. Record the installed version and package name if known.
버전 미확인	バージョン不明	Version unknown
패키지 임포트…	パッケージをインポート…	Import package…
아바타	アバター	Avatars
옷	衣装	Clothing
머리	髪型	Hair
액세서리	アクセサリー	Accessories
기믹	ギミック	Gimmicks
텍스처·메이크업	テクスチャ・メイク	Textures & makeup
모션·포즈	モーション・ポーズ	Motions & poses
셰이더	シェーダー	Shaders
도구	ツール	Tools
소품·월드	小物・ワールド	Props & worlds
기타	その他	Other
Booth 구매 목록 불러오기	BOOTH購入一覧を取得	Fetch Booth purchases
구매 목록 불러오기	購入一覧を取得	Fetch purchases
구매 목록	購入一覧	Purchases
구매 목록에서	購入一覧から	From purchases
구매 목록에서 찾기…	購入一覧から検索…	Find in purchases…
구매 상품 자동 분류·폴더 연결	購入品を自動分類・リンク	Auto-categorize & link purchases
Booth 로그인 정보 지우기	BOOTHログイン情報を削除	Clear Booth sign-in
로그인 정보 지우기	ログイン情報を削除	Clear sign-in
구매 목록 지우기	購入一覧を削除	Clear purchase list
이 도구의 브라우저에 남은 Booth 로그인을 지울까요?	このツールのブラウザーに保存したBOOTHログインを削除しますか？	Clear Booth sign-in saved in this tool's browser?
불러온 구매 목록을 지울까요?\n등록한 항목은 그대로 남습니다.	取得した購入一覧を削除しますか？\n登録済みの項目は残ります。	Clear the fetched purchase list?\nRegistered entries will be kept.
로그인 브라우저/	ログイン用ブラウザー/	Sign-in browser/
브라우저	ブラウザー	Browser
브라우저 실행 파일	ブラウザーの実行ファイル	Browser executable
직접 고르기…	手動で選択…	Choose executable…
Booth 페이지	BOOTHページ	Booth page
Booth 페이지 열기	BOOTHページを開く	Open Booth page
라이브러리	ライブラリ	Library
폴더 등록	フォルダー登録	Register folder
항목 편집	項目を編集	Edit item
패키지 등록 — 	パッケージ登録 — 	Register package — 
폴더 보기	フォルダーを表示	Show folder
폴더를 여기로 끌어다 놓기	フォルダーをここにドロップ	Drop folders here
프로젝트 창·인스펙터에 표시	Project・Inspectorに表示	Show in Project & Inspector
패키지 임포트 뒤 등록 창 띄우기	インポート後に登録画面を表示	Show registration after import
이름	名前	Name
이름 없음	名称未設定	Untitled
상점	ショップ	Shop
패키지	パッケージ	Package
분류	カテゴリ	Category
분류/	カテゴリ/	Category/
분류 관리	カテゴリ管理	Manage categories
분류 관리…	カテゴリ管理…	Manage categories…
새 분류	新しいカテゴリ	New category
메모	メモ	Notes
폴더	フォルダー	Folder
Booth 주소	BOOTH URL	Booth URL
Booth 상품 주소가 아님	BOOTH商品URLではありません	Not a Booth item URL
이미지 선택	画像を選択	Choose image
썸네일 이미지	サムネイル画像	Thumbnail image
이미지를 읽지 못함	画像を読み込めません	Could not read image
붙여넣기	貼り付け	Paste
다시 받기	再取得	Refresh
받아 오는 중…	取得中…	Fetching…
저장	保存	Save
취소	キャンセル	Cancel
취소됨	キャンセルしました	Cancelled
추가	追加	Add
편집	編集	Edit
편집…	編集…	Edit…
등록	登録	Register
연결	リンク	Link
제외	除外	Ignore
직접	手動	Manual
없음	なし	None
해당하는 항목 없음	該当する項目なし	No matching items
목록에서 빼기	一覧から削除	Remove from list
빼기	削除	Remove
지우기	削除	Clear
저장 폴더 열기	保存先を開く	Open storage folder
주소 복사	URLをコピー	Copy URL
구매 목록 연결	購入一覧とリンク	Link purchases
폴더 {0}개를 구매 상품에 연결할까요?	フォルダー{0}個を購入商品にリンクしますか？	Link {0} folders to purchased items?
확실한 {0}개 연결	確実な{0}件をリンク	Link {0} confident matches
제외한 폴더 {0}개 되돌리기	除外した{0}フォルダーを戻す	Restore {0} ignored folders
구매 목록 {0}개	購入一覧 {0}件	{0} purchases
확실   ·   	確実   ·   	Confident   ·   
등록된 폴더 — 저장하면 이 항목으로 옮김	登録済みフォルダー — 保存するとこの項目へ移動	Already linked — saving moves it to this item
'{0}' 등록을 지울까요?\n폴더와 파일은 그대로 남습니다.	「{0}」を一覧から削除しますか？\nフォルダーとファイルは残ります。	Remove '{0}' from the list?\nFolders and files will be kept.
외 {0}	他{0}件	+{0} more
브라우저 여는 중…	ブラウザーを起動中…	Opening browser…
구매 목록 여는 중…	購入一覧を開いています…	Opening purchase library…
구매 목록 읽는 중… {0}개	購入一覧を読込中… {0}件	Reading purchases… {0} items
상품 정보 받는 중… {0} / {1}	商品情報を取得中… {0} / {1}	Fetching item details… {0} / {1}
브라우저 창에서 Booth 에 로그인해 주세요	ブラウザーでBOOTHにログインしてください	Sign in to Booth in the browser window
구매 목록에서 상품을 찾지 못했습니다	購入一覧から商品を取得できませんでした	No items found in the purchase list
폴더 연결 중…	フォルダーをリンク中…	Linking folders…
구매 {0}개 · 폴더 {1}개 자동 연결 · 확인 필요 {2}개	購入{0}件 · {1}フォルダーを自動リンク · 要確認{2}件	{0} purchases · {1} folders linked · {2} to review
실패: 	失敗: 	Failed: 
실패: {0}	失敗: {0}	Failed: {0}
브라우저 창이 닫혀서 멈춤	ブラウザーが閉じたため停止	Stopped because the browser closed
로그인이 필요합니다. 구매 목록 불러오기에서 로그인해 주세요.	ログインが必要です。「購入一覧を取得」でログインしてください。	Sign-in required. Use Fetch purchases to sign in.
로그인이 풀렸습니다. 다시 불러와 주세요.	ログインの有効期限が切れました。もう一度取得してください。	Sign-in expired. Fetch the purchase list again.
로그인을 기다리다 시간이 지났습니다.	ログインの待機時間を超えました。	Timed out waiting for sign-in.
구매 목록 페이지를 읽지 못했습니다.	購入一覧のページを読み込めませんでした。	Could not read the purchase page.
구매 목록 페이지가 열리지 않습니다 ({0}).	購入一覧を開けません ({0})。	Could not open the purchase page ({0}).
브라우저 응답 길이 오류	ブラウザーの応答サイズが不正	Invalid browser response length
브라우저 응답 시간 초과	ブラウザーの応答がタイムアウト	Browser response timed out
브라우저 응답 오류	ブラウザーの応答エラー	Browser response error
브라우저 응답이 잘림	ブラウザーの応答が不完全	Incomplete browser response
브라우저 응답을 읽지 못했습니다.	ブラウザーの応答を読み込めません。	Could not read the browser response.
브라우저 창에 연결하지 못했습니다.	ブラウザーに接続できません。	Could not connect to the browser.
브라우저 창이 닫혔습니다.	ブラウザーが閉じられました。	Browser window closed.
브라우저가 열리지 않았습니다.	ブラウザーを起動できません。	Could not open the browser.
쓸 수 있는 브라우저를 찾지 못했습니다. 브라우저 메뉴에서 직접 골라 주세요.	対応するブラウザーが見つかりません。ブラウザーメニューから選択してください。	No supported browser found. Choose one in the browser menu.
페이지 스크립트 오류: 	ページスクリプトのエラー: 	Page script error: 
상품을 찾을 수 없음 (비공개이거나 삭제됨)	商品が見つかりません（非公開または削除済み）	Item not found (private or deleted)
상품 정보를 읽지 못함	商品情報を読み込めません	Could not read item details
상품 정보를 읽지 못함: 	商品情報を読み込めません: 	Could not read item details: 
받아 오지 못함: 	取得できません: 	Fetch failed: 
다운로드·임포트	ダウンロード・インポート	Download & import
ZIP 안에서 임포트할 패키지를 선택하세요.	ZIP内のインポートするパッケージを選んでください。	Choose a package inside the ZIP to import.
ZIP 안에 Unity 패키지가 없습니다. 다운로드 폴더에서 파일을 확인하세요.	ZIP内にUnityパッケージがありません。ダウンロードフォルダーを確認してください。	No Unity packages in this ZIP. Open the download folder to view its files.
ZIP 열기	ZIPを開く	Open ZIP
임포트	インポート	Import
다운로드 폴더 열기	ダウンロードフォルダーを開く	Open download folder
판매 파일 목록을 먼저 불러오세요.	販売ファイル一覧を先に取得してください。	Fetch the seller file list first.
다운로드한 파일	ダウンロード済みファイル	Downloaded files
패키지 압축 푸는 중…	パッケージを展開中…	Extracting package…
다운로드 파일 정보를 읽지 못했습니다.	ダウンロード情報を読み込めませんでした。	Could not read the download information.
다운로드 브라우저 여는 중…	ダウンロード用ブラウザーを起動中…	Opening download browser…
{0}	{0}	{0}
다운로드 중… {0}	ダウンロード中… {0}	Downloading… {0}
다운로드 중… {0} / {1} MB	ダウンロード中… {0} / {1} MB	Downloading… {0} / {1} MB
이 파일은 Unity 패키지 또는 ZIP이 아닙니다.	このファイルはUnityパッケージでもZIPでもありません。	This file is not a Unity package or ZIP.
다운로드 완료 · 임포트할 패키지를 선택하세요.	ダウンロード完了 · インポートするパッケージを選んでください。	Download complete · Choose a package to import.
다운로드 실패: {0}	ダウンロード失敗: {0}	Download failed: {0}
유효한 Unity 패키지가 아닙니다.	有効なUnityパッケージではありません。	Invalid Unity package.
압축을 풀 파일 크기가 허용 범위를 넘었습니다.	展開するファイルのサイズが上限を超えています。	The extracted file exceeds the size limit.
압축 파일 안의 항목이 너무 많습니다.	アーカイブ内の項目が多すぎます。	Too many entries in the archive.
허용되지 않는 압축 파일 경로입니다.	許可されていないアーカイブパスです。	Archive path is not allowed.
압축 파일 안에서 패키지를 찾지 못했습니다.	アーカイブ内にパッケージが見つかりません。	Package not found in the archive.
압축 파일 크기가 일치하지 않습니다.	アーカイブのサイズが一致しません。	Archive size does not match.
다운로드한 파일을 찾지 못했습니다.	ダウンロードしたファイルが見つかりません。	Downloaded file not found.
다운로드 상품이 일치하지 않습니다.	ダウンロード商品が一致しません。	Downloaded item does not match.
임포트 완료 · 설치 버전을 기록했습니다.	インポート完了 · インストールバージョンを記録しました。	Import complete · Installed version recorded.
다운로드 응답 시간이 지났습니다. 로그인과 구매 권한을 확인해 주세요.	ダウンロードがタイムアウトしました。ログインと購入権限を確認してください。	Download timed out. Check sign-in and purchase access.
브라우저에서 다운로드가 취소되었습니다.	ブラウザーでダウンロードがキャンセルされました。	Download was canceled in the browser.
다운로드 제한 시간이 지났습니다.	ダウンロードの制限時間を超えました。	Download time limit exceeded.
다운로드 응답이 너무 큽니다.	ダウンロード応答が大きすぎます。	Download response is too large.
지원하는 Unity 패키지 또는 압축 파일이 아닙니다.	対応するUnityパッケージまたはアーカイブではありません。	This file is not a supported Unity package or archive.
압축 엔진을 찾지 못했습니다. Editor 폴더의 ArchiveTools를 확인하세요.	展開エンジンが見つかりません。EditorフォルダーのArchiveToolsを確認してください。	Archive engine not found. Check ArchiveTools in the Editor folder.
압축 파일을 읽는 시간이 초과되었습니다.	アーカイブの読み込みがタイムアウトしました。	Reading the archive timed out.
압축 파일을 열 수 없습니다. 손상되었거나 암호가 필요할 수 있습니다.	アーカイブを開けません。破損またはパスワードが必要な可能性があります。	Could not open the archive. It may be damaged or require a password.
암호가 걸린 압축 파일은 지원하지 않습니다.	パスワード付きアーカイブには対応していません。	Password-protected archives are not supported.
압축 파일 안에서 임포트할 패키지를 선택하세요.	アーカイブ内のインポートするパッケージを選んでください。	Choose a package inside the archive to import.
압축 파일 안에 Unity 패키지가 없습니다. 다운로드 폴더에서 파일을 확인하세요.	アーカイブ内にUnityパッケージがありません。ダウンロードフォルダーを確認してください。	No Unity packages in this archive. Open the download folder to view its files.
압축 열기	アーカイブを開く	Open archive
압축 파일 목록 읽는 중…	アーカイブ一覧を読み込み中…	Reading archive contents…
제작자·상점: {0}	制作者・ショップ: {0}	Creator / shop: {0}
제작자 정보 없음	制作者情報なし	Creator unavailable
썸네일 없음	サムネイルなし	Thumbnail unavailable
임포트할 Unity 패키지를 선택하세요.	インポートするUnityパッケージを選んでください。	Choose a Unity package to import.
Booth Library 업데이트	Booth Library の更新	Booth Library updates
HTTPS 저장소 주소 또는 로컬 index.json을 선택하세요.	HTTPSのリポジトリURLまたはローカルindex.jsonを選択してください。	Choose an HTTPS repository URL or local index.json.
Unity에 임포트한 에셋과 Library는 프로젝트별로 보관됩니다.	インポート済みアセットとLibraryはプロジェクト別に保存されます。	Imported Unity assets and Library are stored separately for each project.
VCC에 저장소 추가	VCCにリポジトリを追加	Add repository to VCC
VPM 업데이트가 완료되지 않았습니다. 백업과 오류를 확인하세요.	VPMの更新が完了しませんでした。バックアップとエラーを確認してください。	VPM update did not complete. Check the backup and error.
{0} 절약	{0}を節約	Saved {0}
{0}개 상품	商品{0}件	{0} items
공유 파일 사용량	共有ファイルの使用量	Shared storage usage
구매 목록 · 상품 썸네일 · 다운로드 파일 · 압축 엔진	購入一覧・商品サムネイル・ダウンロードファイル・展開エンジン	Purchases · Product thumbnails · Downloads · Archive engine
도구 업데이트 다운로드 중…	ツールの更新をダウンロード中…	Downloading tool update…
도구 업데이트 실패	ツールの更新に失敗	Tool update failed
도구 업데이트 완료	ツールの更新完了	Tool update complete
도구 업데이트 적용 중…	ツールの更新を適用中…	Applying tool update…
도구 업데이트 하루 한 번 확인	ツールの更新を毎日確認	Check tool updates daily
도구 업데이트 확인 중…	ツールの更新を確認中…	Checking tool updates…
배포된 업데이트 목록이 없습니다. 저장소 게시 후 다시 확인하세요.	公開された更新一覧がありません。リポジトリの公開後に確認してください。	No published update listing. Check again after the repository is published.
분류 · 폴더 연결 · 설치 버전 · 사용자 지정 썸네일	分類・フォルダーリンク・インストールバージョン・カスタムサムネイル	Categories · Folder links · Installed versions · Custom thumbnails
사용 가능한 버전	利用可能なバージョン	Available version
새로고침	再読み込み	Refresh
설치 방식	インストール方法	Installation method
설치된 도구 버전	インストール済みツールのバージョン	Installed tool version
업데이트 목록이 너무 큽니다.	更新一覧が大きすぎます。	Update listing is too large.
업데이트 저장소	更新リポジトリ	Update repository
업데이트 파일의 체크섬이 일치하지 않습니다.	更新ファイルのチェックサムが一致しません。	The update file checksum does not match.
업데이트 패키지의 경로 또는 크기가 유효하지 않습니다.	更新パッケージのパスまたはサイズが無効です。	Invalid update package path or size.
업데이트 패키지의 정보가 일치하지 않습니다.	更新パッケージの情報が一致しません。	Update package metadata does not match.
업데이트 확인	更新を確認	Check for updates
업데이트 확인 실패	更新の確認に失敗	Update check failed
이 저장소에 Booth Library 패키지가 없습니다.	このリポジトリにBooth Libraryパッケージがありません。	This repository has no Booth Library package.
이 프로젝트의 기록	このプロジェクトの記録	This project's records
이름순	名前順	Name
저장 공간	ストレージ	Storage
제작자순	制作者順	Creator
중복 썸네일 정리	重複サムネイルを整理	Remove duplicate thumbnails
최근 구매순	購入が新しい順	Recently purchased
최근 등록순	登録が新しい順	Recently registered
컴퓨터에서 공유	このコンピューターで共有	Shared on this computer
폴더 열기	フォルダーを開く	Open folder
호환되는 안정 버전을 찾지 못했습니다.	互換性のある安定版が見つかりません。	No compatible stable release found.
새 도구 버전이 있습니다.	ツールの新しいバージョンがあります。	A new tool version is available.
최신 버전입니다.	最新バージョンです。	You are up to date.
지금 업데이트	今すぐ更新	Update now
VCC 패키지로 전환	VCCパッケージに移行	Convert to VCC package
카드 보기	カード表示	Cards
아이콘 보기	アイコン表示	Icons
목록 보기	リスト表示	List
설정	設定	Settings
구매 날짜가 없는 상품은 BOOTH 구매 목록 순서를 따릅니다.	購入日時のない商品はBOOTH購入一覧の順序で表示します。	Items without purchase dates follow the BOOTH purchase list order.
다른 Unity 프로젝트에서 이 브라우저를 사용 중입니다. 작업이 끝난 뒤 다시 시도하세요.	別のUnityプロジェクトがこのブラウザーを使用中です。完了後に再試行してください。	Another Unity project is using this browser. Try again when it finishes.
다른 Unity 프로젝트에서 구매 목록을 동기화 중입니다.	別のUnityプロジェクトが購入一覧を同期中です。	Another Unity project is syncing purchases.
백그라운드 다운로드 준비 중…	バックグラウンドダウンロードを準備中…	Preparing background download…
다운로드하려면 브라우저에서 다시 로그인해 주세요.	ダウンロードするにはブラウザーで再度ログインしてください。	Sign in again in the browser to download.
구매 목록의 로그인 상태를 확인하는 시간이 초과되었습니다.	購入一覧のログイン確認がタイムアウトしました。	Timed out checking the purchase library sign-in state.
";
    }
}
