#!/usr/bin/env python3
"""Build the output-only HAL plugin without needing CMake or full Xcode."""
from pathlib import Path
import concurrent.futures
import hashlib
import plistlib
import subprocess

root = Path(__file__).resolve().parent.parent
source = root / 'Drivers/MyStatusAudio'
vendor = source / 'Vendor/libASPL'
out = root / 'build/virtual-audio'
cache = root / '.build/virtual-audio'
bundle = out / 'MyStatusAudio.driver/Contents'
for path in [out, cache, bundle / 'MacOS', bundle / 'Resources']:
    path.mkdir(parents=True, exist_ok=True)
common = ['-O2', '-mmacosx-version-min=13.0', '-fPIC',
          '-I' + str(vendor / 'include'), '-I' + str(root / 'Sources/CPrivateAPI/include')]
sources = sorted((vendor / 'src').glob('*.cpp')) + [source / 'Driver.cpp', root / 'Sources/CPrivateAPI/audio_bridge.c']

def compile_one(path):
    output = cache / (hashlib.sha256(str(path).encode()).hexdigest()[:12] + '.o')
    digest = hashlib.sha256(path.read_bytes() + b' '.join(x.encode() for x in common)).hexdigest()
    stamp = output.with_suffix('.sha256')
    if not output.exists() or not stamp.exists() or stamp.read_text() != digest:
        cxx = path.suffix == '.cpp'
        subprocess.run(['xcrun', 'clang++' if cxx else 'clang', '-std=c++17' if cxx else '-std=c11',
                        *common, '-c', str(path), '-o', str(output)], check=True)
        stamp.write_text(digest)
    return output

with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
    objects = list(pool.map(compile_one, sources))
subprocess.run(['xcrun', 'clang++', '-bundle', '-mmacosx-version-min=13.0',
                *map(str, objects), '-framework', 'CoreAudio', '-framework', 'CoreFoundation',
                '-framework', 'SystemConfiguration', '-o', str(bundle / 'MacOS/MyStatusAudio')], check=True)
factory = 'F4C1A081-68C5-44A4-BC43-8920A6DAA902'
info = {
    'CFBundleIdentifier': 'local.statusdeck.audio.driver', 'CFBundleName': 'MyStatusAudio',
    'CFBundleExecutable': 'MyStatusAudio', 'CFBundlePackageType': 'BNDL',
    'CFBundleVersion': '1', 'CFBundleShortVersionString': '1.0.0',
    'CFPlugInFactories': {factory: 'MyStatusAudioEntryPoint'},
    'CFPlugInTypes': {'443ABAB8-E7B3-491A-B985-BEB9187030DB': [factory]},
    'AudioServerPlugIn_MachServices': ['com.apple.SystemConfiguration.configd'],
    'CFBundleSupportedPlatforms': ['MacOSX'], 'sandboxSafe': True,
}
(bundle / 'Info.plist').write_bytes(plistlib.dumps(info))
(bundle / 'Resources/prepare-launchd.plist').write_bytes(plistlib.dumps({
    'Label': 'local.statusdeck.audio.memory',
    'ProgramArguments': ['/Library/Audio/Plug-Ins/HAL/MyStatusAudio.driver/Contents/Resources/mystatus-audio-prepare', '0'],
    'RunAtLoad': True, 'ProcessType': 'Background',
}))
subprocess.run(['xcrun', 'clang', '-O2', '-std=c11', *common,
                str(source / 'Prepare.c'), str(root / 'Sources/CPrivateAPI/audio_bridge.c'),
                '-o', str(bundle / 'Resources/mystatus-audio-prepare')], check=True)
for name in ['LICENSE', 'LICENSE.apple2012', 'LICENSE.apple2020']:
    (bundle / 'Resources' / name).write_bytes((vendor / name).read_bytes())
subprocess.run(['codesign', '--force', '--sign', '-', str(bundle / 'Resources/mystatus-audio-prepare')], check=True)
subprocess.run(['codesign', '--force', '--sign', '-', '--identifier', 'local.statusdeck.audio.driver',
                str(bundle.parent)], check=True)
subprocess.run(['codesign', '--verify', '--deep', '--strict', str(bundle.parent)], check=True)
print('Built', bundle.parent)
