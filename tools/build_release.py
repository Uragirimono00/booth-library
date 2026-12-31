#!/usr/bin/env python3
"""Build a VPM package and repository listing without project or account data."""
import argparse, copy, gzip, hashlib, io, json, re, tarfile, urllib.error, urllib.request, uuid, zipfile
from pathlib import Path

def build_unitypackage(archive, output):
    """Create Unity's GUID-based tar format using only the curated VPM ZIP."""
    prefix = 'Assets/Uragirimono/BoothLibrary'
    with zipfile.ZipFile(archive) as source:
        contents = {name: source.read(name) for name in source.namelist()}
    manifest = json.loads(contents['package.json'])
    assets = {name for name in contents if not name.endswith('.meta')}
    directories = {''}
    for name in assets:
        parent = Path(name).parent
        while str(parent) != '.':
            directories.add(parent.as_posix())
            parent = parent.parent
    entries = []
    used = set()
    for name in sorted(directories | assets):
        folder = name in directories
        metadata = contents.get(name + '.meta')
        if not name:
            guid = manifest['legacyFolders']['Assets\\Uragirimono\\BoothLibrary']
            metadata = f'fileFormatVersion: 2\nguid: {guid}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n'.encode()
        if metadata is None:
            guid = uuid.uuid5(uuid.NAMESPACE_URL, prefix + '/' + name).hex
            metadata = f'fileFormatVersion: 2\nguid: {guid}\n'.encode()
        match = re.search(rb'^guid:\s*([a-fA-F0-9]{32})\s*$', metadata, re.M)
        if not match or match[1] in used:
            raise ValueError(f'Missing or duplicate Unity GUID: {name}')
        guid = match[1].decode()
        used.add(match[1])
        entries.append((guid, name, metadata, None if folder else contents[name]))
    target = Path(output) / f'BoothLibrary-{manifest["version"]}.unitypackage'
    with target.open('wb') as raw, gzip.GzipFile(filename='', fileobj=raw, mode='wb', mtime=0) as compressed, tarfile.open(fileobj=compressed, mode='w', format=tarfile.USTAR_FORMAT) as package:
        for guid, name, metadata, content in entries:
            folder = tarfile.TarInfo(guid)
            folder.type = tarfile.DIRTYPE
            folder.mode = 0o755
            package.addfile(folder)
            files = [('asset.meta', metadata), ('pathname', (prefix + ('/' + name if name else '')).encode())]
            if content is not None:
                files.append(('asset', content))
            for filename, data in files:
                info = tarfile.TarInfo(guid + '/' + filename)
                info.size = len(data)
                info.mode = 0o644
                package.addfile(info, io.BytesIO(data))
    return target

def build(source, output, repository, previous=None):
    source, output = Path(source).resolve(), Path(output).resolve()
    manifest = json.loads((source / 'package.json').read_text(encoding='utf-8-sig'))
    package_id, version = manifest['name'], manifest['version']
    if not re.fullmatch(r'[a-z0-9][a-z0-9.-]+', package_id) or not re.fullmatch(r'\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?', version):
        raise ValueError('Invalid package id or semantic version')
    if not re.fullmatch(r'[A-Za-z0-9-]+/[A-Za-z0-9_.-]+', repository):
        raise ValueError('Repository must be owner/name')
    output.mkdir(parents=True, exist_ok=True)
    name = f'{package_id}-{version}.zip'
    feed = f'https://github.com/{repository}/releases/latest/download/index.json'
    manifest['url'] = f'https://github.com/{repository}/releases/download/v{version}/{name}'
    manifest['repo'] = feed
    manifest['changelogUrl'] = f'https://github.com/{repository}/blob/main/package/CHANGELOG.md'
    archive = output / name
    with zipfile.ZipFile(archive, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for path in sorted(source.rglob('*')):
            if not path.is_file():
                continue
            relative = path.relative_to(source)
            if path.is_symlink() or any(p.endswith('~') or p.startswith('.') for p in relative.parts):
                continue
            if relative.as_posix() == 'package.json':
                data = (json.dumps(manifest, ensure_ascii=False, indent=2) + '\n').encode()
            else:
                if path.suffix not in {'.cs', '.meta', '.asmdef', '.json', '.bytes', '.md', '.txt'}:
                    raise ValueError(f'Unexpected distributable file: {relative}')
                data = path.read_bytes()
            info = zipfile.ZipInfo(relative.as_posix(), date_time=(2026, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o100644 << 16
            z.writestr(info, data)
    index = copy.deepcopy(previous) if previous else {'name': 'Booth Library', 'id': package_id + '.listing', 'author': manifest['author']['name'], 'packages': {}}
    index['url'] = feed
    entry = copy.deepcopy(manifest)
    entry['zipSHA256'] = hashlib.sha256(archive.read_bytes()).hexdigest()
    versions = index.setdefault('packages', {}).setdefault(package_id, {}).setdefault('versions', {})
    if version in versions and versions[version].get('zipSHA256') != entry['zipSHA256']:
        raise ValueError('Published version is immutable; increase package.json version')
    versions[version] = entry
    (output / 'index.json').write_text(json.dumps(index, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    unitypackage = build_unitypackage(archive, output)
    unity_alias = output / 'BoothLibrary.unitypackage'
    zip_alias = output / 'BoothLibrary-vpm.zip'
    unity_alias.write_bytes(unitypackage.read_bytes())
    zip_alias.write_bytes(archive.read_bytes())
    (output / 'SHA256SUMS.txt').write_text(''.join(f'{hashlib.sha256(path.read_bytes()).hexdigest()}  {path.name}\n' for path in (archive, unitypackage, unity_alias, zip_alias)), encoding='utf-8')
    print(f'{name}\nSHA256 {entry["zipSHA256"]}\nRepository {feed}')
    return archive, index

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--source', default=str(Path(__file__).resolve().parents[1] / 'package'))
    parser.add_argument('--output', default=str(Path(__file__).resolve().parents[1] / 'dist'))
    parser.add_argument('--repository', default='Uragirimono00/booth-library')
    parser.add_argument('--previous')
    parser.add_argument('--previous-url')
    args = parser.parse_args()
    previous = None
    if args.previous:
        previous = json.loads(Path(args.previous).read_text(encoding='utf-8-sig'))
    elif args.previous_url:
        try:
            with urllib.request.urlopen(args.previous_url, timeout=30) as response:
                previous = json.load(response)
        except urllib.error.HTTPError as error:
            if error.code != 404:
                raise
    build(args.source, args.output, args.repository, previous)
if __name__ == '__main__':
    main()
