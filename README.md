# Booth Library

<p align="center"><img src="docs/images/thumbnail-1.png" width="49%" alt="Booth Library"> <img src="docs/images/thumbnail-2.png" width="49%" alt="Booth Library"></p>

BOOTH에서 구매한 상품을 썸네일과 제작자 이름으로 찾고, Unity 프로젝트의 폴더·설치 버전·업데이트를 관리하는 에디터 도구입니다.

## 바로 설치

### [➕ VCC에 추가](https://uragirimono00.github.io/booth-library/add-vcc.html)

**[Unity 패키지 다운로드](https://github.com/Uragirimono00/booth-library/releases/latest/download/BoothLibrary.unitypackage)** · **[VPM ZIP 다운로드](https://github.com/Uragirimono00/booth-library/releases/latest/download/BoothLibrary-vpm.zip)** · **[전체 릴리스](https://github.com/Uragirimono00/booth-library/releases)**

[한국어 가이드](package/README.ko.md) · [日本語](package/README.ja.md) · [English](package/README.en.md)

## 화면 미리보기

![일본어 UI에서 옷 카테고리를 선택한 Booth Library 카드 화면](docs/images/clothing-ja.png)

일본어 UI · 옷 카테고리 · 카드 보기. 표시된 상품은 사용 예시이며 상품 에셋은 배포 파일에 포함되지 않습니다.

![다운로드·임포트 상세 화면](docs/images/download-import-ja.png)

다운로드·임포트 상세 · 판매 파일을 받아 아바타별 패키지를 골라 임포트합니다.

![프로젝트 창의 폴더 썸네일](docs/images/project-window-ja.png)

프로젝트 창 · 등록된 폴더가 상품 썸네일로 보입니다. 옷·헤어 상점 폴더 여러 개를 함께 선택한 화면입니다.

### VCC로 설치 — 권장

1. 위의 **VCC에 추가**를 누르고 브라우저의 VCC 열기를 허용합니다.
2. VCC에서 저장소 추가를 확인합니다.
3. 사용할 프로젝트의 **Manage Project**에서 **Booth Library**를 추가합니다.
4. Unity의 **Tools → Booth Library**에서 엽니다.

등록 버튼이 열리지 않으면 VCC의 **Settings → Packages → Add Repository**에 다음 주소를 넣어 주세요.

```text
https://github.com/Uragirimono00/booth-library/releases/latest/download/index.json
```

### Unity 패키지로 설치

1. **Unity 패키지 다운로드**에서 `.unitypackage` 파일을 받습니다.
2. VCC로 만든 VRChat 프로젝트를 Unity 2022.3에서 엽니다.
3. **Assets → Import Package → Custom Package…**에서 파일을 선택하고 임포트합니다.
4. **Tools → Booth Library**에서 엽니다.

VCC 설치와 Unity 패키지 설치 중 하나를 선택하세요. 이미 VCC로 설치한 프로젝트는 VCC 또는 도구의 업데이트 화면에서 업데이트합니다. Unity 패키지 버전은 나중에 VCC 패키지로 전환할 수 있습니다.

### ZIP으로 로컬 등록

VPM ZIP을 압축 해제한 뒤, VCC의 **User Packages**에 `package.json`이 있는 폴더를 등록합니다.

## 주요 기능

- 구매·선물 목록에서 상품 링크, 썸네일, 제작자·상점, 판매 파일 정보를 가져옵니다. 로그인은 선택한 브라우저에서 직접 합니다.
- 아바타·옷·기믹 등의 분류와 프로젝트 폴더 자동 연결을 지원합니다.
- 카드·아이콘·목록 보기, 최근 구매순·최근 등록순·이름순·제작자순 정렬을 지원합니다.
- 기존 폴더에서 버전 근거를 찾고 설치 버전을 등록합니다. 판매 파일 변경과 구버전을 표시하며 업데이트 여부는 사용자가 선택합니다.
- ZIP·RAR·7z 안에서 아바타용 `.unitypackage`를 선택해 임포트합니다. 암호 압축은 지원하지 않습니다.
- 로그인이 유지되어 있으면 구매 목록 불러오기와 다운로드를 브라우저 창 없이 백그라운드로 진행합니다. 로그인이 필요할 때만 창을 엽니다.
- 한국어·일본어·영어를 지원합니다. Tools 메뉴 이름은 항상 **Booth Library**입니다.

## 여러 프로젝트와 저장 공간

v2·v3처럼 프로젝트를 나눠도 구매 목록·기본 상품 썸네일·다운로드·추출 캐시·압축 엔진을 같은 컴퓨터의 사용자 계정에서 공유합니다. 같은 파일을 다시 받거나 추출하는 중복을 줄입니다.

분류, 폴더 연결, 사용자 지정 썸네일, 설치 버전은 프로젝트별로 관리합니다. 임포트된 Assets와 각 프로젝트의 Library는 별도 공간을 사용합니다.

상단 **저장 공간**에서 공유 위치를 확인하고, 공용 이미지와 내용이 완전히 같은 프로젝트 썸네일 복사본만 정리할 수 있습니다.

## 업데이트

상단 버전 버튼 또는 설정의 **Booth Library 업데이트**에서 확인합니다. 업데이트 파일의 SHA-256, 패키지 ID와 버전을 확인한 뒤 VPM으로 적용하고, 기존 코드와 패키지 목록을 먼저 백업합니다. 배경 확인은 자동으로 설치하지 않습니다.

프로젝트 기록은 프로젝트의 `BoothLibrary/`, 구매·로그인·다운로드 캐시는 사용자 로컬 앱 데이터의 `BoothLibrary/`에 저장합니다. VCC 전환 후에도 유지됩니다. 배포 파일에는 구매 내역·로그인·아바타 에셋·사용자 썸네일이 포함되지 않습니다.

## English / 日本語

**Add to VCC:** use the button above, confirm the repository, then add **Booth Library** under Manage Project. For direct Unity import, download the `.unitypackage` and import it into a Unity 2022.3 VRChat project created with VCC. Choose one installation method per project.

**VCCに追加:** 上のボタンからリポジトリを登録し、Manage Projectで **Booth Library** を追加します。直接インポートする場合は `.unitypackage` をダウンロードし、VCCで作成したUnity 2022.3のVRChatプロジェクトへインポートします。インストール方法はプロジェクトごとにどちらか一方を選んでください。

## 開発・ビルド / Development

`package/`が配布元です。`python tools/build_release.py`でVPM ZIP、Unityパッケージ、`index.json`、チェックサムを`dist/`に生成します。次のリリースでは`package/package.json`のバージョンと変更履歴を更新し、Actionsの**Release VPM package**を実行します。既存バージョンは一覧に保持され、公開済みバージョンは上書きしません。

## License

Original source: all rights reserved; see [LICENSE](package/LICENSE.md). The bundled archive engine retains the separate terms in [Editor/ArchiveTools](package/Editor/ArchiveTools).
