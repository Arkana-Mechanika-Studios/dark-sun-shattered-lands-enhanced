#!/usr/bin/env python3
"""Plays a built package as on a player's machine: the game folder known only from the settings file, character creation opened, the game's text read.

    python tools/smoke_package.py PACKAGE [--game FOLDER]

PACKAGE is a release archive (.zip, .tar.gz) or a published folder. Its program runs from a copy under build/tmp/smoke-package with
DSUN_PLAYER_MACHINE=1, which turns off the developer lookups of the game folder (DSUN_GAME and the project's dsun.local.json, found upward from the
program even in an unpacked package inside the project): 0.9.1's creation screen used them, worked in every run inside the project, and found no game
for players. Two hidden runs:
  - without a settings file the program must not find a game (else the developer lookups are still on and the second run proves nothing);
  - with settings.json beside the program naming the game folder, the title's Create, then a click on the first empty portrait, must open the
    creation screen with the game's text read from its DSUN.EXE.
package_release.py runs this on every package it builds for the machine's own system when the game folder is known. The game folder is only read.
"""
import argparse
import json
import os
import shutil
import subprocess
import sys
import tarfile
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / 'build' / 'tmp' / 'smoke-package'
# the title's Create opens the statistics screen with four empty portraits; this is a point inside the first one
FIRST_PORTRAIT = ('70', '55')
# the variables that would let the program find the game without the settings file, or not read the game's text
DEVELOPER_VARIABLES = ('DSUN_GAME', 'DSUN_SETTINGS', 'DSUN_GAME_TEXT')


class SmokeFailed(SystemExit):
    """The package does not play as it should on a player's machine."""


def runs_here(package):
    """Whether this machine can run the package's program (a Windows package on Windows, a Linux one on Linux)."""
    name = Path(package).name.lower()
    if 'win-' in name or name.endswith('.zip'):
        return sys.platform == 'win32'
    if 'linux-' in name or name.endswith('.tar.gz'):
        return sys.platform.startswith('linux')
    return True


def unpack(package, into):
    """The folder holding the program: the published folder itself, or the archive unpacked into INTO."""
    package = Path(package)
    if package.is_dir():
        shutil.copytree(package, into)
    elif package.suffix == '.zip':
        with zipfile.ZipFile(package) as z:
            z.extractall(into)
    else:
        with tarfile.open(package) as t:
            t.extractall(into, filter='tar')
    for name in ('DarkSun.exe', 'DarkSun'):
        found = sorted(Path(into).rglob(name))
        if found:
            return found[0].parent, found[0]
    raise SmokeFailed(f'{package}: no DarkSun program inside')


def player_environment(saves):
    """The environment of a player's machine: no developer variable, the developer lookups off, the saves in a scratch folder."""
    env = {k: v for k, v in os.environ.items() if k.upper() not in DEVELOPER_VARIABLES}
    env['DSUN_PLAYER_MACHINE'] = '1'
    env['DSUN_SAVES'] = str(saves)
    return env


def creation_command(program, snapshot):
    return [str(program), '--no-intro', '--snapshot', str(snapshot), '--title', 'create', '--click', *FIRST_PORTRAIT]


def check_no_game(returncode, output):
    """The run without a settings file: the program must say it found no game."""
    if returncode == 0 or 'Game folder not found' not in output:
        raise SmokeFailed('without a settings file the program still found a game: the developer lookups are not off, so this check cannot see a player\'s machine\n'
                          + output[-2000:])


def check_creation(returncode, output):
    """The run with the settings file: the creation screen open and the game's text read."""
    click = [line for line in output.splitlines() if line.startswith('click (')]
    problems = []
    if returncode != 0:
        problems.append(f'the program ended with {returncode}')
    if 'cannot open' in output:
        problems.append('the creation screen could not open')
    if not click or 'creation open' not in click[-1]:
        problems.append('the click on the first empty portrait did not open the creation screen')
    if not click or 'game text read' not in click[-1]:
        problems.append("the game's text was not read from its DSUN.EXE")
    if problems:
        raise SmokeFailed('; '.join(problems) + '\n' + output[-2000:])


def smoke(package, game, work=WORK):
    """Runs both checks on PACKAGE with GAME as the player's folder; raises SmokeFailed, else returns the last status line."""
    if not game or not Path(game, 'DSUN.EXE').is_file():
        raise SmokeFailed(f'no game folder to play from: {game}')
    work = Path(work)
    work.mkdir(parents=True, exist_ok=True)
    scratch = Path(tempfile.mkdtemp(prefix='run-', dir=work))
    try:
        folder, program = unpack(package, scratch / 'program')
        env = player_environment(scratch / 'saves')

        def run():
            r = subprocess.run(creation_command(program, scratch / 'creation.png'), cwd=scratch, env=env, capture_output=True, text=True,
                               encoding='utf-8', errors='replace', timeout=600)
            return r.returncode, r.stdout + r.stderr

        settings = folder / 'settings.json'
        if settings.exists():
            settings.unlink()
        check_no_game(*run())
        settings.write_text(json.dumps({'game': str(Path(game).resolve())}), encoding='utf-8')
        returncode, output = run()
        check_creation(returncode, output)
        return [line for line in output.splitlines() if line.startswith('click (')][-1]
    finally:
        shutil.rmtree(scratch, ignore_errors=True)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('package', help='a release archive (.zip, .tar.gz) or a published folder')
    ap.add_argument('--game', help="the player's game folder (default: DSUN_GAME, else the \"game\" key of dsun.local.json)")
    a = ap.parse_args(argv)
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import package_release
    game = a.game or package_release.game_folder()
    if not runs_here(a.package):
        print(f'{a.package}: not a package for this system; not played')
        return 0
    print(f'{a.package}: {smoke(a.package, game)}')
    return 0


if __name__ == '__main__':
    sys.exit(main())
