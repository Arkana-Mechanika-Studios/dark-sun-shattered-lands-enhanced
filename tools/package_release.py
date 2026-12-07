#!/usr/bin/env python3
"""Builds the player's release packages: DarkSunShatteredLandsEnhanced-<version>-win-x64.zip and -linux-x64.tar.gz, each with a .sha256.

    python tools/package_release.py [--rid win-x64] [--rid linux-x64] [--linux-sdl PATH] [--out FOLDER] [--require-game]

For each runtime it publishes the program as one self-contained, compressed file (the publish profile
src/DarkSun.Host.Sdl/Properties/PublishProfiles/<rid>.pubxml, which also puts the launcher and the SDL 3 library beside it), adds the licence, the
third-party notices, the release notes and the player documents, checks the folder, and packs it. Output goes to build/release-work (pruned).

The package must hold nothing of the game. The check refuses to pack when any file
  - has a kind the package does not use (anything but the program, .NET and SDL libraries, runtime configuration and the text documents:
    never .GFF, .SAV, .OVL, .EXE of the game ...), or a name or content identical to a file of the player's game folder,
  - or (with a game folder known: DSUN_GAME, or the "game" key of dsun.local.json; --require-game makes it mandatory) carries a text of the
    game's files: the program's own libraries (read from inside the single-file program) and the documents are searched, as ASCII and as the UTF-16 of .NET strings, for the printable runs
    of the game's files (the runtime's own libraries are not searched: they are Microsoft's).
Each package also carries the MT-32 emulation as separate, replaceable libraries (Mt32emu.dll and libmt32emu.dll or libmt32emu.so, LGPL) and the
empty MT32_ROMS folder with its README.txt; it refuses to pack without them, and refuses any ROM file (the player's MT-32 ROMs are never packed).
The Linux package built on a machine without the SDL 3 runtime library (libSDL3.so.0) is packed without it and says so: the player's system then
needs its own SDL 3 (libsdl3-0 where the distribution has it); the CI job on Linux builds SDL 3 from its source release, and the package carries it.
With the game folder known, each package for this machine's own system is then played as on a player's machine (smoke_package.py: the folder known only from
the settings file, character creation opened, the game's text read); a package that fails is deleted. --no-smoke skips it.
"""
import argparse
import gzip
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tarfile
import zipfile
import zlib
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import smoke_package  # noqa: E402

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / 'build' / 'release-work'
NAME = 'DarkSunShatteredLandsEnhanced'
RIDS = ('win-x64', 'linux-x64')
PROJECT = 'src/DarkSun.Host.Sdl'

# What a package may hold, by file name: the program, its launcher (and the launcher's .exe.config), SDL, the documents. Everything else is refused.
ALLOWED_SUFFIXES = {'.exe', '.config', '.dll', '.so', '.json', '.md', '.txt', ''}
# Never in a package, whatever the suffix rule says (the game's own kinds of file and the player's saved games).
GAME_SUFFIXES = {'.gff', '.sav', '.ovl', '.com', '.dat', '.cfg', '.drv', '.bin', '.img', '.raw', '.voc', '.xmi', '.mid', '.wav', '.pcx', '.lbm'}
GAME_NAMES = {'dsun.exe', 'dsun.ovl', 'sound.cfg', 'charsave.gff', 'resource.gff', 'gpldata.gff'}
# Libraries that are not ours: not searched for the game's text
FOREIGN = re.compile(r'^(system|microsoft|windows)[.\w]*\.dll$|^(mscorlib|netstandard|windowsbase|clrjit|coreclr|clrgc|clretwrc|mscordaccore|mscordbi|mscordaccore_amd64\w*|'
                     r'hostfxr|hostpolicy|createdump|sdl3|api-ms-win-[\w-]+|ucrtbase|vcruntime\d*|msvcp\d*|concrt\d*|d3dcompiler_47|'
                     r'libsdl3[\w.-]*|libmt32emu|mt32emu|libcoreclr|libclrjit|libclrgc|libhostfxr|libhostpolicy|libsystem[\w.-]*|libmscordaccore|libmscordbi|libcoreclrtraceptprovider)(\.dll|\.so)?$', re.I)
GAME_RUN = re.compile(rb'[ -~]{10,}')
# The only texts of the game's files that may appear in a package, each with its reason
GAME_TEXT_ALLOWED = {
    'Creative Voice File': 'the signature of the public voice-file format, which the sound reader checks',
    'Dark Sun: Shattered Lands': "the product's name, as the documents and the launcher name the game",
}
# Text every Windows program carries (the DOS stub of the executable format, the application manifest): not the game's
COMMON_PREFIXES = ('!This program cannot be run in DOS mode', '<assembly xmlns=', '<?xml version=')


