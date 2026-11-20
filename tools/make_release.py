# Makes the public release zip, shaped like the game folder, so it unzips straight into Flipping is Hard:
#   BepInEx/plugins/FIHSoccer/FIHSoccer.dll, fihsoccer_glow, README.md, LICENSE, CHANGELOG.md
# python tools/make_release.py            -> release/FIHSoccer-<version>.zip (the version from src/Plugin.cs)
import os
import re
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
version = re.search(r'Version = "([^"]+)"', open(os.path.join(ROOT, 'src', 'Plugin.cs'), encoding='utf-8').read()).group(1)
out = os.path.join(ROOT, 'release', f'FIHSoccer-{version}.zip')
files = {
    'FIHSoccer.dll': os.path.join(ROOT, 'bin', 'FIHSoccer.dll'),
    'fihsoccer_glow': os.path.join(ROOT, 'release', 'fihsoccer_glow'),
    'README.md': os.path.join(ROOT, 'README.md'),
    'LICENSE': os.path.join(ROOT, 'LICENSE'),
    'CHANGELOG.md': os.path.join(ROOT, 'CHANGELOG.md'),
}
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for name, path in files.items():
        z.write(path, 'BepInEx/plugins/FIHSoccer/' + name)
size = os.path.getsize(out)
print(f'{out}: {size // 1024} KB')
if os.path.getsize(files['FIHSoccer.dll']) > 1024 * 1024:
    print('WARNING: the DLL is over 1 MB')
