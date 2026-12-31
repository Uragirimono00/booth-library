# Booth Library

[English](README.md) · [한국어](README.ko.md) · **日本語**

<p align="center"><img src="docs/images/thumbnail-1.png" width="49%" alt="Booth Library"> <img src="docs/images/thumbnail-2.png" width="49%" alt="Booth Library"></p>

BOOTHで購入した商品をサムネイルと制作者名で探し、Unityプロジェクト内のフォルダー・導入バージョン・更新を管理するエディターツールです。

## インストール

### [➕ VCCに追加](https://uragirimono00.github.io/booth-library/add-vcc.html)

**[Unityパッケージをダウンロード](https://github.com/Uragirimono00/booth-library/releases/latest/download/BoothLibrary.unitypackage)** · **[VPM ZIPをダウンロード](https://github.com/Uragirimono00/booth-library/releases/latest/download/BoothLibrary-vpm.zip)** · **[すべてのリリース](https://github.com/Uragirimono00/booth-library/releases)**

[使い方ガイド](package/README.ja.md)

## 画面

![衣装カテゴリを選んだBooth Libraryのカード表示](docs/images/clothing-ja.png)

日本語UI · 衣装カテゴリ · カード表示。表示されている商品は使用例で、商品のアセットは配布ファイルに含まれません。

![ダウンロード・インポートの詳細画面](docs/images/download-import-ja.png)

ダウンロード・インポート · 販売ファイルを取得し、アバター別のパッケージを選んでインポートします。

![Projectウィンドウのフォルダーサムネイル](docs/images/project-window-ja.png)

Projectウィンドウ · リンクしたフォルダーが商品のサムネイルで表示されます。衣装・ヘアのショップフォルダーを複数選んだ画面です。

### VCCでインストール（おすすめ）

1. 上の **VCCに追加** を押し、ブラウザーからVCCを開くことを許可します。
2. VCCでリポジトリの追加を確認します。
3. 使うプロジェクトの **Manage Project** で **Booth Library** を追加します。
4. Unityの **Tools → Booth Library** から開きます。

ボタンでVCCが開かない場合は、VCCの **Settings → Packages → Add Repository** に次のアドレスを入力してください。

```text
https://github.com/Uragirimono00/booth-library/releases/latest/download/index.json
```

### Unityパッケージでインストール

1. **Unityパッケージをダウンロード** から `.unitypackage` を取得します。
2. VCCで作成したVRChatプロジェクトをUnity 2022.3で開きます。
3. **Assets → Import Package → Custom Package…** でファイルを選び、インポートします。
4. **Tools → Booth Library** から開きます。

VCCとUnityパッケージのどちらか一方を選んでください。VCCで導入したプロジェクトは、VCCまたはツールの更新画面から更新します。Unityパッケージ版は後からVCCパッケージへ切り替えられます。

### ZIPをローカル登録

VPM ZIPを展開し、`package.json` のあるフォルダーをVCCの **User Packages** に登録します。

## 主な機能

- 購入・ギフト一覧から商品リンク、サムネイル、制作者・ショップ、販売ファイルの情報を取得します。ログインは選んだブラウザーでご自身で行います。
- アバター・衣装・ギミックなどの分類と、プロジェクトフォルダーへの自動リンクに対応します。
- カード・アイコン・リスト表示、購入が新しい順・登録が新しい順・名前順・制作者順の並べ替えに対応します。
- 既存フォルダーからバージョンの根拠を探し、導入バージョンを登録します。販売ファイルの変更と旧バージョンを表示し、更新するかどうかは利用者が選びます。
- ZIP・RAR・7zの中からアバター用の `.unitypackage` を選んでインポートします。パスワード付きアーカイブには対応していません。
- ログインが有効な間は、購入一覧の取得とダウンロードをブラウザーを表示せずバックグラウンドで行います。ログインが必要なときだけウィンドウを開きます。
- 購入一覧の取得は2回目以降、新しく購入した商品だけを読み込むので数秒で終わります。
- 韓国語・日本語・英語に対応します。Toolsメニュー名は常に **Booth Library** です。

## 複数プロジェクトと保存領域

プロジェクトを分けていても、購入一覧・標準サムネイル・ダウンロード・展開キャッシュ・展開エンジンは同じコンピューターのユーザーアカウント内で共有します。同じファイルを再度ダウンロード・展開する重複を減らします。

分類、フォルダーリンク、カスタムサムネイル、導入バージョンはプロジェクト別に管理します。インポートしたAssetsと各プロジェクトのLibraryは別に容量を使います。

上部の **ストレージ** で共有場所を確認でき、共有画像と内容が完全に一致するプロジェクト側のサムネイルコピーだけを整理できます。

## 更新

上部のバージョンボタン、または設定の **Booth Library更新** から確認します。更新ファイルのSHA-256、パッケージIDとバージョンを検証してからVPMで適用し、既存のコードとマニフェストを先にバックアップします。バックグラウンド確認ではインストールしません。

プロジェクトの記録はプロジェクトの `BoothLibrary/`、購入・ログイン・ダウンロードのキャッシュはローカルアプリデータの `BoothLibrary/` に保存します。VCCへ切り替えても維持されます。配布ファイルに購入履歴・ログイン情報・アバターアセット・ユーザーのサムネイルは含まれません。

## 開発・ビルド

`package/`が配布元です。`python tools/build_release.py`でVPM ZIP、Unityパッケージ、`index.json`、チェックサムを`dist/`に生成します。次のリリースでは`package/package.json`のバージョンと変更履歴を更新し、Actionsの**Release VPM package**を実行します。既存バージョンは一覧に保持され、公開済みバージョンは上書きしません。

## ライセンス

オリジナルのソースはすべての権利を留保します。[LICENSE](package/LICENSE.md)をご覧ください。同梱の展開エンジンは[Editor/ArchiveTools](package/Editor/ArchiveTools)の別条件に従います。