class Refused(SystemExit):
    """The package would hold game files or game text."""


# The MT-32 parts every package carries beside the program, by runtime: the emulation (LGPL, kept as separate files) and the ROM folder's README
MT32_PARTS = {
    'win-x64': ('Mt32emu.dll', 'libmt32emu.dll', 'MT32_ROMS/README.txt'),
    'linux-x64': ('Mt32emu.dll', 'libmt32emu.so', 'MT32_ROMS/README.txt'),
}
ROM_README = 'MT32_ROMS/README.txt'


def missing_parts(files, rid):
    """The MT-32 parts RID's package needs that FILES ({relative path: bytes}) lacks."""
    return [part for part in MT32_PARTS.get(rid, ()) if part not in files]


def version(root=ROOT):
    text = (root / 'Directory.Build.props').read_text(encoding='utf-8')
    m = re.search(r'<Version>([^<]+)</Version>', text)
    if not m:
        raise SystemExit('no <Version> in Directory.Build.props')
    return m.group(1).strip()


def game_folder(root=ROOT):
    """The player's game folder (DSUN_GAME, else the "game" key of dsun.local.json of the checkout or the main folder), or None."""
    folder = os.environ.get('DSUN_GAME')
    if not folder:
        places = [root]
        for place in places:
            try:
                folder = json.loads((place / 'dsun.local.json').read_text(encoding='utf-8')).get('game')
            except (OSError, ValueError):
                folder = None
            if folder:
                break
    return folder if folder and os.path.isdir(folder) else None


def game_runs(folder):
    """The text runs of the game's files: in DSUN.EXE the printable runs of 10 characters with a space and 8 letters, in the other files of 10 with 2 spaces and 12 letters."""
    runs = set()
    for entry in sorted(os.listdir(folder)):
        path = os.path.join(folder, entry)
        if not os.path.isfile(path) or os.path.getsize(path) > 64 * 1024 * 1024:
            continue
        executable = entry.upper() == 'DSUN.EXE'
        with open(path, 'rb') as f:
            data = f.read()
        for m in GAME_RUN.finditer(data):
            run = m.group(0).decode('ascii')
            letters = sum(c.isalpha() for c in run)
            if run in GAME_TEXT_ALLOWED or run.startswith(COMMON_PREFIXES):
                continue
            if (run.count(' ') >= 1 and letters >= 8) if executable else (run.count(' ') >= 2 and letters >= 12):
                runs.add(run)
    return sorted(runs, key=len, reverse=True)


def game_digests(folder):
    out = {}
    for entry in os.listdir(folder):
        path = os.path.join(folder, entry)
        if os.path.isfile(path):
            with open(path, 'rb') as f:
                out[hashlib.sha256(f.read()).hexdigest()] = entry
    return out


# The marker .NET writes into a single-file program, just after the offset of the bundle's table of files
BUNDLE_SIGNATURE = bytes.fromhex('8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae')


def _bundle_string(data, pos):
    """A .NET binary-writer string at POS (7-bit encoded length, UTF-8): (text, next position)."""
    length, shift = 0, 0
    while True:
        byte = data[pos]
        pos += 1
        length |= (byte & 0x7F) << shift
        shift += 7
        if byte < 0x80:
            break
    return data[pos:pos + length].decode('utf-8'), pos + length


def bundle_files(data):
    """The files inside a .NET single-file program, {name: bytes}, or None when DATA is not one (the program and its libraries are
    checked one by one, as in a folder publish: the runtime's own libraries are not ours, ours are searched for the game's text)."""
    at = data.find(BUNDLE_SIGNATURE)
    if at < 8:
        return None
    pos = int.from_bytes(data[at - 8:at], 'little')
    if not 0 < pos < len(data):
        return None
    major, count = int.from_bytes(data[pos:pos + 4], 'little'), int.from_bytes(data[pos + 8:pos + 12], 'little')
    _, pos = _bundle_string(data, pos + 12)
    if major >= 2:
        pos += 8 * 5
    files = {}
    for _ in range(count):
        offset, size = int.from_bytes(data[pos:pos + 8], 'little'), int.from_bytes(data[pos + 8:pos + 16], 'little')
        pos += 16
        compressed = 0
        if major >= 6:
            compressed = int.from_bytes(data[pos:pos + 8], 'little')
            pos += 8
        name, pos = _bundle_string(data, pos + 1)
        body = data[offset:offset + (compressed or size)]
        files[name] = zlib.decompress(body, -15) if compressed else body
    return files


