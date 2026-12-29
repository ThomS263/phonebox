# Security policy

Please report vulnerabilities through [GitHub private vulnerability reporting](https://github.com/ersinkoc/phonebox/security/advisories/new).
Include the affected version, operating system, connection mode (USB or paired Wi-Fi), reproduction steps and impact.
Do not include access tokens, pairing keys, calendar URLs or personal session transcripts.

## Official downloads

PhoneBox is published only on this repository's [releases page](https://github.com/ersinkoc/phonebox/releases), and
the setup scripts in this repository download from there. It has no other website, mirror or app-store listing. Each
release has a `SHA256SUMS` file and a build provenance attestation (`gh attestation verify <file> --repo ersinkoc/phonebox`).
On Windows neither setup nor the agent asks for administrator rights (setup refuses to run elevated); on Linux,
setup asks for `sudo` only to install missing packages, and asks first.

A site that is not ours (`phoneboxpc.com`, registered in December 2026) has served a modified "PhoneBox" download.
According to a report we received, its `PhoneBox Agent.exe` asks for administrator rights and installs a cryptocurrency
miner, leaving a hidden
`C:\Windows\SystemHealth` folder, the scheduled tasks `SysCheck2` and `SysCheckX`, and Microsoft Defender exclusions for
`C:\Windows` and `xmrig.exe`. If you ran a PhoneBox download from anywhere other than the releases page, treat the computer
as compromised: remove those tasks, the folder and the Defender exclusions, run a full antivirus scan, and change
passwords used on that computer.

## Fixes

Security fixes target the latest release. Install the latest agent and Android app together when a fix changes both sides.

PhoneBox can run shortcuts and control local applications. Keep the agent on loopback, its key-checked USB tunnel or its
authenticated, pinned-TLS Wi-Fi connection. A phone plugged in over USB is set up only after you trust it on the
computer (Settings › Phone connection › Trust), so a phone someone else plugs in gets no key, panel or pairing data.

**Every paired phone is trusted alike.** Phones share the computer's pairing key and tell the agent themselves which phone
they are. The pages chosen for a phone in Settings › Phones, and the widgets on them, decide what that phone shows; they
don't limit what somebody who controls it could ask for. Pair only phones that may use everything your pages offer,
such as dictation, screen control or the clipboard history. **Disconnect** in Settings › Phones is a real limit: it blocks
the phone and changes the Wi-Fi key, so the others pair again. For a screen that other people can reach, pair a browser
as **View only**: each browser has a key of its own, and the agent refuses what it may not do.

Custom HTML widgets are sandboxed; they must use the documented widget messaging interface.

`GET /api/settings` leaves out keys and tokens except for the settings page in a browser, so that scripts and add-ons do
not read them by accident. It does not protect against a program running on this computer, which can send the page's
headers or save settings of its own.

The local port (`127.0.0.1:8765`) has no password because only programs on this computer can reach it, and only those
of the account the agent runs as: every account on a computer shares `127.0.0.1`, so on Windows and Linux the agent
looks up which account's program opened each connection and closes one from another account before reading any of it.
It also closes one when the system can't say who opened it; loading the page again is then usually enough.
Programs run as administrator (elevated) by the same Windows user, and root on Linux, are let through. A program in a
WSL2 distro has no Windows process behind its connection; it is let through only when `%USERPROFILE%\.wslconfig` turns
on mirrored networking (the one setup in which WSL reaches the local port), and then a program in another account's
WSL2 distro on the same computer could reach it too. macOS has no cheap way to ask which account a connection belongs
to, so there the local port still trusts every program on the computer: on a Mac shared with other accounts, quit the
agent while you are logged out.

Do not put a proxy in front of the local port to reach it from another device. It has no password
because only programs on this computer can reach it. A proxy that serves it on the network gives every device there the
settings page, so anyone on that network can add a command widget that runs any command. (The local port can't stand
in for the phone: a request there never marks the phone as connected and can't answer a permission prompt.) It weakens
the checks that keep web pages away, too: a rewritten `Host` lets DNS rebinding through, and the `Sec-Fetch-Site` check
no longer helps for browsers that do not send it or for a proxy that drops it, as a hand-written WebSocket relay often
does. To use PhoneBox from another device, pair it over Wi-Fi or Tailscale instead, or turn on the browser panel and
pair the browser with a code. For the browser panel, point `tailscale serve` only at the Wi-Fi listener
(`https+insecure://127.0.0.1:8766`), never at the local port: there the agent still checks the browser's key, its
origin and the name it was opened at.
