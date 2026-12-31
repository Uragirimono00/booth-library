# Booth Library

Unity 2022.3 editor tool. Open `Tools > Booth Library`.

Fetch purchases opens the selected browser for you to sign in. The tool reads purchased items and gifts, including thumbnails, links, and file names. All purchases appear in the library; confident matches are linked to project folders. Review other candidates under Unlinked folders.

Choose 한국어, 日本語, or English under the settings gear's Language menu. Product titles and custom category names are preserved. Folder thumbnails use a small corner badge; parent folders show the first linked item's thumbnail and a count.

## Imports and updates

Imported means a linked project folder exists. Not linked means no folder or import record is linked; it does not prove the item was never imported.

Future successful imports record package name, version, and time when the product can be identified. Avatar variants are tracked separately. Existing folders are scanned for version evidence; registration requires your confirmation. Use Version & updates to record a known installed version and package name.

Fetching purchases compares file names, download IDs, and explicitly supplied modification timestamps against the previous snapshot. The first snapshot is a baseline. Later differences show Seller files changed. A higher version of the same package family shows New version; other avatar variants and PSD versions are not mixed.

Automatic checks run once daily while the library is open in Unity and can be disabled in settings. Fetch all purchases again in the gear menu checks immediately. After the first run, Fetch purchases reads only newly bought items. No checks run while Unity is closed. Content replaced under the same file name and ID may not be detectable.

Project registration and import records are stored under the project's `BoothLibrary/`. Purchases and the dedicated browser profile live in local application data under `BoothLibrary/`. Registration is backed up under the project's `BoothLibrary/backups/` before automatic linking.

Add Booth Library through VCC in each project. For local distribution, register the complete package folder containing package.json under VCC User Packages. Edge and Chrome on Windows have been verified; installed Chromium alternatives can also be selected.

## Register an existing installation

Find existing folder versions reads package manifests, VERSION files, README/changelog headings, version constants, and versioned product asset names. Review the evidence under Register version…; conflicting values and dependency versions are not automatically registered. Choosing "File I use" never changes the installed-version input. Registered older versions are marked Outdated. You choose whether to view update files or import a package. Scanning and purchase synchronization do not upgrade product files. The Tools menu is always named Booth Library.

## Download and import seller files

Choose Download & import in the item details or context menu, then select an owned file. Downloads use the selected browser's dedicated sign-in; the tool does not copy passwords or cookies. Pick an avatar-specific `.unitypackage` inside ZIP, RAR or 7z archives. Mixed nested archives can be opened up to three levels deep. Review Unity's native import confirmation before proceeding.

Downloads are cached in local app data under `BoothLibrary/Downloads/` for reuse. Downloading or canceling does not change the installed version. A completed import records the seller filename, selected package, version and file revision at download time. Unversioned filenames do not produce guessed versions. Archives without packages can be viewed in the download folder. Password-protected archives are not supported. The detail header keeps the thumbnail, creator/shop and product link visible while scrolling. Missing details are fetched again from the product page; unavailable information, such as deleted or private products, is shown as unavailable.

A Windows x64 archive engine is bundled in `Editor/ArchiveTools`; no additional installation is needed for RAR or 7z. Include this folder when distributing the tool. Other operating systems use `7zz` or `7z` from PATH. The engine is 7-Zip 26.01, licensed under LGPL with the unRAR restriction and other terms in `Editor/ArchiveTools/License.txt` and `NOTICE.txt`. Source: https://www.7-zip.org/

## Views, sorting and multiple projects

Use the top-right icons to switch between Cards, Icons and List. Sort by recent purchases, recent registration, name or creator. Purchase order follows the BOOTH library order; missing purchase dates are not guessed. Registration order uses the time an item was added to this project catalog.

Purchases, default thumbnails, downloads and the extracted archive engine are shared on this computer. Open libraries reload the purchase catalog when another Unity project changes it. Cached downloads with the same file id and revision are reused. Folder links, categories, custom thumbnails and installed versions remain project-specific. The Storage window removes only local thumbnails whose bytes exactly match the shared product image. Imported Assets and Library still use separate space per Unity project.

## Tool updates and VCC

Click the version button or Booth Library updates in Settings. Updates validate the ZIP SHA-256 and package id/version, then apply through VPM. Previous source and manifests are backed up to the project's `BoothLibrary/backups/` first. Background checks do not install updates. Tool updates are separate from seller-file updates.

Package id: `io.github.uragirimono00.booth-library`. VCC migration preserves catalog records and shared purchases, login and downloads. Remote updates become available once the release repository is published.

Extracted packages are reused from the shared cache. Browser-profile operations and purchase synchronization are protected against concurrent use by multiple projects.

## Background sync and downloads

Purchase sync and downloads use a headless browser while the saved sign-in is valid. A visible browser opens only when interactive sign-in is required. Completion quietly updates the matching detail window if it is still open; closed windows stay closed and focus is preserved. Package selection and Unity import confirmation remain manual.
