# TrueNAS, Unraid and Proxmox VE

The **NAS** widget shows a [TrueNAS](https://www.truenas.com), an [Unraid](https://unraid.net) or a
[Proxmox VE](https://www.proxmox.com) server on your network. This page starts with TrueNAS; [Unraid](#unraid) and
[Proxmox VE](#proxmox-ve) have their own sections below. For a TrueNAS server, the widget's **Show** option picks the
view:

- **Overview**: the server's name and version, how long it has been up, whether its pools are healthy, the space used
  across its pools, how many alerts need a look (and how many are only notices), the hottest disk's temperature, and
  the live CPU use and temperature, memory use (with the ZFS cache) and network traffic.
- **Pools**: each pool's health, the space used out of its usable space, its layout and disk count, its hottest disk's
  temperature, its error count,
  and its last scrub or the resilver under way, then the boot pool.
- **Alerts**: the alerts TrueNAS shows in its bell menu that are not dismissed, the most severe first, with when each
  last occurred.
- **Disks**: each disk's name, model, size and pool, and its temperature: the last reading and the last hour's lowest
  and highest, in °C or °F as set in Settings › General.

The **TrueNAS** page template puts the four views on one page.

The agent on the computer asks TrueNAS, never the phone, and it only reads: it calls no method that changes anything on
the server, and none that reads the disks themselves (no SMART test, no disk temperature query), so a sleeping disk is
never woken for the widget. The disks' temperatures come from the graph TrueNAS already keeps (Reports › Disk), which
its own SMART service fills in on its own schedule.

It needs TrueNAS 25.04 or later (Community Edition, formerly SCALE): the agent uses the JSON-RPC API over a secure
WebSocket (`wss://<address>/api/current`), which replaced the REST API.

## Set it up

### 1. A read-only user and its key, in TrueNAS

1. In the TrueNAS web interface, open **Credentials › Users** and press **Add**. Give the user a name such as
   `phonebox`, turn on **Disable Password** (the key is all it needs), and in **Auxiliary Groups** pick
   `truenas_readonly_administrators`. That built-in group has the **Read-only Administrator** role (`READONLY_ADMIN`),
   which can read every page of the web interface and change nothing. Leave the shell as `nologin` and SSH off.
2. Create an API key for that user: open **API Keys** (in the user menu at the top right, or from the user's row in
   Credentials › Users), press **Add**, pick the `phonebox` user, and save. TrueNAS shows the key once: copy it.

Use a key of this read-only user, not one of `root` or of an administrator: the agent only reads, and a key that can
only read cannot do more if it ever leaks. TrueNAS revokes a key that is ever sent over plain HTTP, which is one reason
the agent only uses HTTPS.

The **Read-only Administrator** role is needed: `system.info`, which every view and **Test** read, requires
`READONLY_ADMIN`. A key with a narrower role is refused, and the widget says "The key's user may not read this". The
same role also covers the alerts (`ALERT_LIST_READ`) and the graphs (`REPORTING_READ`); it cannot dismiss an alert.

### 2. The server, in PhoneBox

1. In **Settings › General › NAS servers**, press **Add a server**, keep the type **TrueNAS** and enter a **Name**
   (what the phone shows), the **IP address**, the **Port** (the web interface's HTTPS port: 443 unless you changed it in System › General
   Settings › GUI), the **User** and the **API key**.
2. Press **Test**. The first time, it only reads the server's certificate and shows its fingerprint under the row:
   nothing else is sent, not even the key. Compare it with the certificate in TrueNAS (Credentials › Certificates, the
   certificate the web interface uses) if you want to be sure.
3. Press **Test** again. Now the agent connects to that certificate only, logs in with the key and asks for the
   server's name and version.
4. Turn on **Read NAS servers** and save.
5. Add the **NAS** widget to a page (**Web & data**). With **Server name** empty it shows the first server; with a
   name, that one. Put one widget on each view to see them side by side, or start a page from the **TrueNAS** template.

Up to four servers can be added. The server has to be on your local network: a private IPv4 address (`10.x`,
`172.16–31.x`, `192.168.x`), a link-local one, an IPv6 unique local one (`fd…`) or this computer. Any other address is
refused, and so is a name that resolves to none of these, before anything is sent. A name is looked up through this
computer's DNS resolver first; an IP address needs no lookup.

## The certificate

A TrueNAS server usually has its own self-signed certificate (`truenas_default`), which no system trust store can vouch
for. The agent does not turn the check off for it: it pins the certificate instead. The first **Test** reads its
SHA-256 fingerprint and shows it in Settings; once saved, the agent accepts that certificate and no other, and the key
is only ever sent inside a connection to it.

When the certificate changes (you renewed it, imported another one or reinstalled TrueNAS), the agent refuses the new
one before sending anything, and the widget says the certificate changed. **Test** then shows the new fingerprint with
**Pin the new certificate**: press it only if you changed the certificate yourself, then save.

## The API key

The key is write-only, like the MQTT password: the settings page shows that one is saved but never gets it back, and it
never reaches the phone or the log. **Remove the saved key**, under the server, removes it when you save. A saved key
stays with the server it was saved for: change the address, the port or the user and it has to be entered again.

A save keeps the previous settings file as `config.json.bak`, so a removed or replaced key stays there until the next
save. To retire a key, delete it in TrueNAS (API Keys): removing it from PhoneBox does not revoke it.

## What the widget shows

| | Where it comes from |
|---|---|
| Name, version, uptime | `system.info` (`hostname`, `version`, `uptime_seconds`); the phone counts the uptime on between reads. The serial number and the license in the same answer are dropped by the agent |
| Pools healthy / Needs attention | Each pool's `status`, `healthy` and `warning` from `pool.query` |
| CPU, temperature | The `reporting.realtime` event: `cpu.cpu.usage` and `cpu.cpu.temp` |
| Memory, ZFS cache | `memory.physical_memory_total` and `physical_memory_available`; `arc_size` |
| Network | The sum of `received_bytes_rate` and `sent_bytes_rate` of the interfaces whose link is up |
| Space | The pool's root dataset: `used` out of `used` + `available` (`pool.dataset.query`), as the web interface shows it; the raw size of the vdevs when the key cannot read the dataset |
| Layout, disks | The data vdevs' type (`MIRROR`, `RAIDZ1`…) and their disks |
| Errors | The read, write and checksum errors of every vdev and disk of the pool |
| Last scrub, resilver | The pool's `scan`: the end of the last scrub, or the progress of a scrub or resilver under way |
| Boot pool | `boot.get_state`, shown like a pool |
| Alerts | `alert.list`: the level, the text TrueNAS shows (`formatted`) and the last occurrence of each alert that is not dismissed, at most 20. The text is the server's own, so it can name a pool, a task or an address that tried to log in |
| Disks | `disk.query` (name, type, model, size, pool). The disk's identifier, which holds its serial number, stays with the agent: it only matches the disk to its graph |
| Disk temperature | The `disktemp` graph of the last hour (`reporting.netdata_graphs`, `reporting.netdata_get_data`): the last reading, the lowest and the highest. A disk is warm from 45 °C (HDD), 60 °C (SSD) or 70 °C (NVMe) and hot 10 °C above |

## When it asks the server

A server is connected to only while a **NAS** widget on an enabled page (or in an enabled Smart Stack) shows it.
The agent then keeps one connection open, logs in with the key (`auth.login_ex`) and every 60 seconds calls
`system.info`, `pool.query`, `pool.dataset.query` (only the pools' root datasets, only their `used` and `available`)
and `boot.get_state`. While an **Overview** shows the server, it also subscribes to `reporting.realtime`, the live
figures TrueNAS pushes every few seconds to its own dashboard; with only **Pools** widgets it does not. While an
**Alerts** view or an **Overview** shows it, each round also calls `alert.list`; while a **Disks** or **Pools** view
or an **Overview** does, the agent reads the disks and their graph every 5 minutes (a disk warms slowly, and the graph itself
is fed once a minute at most).

With no such widget, with the setting off or the server removed, the connection is closed and the agent does not ask
the server on its own. Only **Test** in Settings still connects once, when you press it. A server that does not answer
is tried again after 10 seconds, then 20, 40 and so on up to every 5 minutes; a refused or expired key, a missing role
or a changed certificate is tried again only every 5 minutes, as it will not fix itself.

The phone gets each server's name, the connection's state (and only the kind of an error) and what the table above
lists. It never gets the address, the port, the user, the key, the certificate's fingerprint or the serial number,
and it never contacts TrueNAS itself.

## Troubleshooting

| The widget says | Check |
|---|---|
| The server could not be reached | The IP address and the HTTPS port, and that the server is on. The web interface should open at `https://<address>:<port>` from the computer |
| TrueNAS refused the API key, or it belongs to another user | The **User** must be the user the key was created for; create a new key if in doubt |
| The API key has expired | Create a new key in TrueNAS (API Keys) and enter it, or remove the key's expiry date |
| The key's user may not read this | Add the user to `truenas_readonly_administrators`, see [above](#1-a-read-only-user-and-its-key-in-truenas) |
| The server's certificate changed | See [The certificate](#the-certificate) |
| The secure connection failed | The port: the web interface's HTTPS port, not its HTTP one (80) |
| Something answered, but not the TrueNAS API | The address and the port: something else answers there, or the HTTPS port is redirected |
| This TrueNAS version lacks the API the widget needs | Update to TrueNAS 25.04 or later |
| This address is not on your local network | Enter the server's local address (such as `192.168.1.20`), not a public one |

## Unraid

The same **NAS** widget shows an Unraid server: in Settings, set the server's type to **Unraid**. **Show** has the
same views and one more:

- **Overview**: the server's name and Unraid version, how long it has been up, whether the array and the pools are
  healthy, the space used across them, how many warnings and alerts are unread (and how many plain notices), the
  hottest disk's temperature with how many disks are spun down, and how many Docker containers run of how many there
  are, the unhealthy ones counted in red.
- **Pools**: the array, with its state, the space its data disks use, how many data and parity disks it has, and the
  parity check under way or how the last one ended; then each pool, with its space and its device count. An Unraid 7
  server can keep everything in pools: with no data disk in the array, the array is left out.
- **Alerts**: the unread warnings and alerts, the alerts first and then the newest, with when each came; at most 20.
  The plain notices are only counted, in the overview.
- **Disks**: each parity, data and pool disk: its slot name, its pool, its size, whether it is spun down, its errors and
  its temperature. A disabled, missing or invalid disk is marked.
- **Docker** (Unraid only): each container and its state, the ones that need a look first: unhealthy, stopped though
  set to start on its own, or paused; how long each has been up, or how long ago it stopped and with which exit code
  when it was not 0. Docker rounds these times to one unit ("47 hours", "2 days"), and the widget keeps that unit.
  Each shows the icon its Unraid template names, or the first letter of its name when there is none.

The overview says **Needs attention** when the array is stopped, a disk or a pool is disabled, missing or invalid or
has errors, or the last parity check failed or found errors; and, in amber, when the array or a pool is 90 % full or
more. When Unraid gives no status for a pool's disks, it says **Health unknown** for that pool, as the Pools view shows
it with a "?".

Sizes are shown in powers of 1000 (1 TB is 10¹² bytes), as Unraid's web interface shows them; TrueNAS sizes are in
powers of 1024, as TrueNAS shows them.

The agent asks Unraid, never the phone, and it only reads: it sends GraphQL queries, never a mutation, with a key that
may not change anything. It never asks for the server's `disks` list, which can run SMART commands: the disks'
temperatures and whether they spin come from the state Unraid already keeps, so the widget never wakes a disk. A
spun-down disk has no temperature.

It needs Unraid 7.2 or later, where the Unraid API is part of the OS (`https://<address>/graphql`).

### Set it up for Unraid

#### 1. HTTPS and a Viewer key, in Unraid

1. In **Settings › Management Access**, set **Use SSL/TLS** to **Yes** and apply. The web interface then answers at
   `https://<address>` with a self-signed certificate, which the agent pins as it does for TrueNAS. **Strict** mode (a
   myunraid.net address) is not supported yet. With **No** (plain HTTP) nothing answers on the HTTPS port, and the key
   is never sent without TLS.
2. In **Settings › Management Access › API Keys**, create a key named `PhoneBox` with the **Viewer** role and no other
   permission. Unraid shows the key once: copy it.

The **Viewer** role reads everything but the API keys and changes nothing: with it, a key cannot start or stop a
container, a parity check or the array. The **Guest** role is not enough (it only reads its own profile): the widget
then says "The key may not read this".

#### 2. The server, in PhoneBox

1. In **Settings › General › NAS servers**, press **Add a server**, set the type to **Unraid** and enter a **Name**,
   the **IP address**, the **Port** (443 unless you changed the HTTPS port in Settings › Management Access) and the
   **API key**. Unraid needs no user.
2. Press **Test** twice, as for TrueNAS: the first only reads the server's certificate and shows its fingerprint; the
   second sends the key to that certificate only and shows the server's name and Unraid version.
3. Turn on **Read NAS servers**, save, and add the **NAS** widget with the server's name in **Server name** (or empty
   when it is the first server).

[The certificate](#the-certificate), [the API key](#the-api-key), the four servers and the local network work as for
TrueNAS.

### What the widget shows for Unraid

| | Where it comes from |
|---|---|
| Name, version, uptime | `info.os.hostname` and `info.versions.core.unraid`; `info.os.uptime` is the boot time, which the agent turns into an uptime |
| Array | `array.state`; its space is the sum of its data disks' `fsUsed` and `fsSize`, its counts those of `array.disks` and `array.parities` (empty slots left out) |
| Parity check | `array.parityCheckStatus`: the status, the progress of a check under way, its errors, and when the last one ended (its `date`, the start, plus its `duration`) |
| Pools | `array.caches`, where a pool's devices are named after it (`cache`, `cache2`…): its space is that of the device that reports its file system, its health the worst of its devices |
| Disks | Each parity, data and pool disk's `name`, `status`, `temp`, `numErrors`, `size`, `isSpinning` and `rotational`, at most 40. The model and the serial number are not asked for. A disk is warm from 45 °C (HDD) or 60 °C (SSD) and hot 10 °C above |
| Alerts | `notifications.overview.unread` (the counts by level) and `notifications.warningsAndAlerts` (the unread warnings and alerts: subject, description and time). The text is the server's own, so it can name the server, a disk, a share or a container |
| Docker | `docker.containers`: the name, the `state`, `autoStart`, and from the `status` text the health Docker adds ("(healthy)" or "(unhealthy)") and the time ("Up 2 days", "Exited (137) 9 days ago"), at most 64 |
| Container icons | `docker.containers.iconUrl`, read with the containers: the web address in the container's template. While a **Docker** view is on screen, on the phone or in the live preview in Settings, the agent downloads the picture (PNG, JPEG, WebP, GIF or ICO, up to 2 MB) and keeps it in memory. Only a public address is used: an icon on your own network, an SVG, or an older Unraid API without this field (4.25, for example) leaves the first letter |

The API gives a disk's `size` in units of 1,024 bytes and the `fs` fields in units of 1,000 bytes; the agent turns both
into bytes.

### When it asks an Unraid server

While a **NAS** widget on an enabled page (or in an enabled Smart Stack) shows the server, the agent sends one query
every 60 seconds, one HTTPS request holding only what the shown views need: the server's info and the array with its
disks and pools always; the unread counts while an **Overview** shows it; the warnings and alerts while an **Alerts**
view does; the containers while an **Overview** or a **Docker** view does. When the notifications or Docker fail, the rest still shows:
the agent asks again without them, and the widget says which part did not answer.

With no such widget, with the setting off or the server removed, the agent does not ask the server; only **Test** still
does, when you press it. After a failure it waits as for TrueNAS, from 10 seconds up to 5 minutes; a refused key, a
missing role, a changed certificate or a Strict address only every 5 minutes.

The phone gets each server's name, the connection's state (and only the kind of an error) and what the table above
lists. It never gets the address, the port, the key or the certificate's fingerprint, and it never contacts Unraid
itself, nor the sites the container icons come from.

### Troubleshooting Unraid

| The widget says | Check |
|---|---|
| The server could not be reached | The IP address and the HTTPS port, that the server is on, and that **Use SSL/TLS** is **Yes**: with **No**, nothing answers on the HTTPS port |
| Unraid refused the API key | The key: enter it again, or create a new one if it was deleted |
| The key may not read this | Give the key the **Viewer** role, see [above](#1-https-and-a-viewer-key-in-unraid) |
| Something answered, but not the Unraid API | The address and the port, and that the server runs Unraid 7.2 or later |
| Unraid's Strict mode is not supported yet | Set **Use SSL/TLS** to **Yes** and enter the server's local IP address |
| Docker did not answer | That Docker is enabled on the server (Settings › Docker) |
| A letter instead of a container's icon | That its template has an **Icon URL** that opens in a browser, on the internet and not an SVG. A picture that failed is tried again after about 5 minutes |
| The server did not answer as expected (in the Alerts view only) | Nothing in PhoneBox: Unraid's notifications failed while the rest answered, and the widget asks for them again at its next read, a minute later |
| The server's certificate changed | See [The certificate](#the-certificate) |

## Proxmox VE

The same **NAS** widget shows a Proxmox VE server or a whole cluster: in Settings, set the server's type to **Proxmox
VE**. It was written from Proxmox VE's own API documentation and source, and a user confirmed it on a real server. **Show**
has these views:

- **Overview**: whether all nodes are up, or which one needs a look; in a cluster, how many of its nodes are up; how many
  virtual machines and containers run; the CPU use of the busiest node, with its name and its number of CPUs; the memory and the storage space of the cluster together; then each node, when there is
  more than one. A single server also shows how long it has been up.
- **Space**: each storage and how full it is. A storage shared between nodes is shown and counted once.
- **VMs and containers**: each one by name, the running ones first, with its CPU and memory use and its node. Templates
  are left out.

A node that is down stays in the list as **Offline**. Proxmox keeps repeating the last figures of such a node and of what
runs on it; the widget leaves them out and shows its machines as **State unknown**. A storage from 90 % full needs a look.

The agent only reads: it sends `GET` requests and nothing else, so it can't start, stop or change a machine.

### Set it up for Proxmox VE

1. In Proxmox VE, go to **Datacenter › Permissions › Users** and add a user, for example `phonebox` in the realm *Proxmox
   VE authentication server*.
2. In **Datacenter › Permissions › API Tokens**, add a token for that user, for example `panel`. Proxmox shows the secret
   once: copy it. The whole token is `phonebox@pve!panel=` followed by the secret.
3. In **Datacenter › Permissions**, add a **User Permission** for the user and an **API Token Permission** for the token,
   both with the path `/` and the role **PVEAuditor**. With *Privilege Separation* on, as it is by default, a token can do
   only what both it and its user may do, so both need the role. PVEAuditor can only read.
4. In PhoneBox, in **Settings › General › NAS servers**, press **Add a server**, set the type to **Proxmox VE** and enter a
   **Name**, the **IP address** of the server (any one node of a cluster), the **Port** (8006) and the whole token.
5. Press **Test** twice, as for TrueNAS: the first only reads the server's certificate and shows its fingerprint; the
   second sends the token to that certificate only and shows the names of the nodes and the version.
6. Turn on **Read NAS servers**, save, and add the **NAS** widget with the server's name in **Server name** (or empty when
   it is the first server).

[The certificate](#the-certificate), the four servers and the local network work as for TrueNAS. The token is stored and
kept from the phone as [the API key](#the-api-key) is.

### What it asks Proxmox VE, and when

While a **NAS** widget on an enabled page (or in an enabled Smart Stack) shows the server, the agent asks
`/api2/json/cluster/resources` every 30 seconds: one request for the whole cluster, whatever the widget shows. It asks
`/api2/json/version` once when it connects. With no such widget, with the setting off or the server removed, it asks
nothing; only **Test** still does, when you press it. After a failure it waits from 10 seconds up to 5 minutes; a refused
token, a missing role or a changed certificate only every 5 minutes. The figures of a server that stopped answering are
taken off the screen.

The phone gets the server's name and version, the connection's state (and only the kind of an error), and of at most 32
nodes, 64 machines and 32 storages the names, states and figures listed above. In a larger cluster the overview's
figures still cover all of it, and a node that is down or a storage that is full is among those shown. **The names of your virtual machines and
containers are shown on the panel.** It never gets the address, the port, the token or the certificate's fingerprint.

### Troubleshooting Proxmox VE

| The widget says | Check |
|---|---|
| Proxmox refused the API token | That you entered the whole token, `user@realm!name=secret`, and that neither it nor its user has expired or is disabled |
| The token may not read this | Give the **PVEAuditor** role on the path `/` to the token and to its user |
| No VMs or containers that this token may read | The same, when there are some: Proxmox leaves out what a token may not see |
| Something answered, but not the Proxmox VE API | The address and the port (8006) |
| The server's certificate changed | See [The certificate](#the-certificate). Proxmox VE renews its own certificate from time to time |

An older PhoneBox that doesn't know Proxmox VE takes such a server for a TrueNAS one and saves it as that. After going
back to an older version and updating again, set the type to **Proxmox VE** and enter the token once more.
