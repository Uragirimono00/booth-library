# Booth Library

**English** · [한국어](README.ko.md) · [日本語](README.ja.md)

<p align="center"><img src="docs/images/thumbnail-1.png" width="49%" alt="Booth Library"> <img src="docs/images/thumbnail-2.png" width="49%" alt="Booth Library"></p>

A Unity editor tool that lets you find your BOOTH purchases by thumbnail and creator name, and keeps track of their folders, installed versions and updates in your project.

## Quick install

### [➕ Add to VCC](https://uragirimono00.github.io/booth-library/add-vcc.html)

**[Download Unity package](https://github.com/Uragirimono00/booth-library/releases/latest/download/BoothLibrary.unitypackage)** · **[Download VPM ZIP](https://github.com/Uragirimono00/booth-library/releases/latest/download/BoothLibrary-vpm.zip)** · **[All releases](https://github.com/Uragirimono00/booth-library/releases)**

[User guide](package/README.en.md)

## Screenshots

![Booth Library card view with the clothing category selected, Japanese UI](docs/images/clothing-ja.png)

Japanese UI · clothing category · card view. The products shown are examples; no product assets are included in the download.

![Download and import details](docs/images/download-import-ja.png)

Download and import · fetch the sales files and pick the package for your avatar.

![Folder thumbnails in the Project window](docs/images/project-window-ja.png)

Project window · linked folders show the product thumbnail. Several clothing and hair shop folders are selected here.

### Install with VCC (recommended)

1. Click **Add to VCC** above and allow the browser to open VCC.
2. Confirm adding the repository in VCC.
3. Open **Manage Project** for your project and add **Booth Library**.
4. In Unity, open it from **Tools → Booth Library**.

If the button does not open VCC, paste this address into **Settings → Packages → Add Repository**.

```text
https://github.com/Uragirimono00/booth-library/releases/latest/download/index.json
```

### Install as a Unity package

1. Get the `.unitypackage` file from **Download Unity package**.
2. Open a VRChat project created with VCC in Unity 2022.3.
3. Choose the file in **Assets → Import Package → Custom Package…** and import it.
4. Open it from **Tools → Booth Library**.

Use either the VCC install or the Unity package install, not both. A project installed through VCC is updated from VCC or from the update screen of the tool. A Unity package install can be switched to the VCC package later.

### Register the ZIP locally

Extract the VPM ZIP and add the folder that contains `package.json` to **User Packages** in VCC.

## Features

- Reads product links, thumbnails, creators and shops, and sales file details from your purchase and gift lists. You sign in yourself, in the browser you choose.
- Sorts items into categories such as avatars, clothing and gimmicks, and links them to project folders automatically.
- Card, icon and list views, sorted by latest purchase, latest registration, name or creator.
- Finds version evidence in existing folders and records the installed version. Changed sales files and outdated versions are flagged; whether to update is up to you.
- Picks the `.unitypackage` for your avatar out of ZIP, RAR and 7z archives and imports it. Password-protected archives are not supported.
- While you stay signed in, purchase sync and downloads run in the background without a browser window. A window opens only when you need to sign in.
- After the first run, purchase sync reads only newly bought items, so it finishes in a few seconds.
- Korean, Japanese and English. The Tools menu entry is always **Booth Library**.

## Multiple projects and storage

Projects on the same computer and user account share the purchase list, default product thumbnails, downloads, extraction cache and archive engine, so the same file is not downloaded or extracted twice.

Categories, folder links, custom thumbnails and installed versions are kept per project. Imported Assets and each project's Library take their own space.

**Storage** at the top shows the shared location and can clean up project thumbnail copies that are identical to the shared image.

## Updates

Check from the version button at the top or **Booth Library update** in the settings. The update file's SHA-256, package ID and version are verified before it is applied through VPM, and the existing code and package manifest are backed up first. The background check never installs anything.

Project records are stored in `BoothLibrary/` in the project; purchases, sign-in and download cache are stored in `BoothLibrary/` in your local app data. They are kept when you switch to the VCC package. The download contains no purchase history, sign-in data, avatar assets or user thumbnails.

## Development

`package/` is the source of the distribution. `python tools/build_release.py` builds the VPM ZIP, Unity package, `index.json` and checksums into `dist/`. For the next release, bump the version and changelog in `package/package.json` and run the **Release VPM package** action. Existing versions stay in the listing, and published versions are never overwritten.

## License

Original source: all rights reserved; see [LICENSE](package/LICENSE.md). The bundled archive engine retains the separate terms in [Editor/ArchiveTools](package/Editor/ArchiveTools).