def check_files(files, game=None):
    """Findings (a list of strings) for FILES, {relative path: bytes}: files of a kind a package does not hold, files of the game, game text.
    A single-file program is checked by the files inside it (reported as PROGRAM!/NAME).

    GAME is the player's game folder or None (then only the kind check runs)."""
    expanded = {}
    for path, data in files.items():
        inner = bundle_files(data)
        if inner is None:
            expanded[path] = data
        else:
            expanded.update({f'{path}!/{name}': body for name, body in inner.items()})
    files = expanded
    findings = []
    digests = game_digests(game) if game else {}
    runs = game_runs(game) if game else None
    for path, data in sorted(files.items()):
        name = path.rsplit('/', 1)[-1]
        suffix = os.path.splitext(name)[1].lower()
        if suffix == '.rom' or (path.startswith('MT32_ROMS/') and path != ROM_README):
            findings.append(f"{path}: a ROM, or a file in the ROM folder (the player's own MT-32 ROMs are never packed)")
        elif suffix in GAME_SUFFIXES or name.lower() in GAME_NAMES:
            findings.append(f'{path}: a kind of file of the game or of a saved game')
        elif suffix not in ALLOWED_SUFFIXES and not re.search(r'\.so\.\d', name):
            findings.append(f'{path}: not a kind of file a package holds')
        digest = hashlib.sha256(data).hexdigest()
        if digest in digests:
            findings.append(f'{path}: identical to the game file {digests[digest]}')
        if runs and not FOREIGN.match(name):
            for label, haystack in (('ascii', data), ('utf-16', _utf16_runs(data))):
                for run in runs:
                    if run.encode('ascii') in haystack:
                        findings.append(f'{path}: holds the game text {run[:60]!r} ({label})')
                        break
    return findings


def _utf16_runs(data):
    """The .NET string heap holds UTF-16: its printable runs as one ASCII byte string, runs separated by a NUL."""
    out = []
    for m in re.finditer(rb'(?:[ -~]\x00){10,}', data):
        out.append(m.group(0)[::2])
    return b'\x00'.join(out)


def refuse_unless_clean(files, game=None, require_game=False):
    if game is None:
        if require_game:
            raise Refused('--require-game: no game folder (DSUN_GAME, or the "game" key of dsun.local.json) for the game-text check')
        print('note: no game folder known: the game-text and identical-file checks were not run (the kind check was)', file=sys.stderr)
    findings = check_files(files, game)
    if findings:
        raise Refused('the package would hold game material, nothing is packed:\n  ' + '\n  '.join(findings[:40]))


def read_tree(folder):
    files = {}
    for path in sorted(Path(folder).rglob('*')):
        if path.is_file():
            files[path.relative_to(folder).as_posix()] = path.read_bytes()
    return files


def document_sources(root, ver):
    """{path inside the package: file}: the licence, notices, release notes and player documents, from the checkout of the repository."""
    wanted = {
        'LICENSE': ('LICENSE', 'LICENSE'),
        'THIRD_PARTY_NOTICES.md': ('THIRD_PARTY_NOTICES.md', 'THIRD_PARTY_NOTICES.md'),
        'RELEASE_NOTES.md': (f'releases/{ver}/release-notes.md', 'release-notes.md'),
        'docs/SETTINGS.md': ('docs/SETTINGS.md', 'docs/SETTINGS.md'),
        'docs/REPORTING.md': ('docs/REPORTING.md', 'docs/REPORTING.md'),
    }
    out = {}
    for target, (tracked, template) in wanted.items():
        for candidate in (root / tracked,):
            if candidate.is_file():
                out[target] = candidate
                break
        else:
            raise SystemExit(f'missing for the package: {tracked}')
    return out


def publish(rid, linux_sdl, root=ROOT):
    """Publishes the program for RID; returns the folder."""
    folder = root / 'build' / 'release-work' / 'publish' / rid
    if folder.exists():
        shutil.rmtree(folder)
    cmd = ['dotnet', 'publish', PROJECT, f'-p:PublishProfile={rid}', '-nologo', '-v', 'q', '-m:2']
    if rid.startswith('linux') and linux_sdl:
        cmd.append(f'-p:LinuxSdlLibrary={linux_sdl}')
    subprocess.run(cmd, cwd=root, check=True)
    return folder


def find_linux_sdl(given):
    if given:
        if not Path(given).is_file():
            raise SystemExit(f'--linux-sdl: no such file: {given}')
        return str(Path(given).resolve())
    if sys.platform.startswith('linux'):
        for base in ('/usr/local/lib', '/usr/lib/x86_64-linux-gnu', '/usr/lib64', '/usr/lib'):
            candidate = Path(base) / 'libSDL3.so.0'
            if candidate.is_file():
                return str(candidate.resolve())
    return None


