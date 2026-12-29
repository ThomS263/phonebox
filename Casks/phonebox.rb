# Written by packaging/homebrew/make-cask.py for every release.
cask "phonebox" do
  arch arm: "arm64", intel: "x64"

  version "0.13.7"
  sha256 arm:   "1a4f9c2f1824c2db6d1ab105c1b98e148a5f1573431a18fcc2c57c49e603c527",
         intel: "f60371106311928f671b098d43f999137fe65ddcc614df3de7683318b250267f"

  url "https://github.com/ersinkoc/phonebox/releases/download/v#{version}/PhoneBox-#{version}-osx-#{arch}.dmg"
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
