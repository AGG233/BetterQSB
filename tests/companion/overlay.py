"""Usage: python3 tests/companion/overlay.py /path/to/stock/QSB-1.5.1"""
from hashlib import sha256
import json
from pathlib import Path
from shutil import copyfile, copytree
from sys import argv
import os
from subprocess import run
from tempfile import TemporaryDirectory
from zipfile import ZipFile


def snapshot(directory):
    return {file.relative_to(directory): sha256(file.read_bytes()).digest()
            for file in directory.rglob('*') if file.is_file()}


base = Path(argv[1])
name = 'Raicuparta.QuantumSpaceBuddies'
overlay = Path('QSB/bin', name + '-overlay.zip')
build = Path('QSB/bin/Release')
expected = {f: build / f for f in ('QSB.dll', 'QSBPatcher.exe', 'SteamTransport.dll',
            'default-config.json', 'manifest.json', 'Concentus.dll', 'Concentus-LICENSE.txt')}
expected['QSB-NH.dll'] = Path('QSB-NH/bin/Release/QSB-NH.dll')
for folder, pattern in [('Native', '*'), ('Translations', '*.json')]:
    for path in (Path('QSB') / folder).glob(pattern):
        if path.is_file():
            expected[folder + '/' + path.name] = path
assert any(f.startswith('Native/') for f in expected)
replaced = {f for f in expected if (base / f).is_file()}
added = set(expected) - replaced
with TemporaryDirectory() as tmp, ZipFile(overlay) as patch:
    mods = Path(tmp) / 'OWML/Mods'
    mod = mods / name
    copytree(base, mod)
    assert json.loads((mod / 'manifest.json').read_text())['version'] == '1.5.1'
    (mod / 'config.json').write_text('{"settings":{"shipDamage":{"value":false}}}')
    before = snapshot(mods)
    files = {name + '/' + f for f in replaced | added}
    assert len(patch.namelist()) == len(files) and set(patch.namelist()) == files
    assert patch.testzip() is None
    for f, source in expected.items():
        assert patch.read(name + '/' + f) == source.read_bytes(), f
    patch.extractall(mods)
    after = snapshot(mods)
    assert after.keys() - before.keys() == {Path(name, f) for f in added}
    changed = {f for f in before if before[f] != after[f]}
    assert Path(name, "QSB.dll") in changed
    assert changed <= {Path(name, f) for f in replaced}
    patch.extractall(mods)
    assert snapshot(mods) == after
    executable = Path(tmp) / "References.exe"
    cecil = Path("MirrorWeaver/bin/Release/Mono.Cecil.dll").resolve()
    run(["mcs", "-out:" + str(executable), "-r:" + str(cecil),
         "tests/companion/References.cs"], check=True)
    run(["mono", executable, mod.resolve(), cecil.parent / "mscorlib.dll"], check=True, cwd=tmp,
        env=dict(os.environ, MONO_PATH="/usr/lib/mono/4.5:" + str(cecil.parent)))
    for f in replaced:
        copyfile(base / f, mod / f)
    for f in added:
        (mod / f).unlink()
    assert snapshot(mods) == before
    print('PASS overlay x2 + rollback, untouched', len(before) - len(changed), 'files')
