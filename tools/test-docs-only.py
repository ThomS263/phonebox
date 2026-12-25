"""Checks of tools/docs-only.py on small repositories with a merge commit, as GitHub checks out a pull request."""
import importlib.util
import os
import pathlib
import subprocess
import sys
import tempfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
SCRIPT = ROOT / 'tools/docs-only.py'
spec = importlib.util.spec_from_file_location('docs_only', SCRIPT)
docs_only = importlib.util.module_from_spec(spec)
spec.loader.exec_module(docs_only)

# no settings of the computer it runs on (signing, hooks, a default branch)
ENV = {**os.environ, 'GIT_CONFIG_GLOBAL': os.devnull, 'GIT_CONFIG_NOSYSTEM': '1',
       'GIT_AUTHOR_NAME': 'test', 'GIT_AUTHOR_EMAIL': 'test@example.com',
       'GIT_COMMITTER_NAME': 'test', 'GIT_COMMITTER_EMAIL': 'test@example.com'}
START = ('README.md', 'docs/GUIDE.md', 'docs/copilot-cli-bridge.py', 'agent/Program.cs', 'agent/README.md')


def answer(change, merge=True, base_change=None):
    """What the script says about a pull request that makes this change, or None when it fails."""
    with tempfile.TemporaryDirectory() as tmp:
        repo = pathlib.Path(tmp)

        def git(*args):
            subprocess.run(['git', *args], cwd=repo, env=ENV, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

        def commit(edit):
            edit(repo)
            git('add', '-A')
            git('commit', '--allow-empty', '-m', 'change')

        git('init', '-b', 'main')
        commit(lambda r: [write(name)(r) for name in START])
        git('checkout', '-b', 'pr')
        commit(change)
        if merge:
            git('checkout', 'main')
            if base_change:
                commit(base_change)
            git('merge', '--no-ff', '-m', 'merge', 'pr')
        run = subprocess.run([sys.executable, str(SCRIPT)], cwd=repo, env=ENV, capture_output=True, text=True)
        return run.stdout.strip() if run.returncode == 0 else None


def write(*names):
    def edit(repo):
        for name in names:
            path = repo / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text((path.read_text(encoding='utf-8') if path.exists() else name) + '\nmore\n', encoding='utf-8')
    return edit


def move(old, new):
    def edit(repo):
        (repo / new).parent.mkdir(parents=True, exist_ok=True)
        (repo / old).rename(repo / new)
    return edit


CASES = [
    ('a guide page', write('docs/GUIDE.md'), True),
    ('the README and a new screenshot', write('README.md', 'docs/screenshots/new.png'), True),
    ('a name that is not ASCII', write('docs/kılavuz.md'), True),
    ('a deleted guide page', lambda repo: (repo / 'docs/GUIDE.md').unlink(), True),
    ('code', write('agent/Program.cs'), False),
    ('documentation and code', write('docs/GUIDE.md', 'agent/Program.cs'), False),
    ('a .md file in another folder', write('agent/README.md'), False),
    ('a folder whose name only starts with docs', write('docs-tools/run.md'), False),
    ('another file in the root', write('setup.sh'), False),
    ('a workflow', write('.github/workflows/build.yml'), False),
    ('the script in docs/ that a test runs', write('docs/copilot-cli-bridge.py'), False),
    ('code moved into docs/', move('agent/Program.cs', 'docs/Program.cs'), False),
    ('no file at all', lambda repo: None, False),
]
for name, change, expected in CASES:
    got = answer(change)
    assert got == f'docs_only={str(expected).lower()}', f'{name}: {got}'
    print(f'PASS: {name}: {"documentation only" if expected else "everything runs"}')

got = answer(write('docs/GUIDE.md'), base_change=write('agent/Program.cs'))
assert got == 'docs_only=true', f'code merged into main meanwhile: {got}'
print('PASS: code that went into main meanwhile is not counted')

got = answer(write('docs/GUIDE.md'), merge=False)
assert got == 'docs_only=false', f'no merge commit: {got}'
print('PASS: a checkout without the merge commit runs everything')

with tempfile.TemporaryDirectory() as tmp:
    run = subprocess.run([sys.executable, str(SCRIPT)], cwd=tmp, env={**ENV, 'GIT_CEILING_DIRECTORIES': str(pathlib.Path(tmp).parent)},
                         capture_output=True, text=True)
    assert run.returncode != 0 and 'docs_only' not in run.stdout, run
print('PASS: a failing git gives no answer')

for path in docs_only.NOT_DOCS:
    assert (ROOT / path).is_file(), f'{path} is gone: update NOT_DOCS in tools/docs-only.py'
print('PASS: the files left out of the rule exist')
