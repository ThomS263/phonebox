#!/usr/bin/env python3
"""Prints the Homebrew cask for a release:

    python packaging/homebrew/make-cask.py 0.13.5 <sha256 of the osx-arm64 .dmg> <sha256 of the osx-x64 .dmg> > Casks/phonebox.rb

Casks/phonebox.rb makes this repository a tap, as bucket/ makes it a Scoop bucket:

    brew tap ersinkoc/phonebox https://github.com/ersinkoc/phonebox
    brew install --cask ersinkoc/phonebox/phonebox

The release workflow runs this script for every published release. PhoneBox.app is signed but not notarized, so it can't
be in Homebrew's own cask list, and the cask says how to allow its first start instead of working around Gatekeeper.
The app updates itself (auto_updates), and its uninstall removes its own "Start at Login" item; the settings go only with
--zap. The names below are the app's: the bundle identifier of tools/make-macos-dmg.sh, the login item of
MacLoginItem (Unix/MacMenuBar.cs), its LSMinimumSystemVersion and the settings folder of AppPaths.
"""
import re
import sys

if len(sys.argv) != 4 or not re.fullmatch(r'[0-9]+(\.[0-9]+){2}', sys.argv[1]) \
        or not all(re.fullmatch(r'[0-9a-fA-F]{64}', sha) for sha in sys.argv[2:]):
    sys.exit(__doc__)
version, arm, intel = sys.argv[1], sys.argv[2].lower(), sys.argv[3].lower()

sys.stdout.write(f'''# Written by packaging/homebrew/make-cask.py for every release.
cask "phonebox" do
  arch arm: "arm64", intel: "x64"

  version "{version}"
  sha256 arm:   "{arm}",
         intel: "{intel}"

  url "https://github.com/ersinkoc/phonebox/releases/download/v#{{version}}/PhoneBox-#{{version}}-osx-#{{arch}}.dmg"
  name "PhoneBox"
  desc "Desk panel for this computer on an old Android phone"
  homepage "https://github.com/ersinkoc/phonebox"

  auto_updates true
  depends_on macos: :monterey

  app "PhoneBox.app"

  uninstall launchctl: "net.oxog.phonebox.app",
            quit:      "net.oxog.phonebox.agent"

  zap trash: "~/Library/Application Support/PhoneBox"

  caveats <<~EOS
    PhoneBox is not notarized by Apple, so macOS blocks its first start.
    Open it once, then allow it in System Settings > Privacy & Security > Open Anyway.

    It lives in the menu bar; its settings are at http://127.0.0.1:8765.
    Putting the app on the phone over USB needs adb:
      brew install --cask android-platform-tools
  EOS
end
''')
