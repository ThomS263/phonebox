"""Exercise Homebrew cask generation, app metadata alignment, and release wiring."""
import pathlib
import re
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
GENERATOR = ROOT / 'packaging/homebrew/make-cask.py'
MACOS_NAMES: dict[str, str] = {
    '12': 'monterey',
    '13': 'ventura',
    '14': 'sonoma',
    '15': 'sequoia',
    '26': 'tahoe',
}


def read_match(path: pathlib.Path, pattern: str, label: str) -> str:
    """Return the first capture group matching pattern in path."""
    text = path.read_text(encoding='utf-8')
    match = re.search(pattern, text, re.MULTILINE)
    assert match is not None, f'{label} not found in {path.relative_to(ROOT)}'
    return match.group(1)


sample = subprocess.run(
    [sys.executable, str(GENERATOR), '0.0.1', 'a' * 64, 'B' * 64],
    capture_output=True,
    text=True,
    check=True,
).stdout

assert 'version "0.0.1"' in sample, 'Generated cask must contain version "0.0.1"'
assert re.search(rf'arm:\s+"{"a" * 64}"', sample), 'Generated cask must carry the arm64 sha256'
assert re.search(rf'intel:\s+"{"b" * 64}"', sample) and 'B' * 64 not in sample, (
    'Generated cask must lowercase the intel sha256'
)
assert 'auto_updates true' in sample, 'Generated cask must enable auto_updates'
url_lines = [line for line in sample.splitlines() if line.strip().startswith('url ')]
assert len(url_lines) == 1, 'Generated cask must contain a single url line'
assert 'releases/download/v#{version}/PhoneBox-#{version}-osx-#{arch}.dmg' in url_lines[0], (
    'Generated cask url must point to the macOS dmg release asset'
)
assert 'arch arm: "arm64", intel: "x64"' in sample, (
    'Generated cask must map arm to arm64 and intel to x64'
)

menu_bar_label = read_match(
    ROOT / 'agent/PhoneBox.Agent/Unix/MacMenuBar.cs',
    r'internal\s+const\s+string\s+Label\s*=\s*"([^"]+)"',
    'MacLoginItem.Label',
)
cask_launchctl = re.search(r'launchctl:\s*"([^"]+)"', sample)
assert cask_launchctl is not None and cask_launchctl.group(1) == menu_bar_label, (
    'Cask uninstall launchctl must match MacLoginItem.Label'
)

bundle_id = read_match(
    ROOT / 'tools/make-macos-dmg.sh',
    r'<key>CFBundleIdentifier</key>\s*<string>([^<]+)</string>',
    'CFBundleIdentifier',
)
cask_quit = re.search(r'quit:\s*"([^"]+)"', sample)
assert cask_quit is not None and cask_quit.group(1) == bundle_id, (
    'Cask uninstall quit must match CFBundleIdentifier'
)

app_name = read_match(
    ROOT / 'agent/PhoneBox.Agent/AppPaths.cs',
    r'public\s+const\s+string\s+AppName\s*=\s*"([^"]+)"',
    'AppPaths.AppName',
)
expected_zap = f'~/Library/Application Support/{app_name}'
cask_zap = re.search(r'zap\s+trash:\s*"([^"]+)"', sample)
assert cask_zap is not None and cask_zap.group(1) == expected_zap, (
    'Cask zap trash path must match AppPaths.AppName'
)

min_macos = read_match(
    ROOT / 'tools/make-macos-dmg.sh',
    r'<key>LSMinimumSystemVersion</key>\s*<string>([^<]+)</string>',
    'LSMinimumSystemVersion',
)
major = min_macos.split('.', 1)[0]
assert major in MACOS_NAMES, f'Unknown macOS major version {major} in make-macos-dmg.sh'
cask_macos = re.search(r'depends_on\s+macos:\s*:([a-z]+)', sample)
assert cask_macos is not None and cask_macos.group(1) == MACOS_NAMES[major], (
    'Cask depends_on macos must match LSMinimumSystemVersion'
)

invalid_cases: tuple[list[str], ...] = (
    ['1.2', 'a' * 64, 'b' * 64],
    ['0.1.0; x', 'a' * 64, 'b' * 64],
    ['0.1.0', 'z' * 64, 'b' * 64],
    ['0.1.0', 'a' * 63, 'b' * 64],
    ['0.1.0', 'a' * 64],
    ['0.1.0'],
    [],
)
for bad_args in invalid_cases:
    rejected = subprocess.run(
        [sys.executable, str(GENERATOR), *bad_args],
        capture_output=True,
        text=True,
    )
    assert rejected.returncode != 0, f'Generator must reject invalid arguments: {bad_args}'
    assert rejected.stdout == '', f'Generator stdout must be empty on error: {bad_args}'

cask_path = ROOT / 'Casks/phonebox.rb'
cask_text = cask_path.read_text(encoding='utf-8')
cask_version = read_match(cask_path, r'^\s*version\s+"([^"]+)"', 'cask version')
cask_arm = read_match(cask_path, r'sha256\s+arm:\s+"([0-9a-fA-F]{64})"', 'cask arm sha256')
cask_intel = read_match(cask_path, r'intel:\s+"([0-9a-fA-F]{64})"', 'cask intel sha256')
regenerated = subprocess.run(
    [sys.executable, str(GENERATOR), cask_version, cask_arm, cask_intel],
    capture_output=True,
    text=True,
    check=True,
).stdout
assert regenerated == cask_text, 'Casks/phonebox.rb must match make-cask.py output verbatim'

release_yml = (ROOT / '.github/workflows/release.yml').read_text(encoding='utf-8')
# the commands themselves, not a comment or another line that names the files: the generator
# call (continued with backslashes) writes the cask, and the commit adds it
# its standard output, overwriting the file: `> ` or `1> ` after a blank, not `2> ` or `>> `
cask_step = re.compile(
    r'^[ \t]*python3 packaging/homebrew/make-cask\.py "\$v"(?:[^\n#]*\\\n)*[^\n#]*'
    r'[ \t]1?> Casks/phonebox\.rb[ \t]*$',
    re.M,
)
step = cask_step.search(release_yml)
assert step, 'Release workflow must invoke packaging/homebrew/make-cask.py'
for wrong in ('2>', '>>'):
    misdirected = re.sub(r'1?> Casks/phonebox\.rb', f'{wrong} Casks/phonebox.rb', step.group(0))
    assert not cask_step.search(misdirected), (
        f'the cask step check must refuse {wrong} Casks/phonebox.rb'
    )
assert re.search(r'^[ \t]*git add [^\n#]*\bCasks/phonebox\.rb\b', release_yml, re.M), (
    'Release workflow must update Casks/phonebox.rb'
)

print('PASS: Homebrew cask generator, metadata, Casks/phonebox.rb, and release workflow')