def pack_zip(files, top, target):
    with zipfile.ZipFile(target, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for path, data in sorted(files.items()):
            info = zipfile.ZipInfo(f'{top}/{path}', (2000, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            z.writestr(info, data)


def _executable(path):
    name = path.rsplit('/', 1)[-1]
    return '/' not in path and (name in ('DarkSun', 'DarkSun-Launcher', 'install-desktop-entries') or name.endswith('.so') or '.so.' in name)


def pack_tar(files, top, target):
    """A .tar.gz with the program and the native libraries executable (a zip made on Windows would lose that)."""
    raw = io.BytesIO()
    with tarfile.open(fileobj=raw, mode='w', format=tarfile.GNU_FORMAT) as t:
        for path, data in sorted(files.items()):
            info = tarfile.TarInfo(f'{top}/{path}')
            info.size = len(data)
            info.mtime = 946684800
            info.mode = 0o755 if _executable(path) else 0o644
            info.uname = info.gname = ''
            t.addfile(info, io.BytesIO(data))
    with open(target, 'wb') as out, gzip.GzipFile(filename='', mode='wb', fileobj=out, compresslevel=9, mtime=0) as g:
        g.write(raw.getvalue())


def write_sha256(target):
    digest = hashlib.sha256(Path(target).read_bytes()).hexdigest()
    sidecar = Path(str(target) + '.sha256')
    # LF only, on Windows too: sha256sum -c reads a carriage return as part of the file's name
    sidecar.write_bytes(f'{digest}  {Path(target).name}\n'.encode('utf-8'))
    return digest


def package(rid, ver, out, folder, documents, game=None, require_game=False):
    """Packs the published FOLDER of RID with the DOCUMENTS ({path: file}); returns the package path. Refuses (Refused) on game material."""
    files = read_tree(folder)
    for path, source in documents.items():
        files[path] = Path(source).read_bytes().replace(b'{{VERSION}}', ver.encode())
    refuse_unless_clean(files, game, require_game)
    if missing := missing_parts(files, rid):
        raise Refused(f'the {rid} package lacks the MT-32 parts ' + ', '.join(missing) + '; nothing is packed')
    # the program cannot start without SDL 3: a build from a checkout that does not find the project's copy (toolchain/sdl3) publishes without it
    if rid.startswith('win') and 'SDL3.dll' not in files:
        raise Refused(f'the {rid} package lacks SDL3.dll (the build did not find toolchain/sdl3 from this checkout); nothing is packed')
    top = f'{NAME}-{ver}-{rid}'
    out = Path(out)
    out.mkdir(parents=True, exist_ok=True)
    target = out / (top + ('.zip' if rid.startswith('win') else '.tar.gz'))
    (pack_zip if rid.startswith('win') else pack_tar)(files, top, target)
    write_sha256(target)
    return target


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--rid', action='append', choices=RIDS, help='runtime to build (default: both)')
    ap.add_argument('--linux-sdl', help='the libSDL3.so.0 to carry in the Linux package (default: the system\'s, on Linux)')
    ap.add_argument('--out', default=str(WORK), help='output folder (default build/release-work)')
    ap.add_argument('--require-game', action='store_true', help='fail when no game folder is known for the game-text check')
    ap.add_argument('--no-smoke', action='store_true', help="do not play the packages as on a player's machine")
    args = ap.parse_args(argv)
    ver = version()
    game = game_folder()
    documents = document_sources(ROOT, ver)
    for rid in args.rid or RIDS:
        sdl = find_linux_sdl(args.linux_sdl) if rid.startswith('linux') else None
        if rid.startswith('linux') and not sdl:
            print('WARNING: no libSDL3.so.0 here (not a Linux machine, or no SDL 3 installed): the Linux package is made without it and needs the '
                  "player's own SDL 3. Build it on Linux (CI does) or pass --linux-sdl PATH.", file=sys.stderr)
        folder = publish(rid, sdl)
        target = package(rid, ver, args.out, folder, documents, game, args.require_game)
        if game and not args.no_smoke and smoke_package.runs_here(target):
            try:
                print(f'{target.name}: plays as on a player\'s machine: {smoke_package.smoke(target, game)}')
            except smoke_package.SmokeFailed:
                target.unlink()
                Path(str(target) + '.sha256').unlink()
                raise
        print(f'{target} ({target.stat().st_size / 1e6:.1f} MB), sha256 {Path(str(target) + ".sha256").read_text().split()[0]}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
