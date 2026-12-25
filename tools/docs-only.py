"""Does this pull request change documentation only? build.yml skips the long jobs then (#2430).

Documentation is docs/** and the *.md files in the root, without the files there that a test or a build reads
(NOT_DOCS). Anything else, a change that names no file, and a checkout that is not a pull request's merge commit are
not: every job runs. An error ends the script without an answer, which build.yml also takes as "run everything".

Run on the merge commit GitHub makes for a pull request, checked out with fetch-depth 2: its first parent is the branch
the pull request goes into. Prints docs_only=true or docs_only=false for $GITHUB_OUTPUT, and the reason on stderr.
"""
import subprocess
import sys

# tools/test-copilot-bridge.py runs this script
NOT_DOCS = {'docs/copilot-cli-bridge.py'}


def is_doc(path):
    if path in NOT_DOCS:
        return False
    return path.startswith('docs/') or ('/' not in path and path.endswith('.md'))


def git(*args):
    return subprocess.run(['git', *args], check=True, stdout=subprocess.PIPE).stdout.decode('utf-8', 'surrogateescape')


def decide():
    parents = git('rev-list', '--parents', '-n', '1', 'HEAD').split()[1:]
    if len(parents) != 2:
        return False, 'not the merge commit of a pull request'
    # --no-renames: a file moved into docs/ also counts as deleted where it was
    changed = [p for p in git('diff', '--name-only', '--no-renames', '-z', parents[0], 'HEAD').split('\0') if p]
    if not changed:
        return False, 'no changed files'
    other = [p for p in changed if not is_doc(p)]
    if other:
        return False, f'{len(other)} of {len(changed)} changed files are not documentation, such as {ascii(other[0])}'
    return True, f'all {len(changed)} changed files are documentation'


if __name__ == '__main__':
    docs_only, reason = decide()
    print(reason, file=sys.stderr)
    print(f'docs_only={str(docs_only).lower()}')
