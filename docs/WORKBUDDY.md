# WorkBuddy on the phone

PhoneBox can show, for each [WorkBuddy](https://workbuddy.com) chat that the agent sees, how far its task list has
got (`3/7`) and what its last turn changed (`3 files · +127 −40`). The agent reads each chat's own files under
`~/.workbuddy` — task lists, change records, session status and the chat transcripts — and with the usage switch on
the usage totals file — and never asks WorkBuddy for anything, never opens
`models.json`, and never sends anything back. The chat on the computer runs exactly as it does without PhoneBox.

It is off by default. Two switches live under **Settings › General › WorkBuddy**: **Show WorkBuddy sessions**
turns the rows on, and **Show task progress and what the last turn changed** adds the progress and
change summary. A separate **Show step, file and chat names (they are read from your chat)** switch shares the running
step's subject, the names of the files a turn changed and the title WorkBuddy gave the chat; without it, only the counts
go out and each chat is named by its workspace's display name or folder. **Steps on the session
row itself** chooses how much of a chat's step list the row draws: *Off* (the default: the count and the running step),
*Compact* (a bar with one segment per step in its state) or *Full* (every step with its state and, with the names
switch on, its name, under the row); with either of the last two the details panel lists the steps too. **Show this
task's token and credit totals in its details (today, this month, models used)** adds a usage card to a WorkBuddy chat's
details panel; it needs **Show WorkBuddy sessions** on too, since the card lives there. The PRIVACY row for WorkBuddy in
[PRIVACY.md](../PRIVACY.md) lists what the agent reads and what it does not.

**Preset tiers** (Settings › General › WorkBuddy) let you turn on a named set of switches in one pick, so
"I turned on WorkBuddy" cannot leave a switch off. The tiers are:

- **Watch only** — turns on the read-only views: sessions, today's card, task progress and usage.
- **Watch + approve** — adds phone approvals and answer-elicitation forms.
- **Everything** — also uses the phone only when away.

Picking a tier writes every switch it covers — including turning off the ones the tier does not use — and the
pick is derived from the switches on every page load: a set that matches a tier shows that tier, anything else
shows **Custom**. Picking **No preset** writes nothing — every switch keeps its own value. **Always allow** and
**Show step, file and chat names** are never touched by any tier: they are set by hand only. ProgressDetail, the
timeouts and QuickReplies are not part of any tier: they keep their own values whatever the preset.

A **today card** above the session list shows, for the computer's local day, how many tasks reached *completed*, how
many files turns changed, and the added and removed line totals — four figures and a live count of working
WorkBuddy chats. It needs **both** *Show WorkBuddy sessions* and *Show today's totals* on, and reads the same two
folders as the per-chat answers (`~/.workbuddy/tasks` and `~/.workbuddy/changes-index`, plus the international
edition's folders under `~/.workbuddy-ai`). A file last written before midnight is skipped with one stat, a file
over 4 MB is skipped unread, and one pass reads at most 300 files per edition — past that the counts carry a "+" and the next
pass continues the walk over the files not yet parsed (each edition caches at most 512 parsed files, so more eligible
files than that can leave the "+" on). Each edition is counted on its own and sent beside the machine
total, so on a machine running both the edition filter's China / Global chips show that edition's card (and the
headline counts only its rows). Only the five numbers reach the
phone: no task subject, no file path or name, and no folder is ever carried.

## What it sends, and when

A chat is found in one of two ways, and the same chat is never counted twice. The status files WorkBuddy's CLI writes
to `~/.workbuddy/sessions` are read first, and a chat whose status row is listed wins: they carry the chat's process
id, which lets the agent drop a chat whose
process has exited. WorkBuddy 5.12 runs its daemon inside the desktop app instead of starting that CLI, so those files
can be days old while chats are being answered; the agent then also reads the chat transcripts under
`~/.workbuddy/projects/<workspace>/<sessionId>.jsonl` and shows a chat whose transcript moved in the last three hours.
A transcript carries no process id, so such a row stays *busy* while the transcript is recent — silence never
turns it into a finished turn — and it is dropped once the transcript stops moving for three hours. From a
transcript the agent decodes a window at the file's end (starting at 64 KiB and growing, only while no complete
record is in it, up to an 8 MiB tail cap) — the conversation is never shown, stored or sent — and takes the
workspace folder name out of the records it holds. Both kinds of row are keyed by the chat's own session id, which is how its task list and
change record are reached.

The task counts (`done`, `total`), the running step's subject when the second switch is on, and the change counts
for the last finished turn — with the changed file names added only when that same second switch is on. With **Steps
on the session row itself** set to *Compact* or *Full*, each chat also carries its step list: up to 50 steps, each with
its state, and its subject only when the second switch is on. The description on a step is parsed but not kept or sent, the diff text and
the tool's own summary sentence are parsed but not kept or sent, and the recorded file's full path stays on the computer — only its
own name leaves. The status row on the card turns from idle to busy while WorkBuddy is doing something the agent
can see, and back when it stops.

With the usage switch on, the agent reads the task's own transcript — the `.jsonl` whose name is
the chat's session id, the same file the row itself is built from — and groups its assistant turns
by the model that answered them and by the day they happened. Only three numbers leave a turn: its
total tokens, its credit and the model's name; no prompt, reply or tool output is copied. The panel
shows today's and this month's calls, tokens and credit for this task, and the models that answered
it, busiest by tokens first. "Today" and "this month" follow the computer's local date. Whole-home
aggregates (`~/.workbuddy/model-usage-transcripts.json`) are not read by this card — the
transcript is the only place the machine records which model a task used. Reading is streamed line
by line so a long task's transcript (tens of megabytes) costs a flat memory, and a file over
256 MB is skipped unread as a guard against a stall. Totals are as counted in the transcript: a
line WorkBuddy wrote twice (an amended turn re-appended) is counted twice, because the file
carries no turn id to dedupe by. With the switch off the transcript is not opened for usage and
the card is not drawn.

## Context window monitoring

Each WorkBuddy session row carries the token count from the newest `context-usage` record in that
chat's own transcript tail — the same 64 KiB window the row already reads to name the chat. The
count is shown as **Context** in the row's details, the same field Pi fills; no window size,
percentage or warning is invented, and the record's other fields are not kept. The number rides
**Show token and credit totals in the session details**: with that switch off it is not put on
the row. It also needs **Show WorkBuddy sessions** on, because the number is drawn in a WorkBuddy
row's details — without rows the transcript is not opened.

A row that is busy or unknown — for example, a chat whose status file does not say it has finished — does **not**
show a finish or failed toast. The toast only fires when WorkBuddy itself wrote down how the turn ended: a `status`
or `outcome` in the status file, or in the transcript an `acp-terminal-state` record (its `stopReason` *error* reads as
failed, anything else as completed) or an assistant message marked `incomplete` (failed). A file that merely stopped
changing never counts as finished.

## The chat history fold-out

Every AI sessions widget that shows WorkBuddy sessions also carries a **WorkBuddy history**
toggle above its live list, shown whenever **Show WorkBuddy sessions** is on. The toggle
defaults to on; a widget option, `workBuddyHistory: false`, drops the fold-out for that one
widget, so no history toggle appears even when **Show WorkBuddy sessions** is on. Expanding
it lists the recent past chats of the computer: the seven days the agent keeps, in WorkBuddy's
own order, with Load more reading page by page. A chat that is still live is drawn once, in
the live list, and its row returns to the history the moment it ends.

What a row shows follows the same privacy switches as the live list: a chat's title appears
only while **Show step, file and chat names (they are read from your chat)** is on, and
otherwise the row falls back to **Untitled session**. A row marked
*Not marked ended* means the saved `sessions.status` in WorkBuddy's database was
`active`, `working`, `pending` or `in_progress` (the agent maps these to `unfinished`,
ignoring case, so `Active` and `active` mean the same thing).
It does not establish that the chat is still running; the agent reports the saved status,
not a live running state or the transcript's last turn.

## What it does not do

The session rows and the finish toast never answer a WorkBuddy prompt, never send it a tool call, never ask it to do or
stop anything, and never write to any file under `~/.workbuddy`. The chat on the computer is the only place WorkBuddy
runs.

Permission prompts are a separate, opt-in feature: with **Ask on the phone** and **Allow WorkBuddy approvals on the
phone** on, the phone can allow or deny them, and the installer adds a `PermissionRequest` hook to
each edition's settings file — the 中国版's `~/.workbuddy/settings.json`, and the 国际版's
`~/.workbuddy-ai/settings.json` when that edition's folder is there. See
[AI agent permission prompts](GUIDE.md#ai-agent-permission-prompts).

**Always allow** is a further opt-in on top of those (Settings › General › WorkBuddy › *Offer Always allow on the
phone for requests that only read files on this computer*, off by default). With it on, the card of a request that
only reads files here (never a web fetch or search, a command, a file write, an MCP tool or a question) offers a
third button, which arms after
its countdown. A tap allows the request and remembers its workspace and tool in `~/.workbuddy/phonebox-always.json`,
the one file under `~/.workbuddy` PhoneBox writes besides the hook; later requests for that tool in that workspace are
allowed without a card. The file holds the workspace path, the tool name and the time, at most 256 pairs. The
settings section lists them under **Allowed always**, with **Forget** for one and **Forget all**, which deletes the
file. Turning the switch off stops applying the list and remembering anything new, without deleting it.

## Answering a form from the phone

While you are away, a chat may put up a form or a question (WorkBuddy's Elicitation) that just hangs the chat
until someone answers it. PhoneBox can show such a form on the phone: turn on **Answer WorkBuddy's forms on the
phone** (Settings › General › WorkBuddy, next to **Ask on the phone**; both switches must be on) and add the hook
by hand to the edition's settings file the chat runs in — the 中国版's `~/.workbuddy/settings.json`, or the
国际版's `~/.workbuddy-ai/settings.json` for a Global-edition chat — as a `command` hook under the event name
`"Elicitation"` that posts to
`http://127.0.0.1:<agent port>/api/hooks/workbuddy/elicitation`. The hook is not installed for you: the shape of an
Elicitation entry in the settings file has no documented sample, so PhoneBox does not write one. For the same
reason it does not move that hook when the local port changes (Settings › System › Local port): change the port in
its URL by hand. The agent's log names the file when the hook still posts to an earlier port.

The shapes PhoneBox reads and prints are taken from the WorkBuddy 5.12.3 bundled engine — the
`executeElicitationHooks` step in `versions/5.12.3/resources/app.asar.unpacked/cli/dist/codebuddy-lite-wb.mjs` —
not from a wire capture. The hook receives the question as `message` and the form as `requested_schema`, and it
answers with `{"hookSpecificOutput":{"action":"accept","content":{…}}}`, the answer keyed by the schema field's
name. What the engine builds is a single-field form, and that is the form PhoneBox supports: one field of type
`string`, either with an `enum` of choices (the phone shows the choices, and the picked value goes back) or
without one (the phone offers a text field, and the typed text goes back). Anything else — no `requested_schema`,
an empty `properties` (the A2A approval form, which stays WorkBuddy's own dialog), more than one field, a field
that is not a string, an enum that is not a non-empty list of strings, oneOf and other forms not observed in the
engine — is not answered by PhoneBox.

What the phone sees is the question text and the labels of up to six choices — nothing else. No conversation
context, no prompt text, and no schema descriptions ever leave the computer; the working directory and the
transcript path stay here too. The chat's own session id does ride along on the card — it is the same id the
chat's status row already carries, and it goes only so the phone can hang the waiting form on that chat's row:
it names the chat, never its content. The chat title is prompt-derived text and goes out only while **Show
step, file and chat names (they are read from your chat)** is on; the labels are also capped (80 characters).
The answer itself is never logged.

**Quick replies**: one list of short answer texts (one per line) edited in Settings › General › WorkBuddy; up to
six texts, each at most 80 characters. On a form expecting a typed answer the phone offers them beside the text
field; an empty list turns the feature off. Forms with fixed choices are unchanged.

If no phone is there, the time runs out (the same **time to answer** as the permission prompts) or the form's
shape is not one PhoneBox reads, the hook prints no output: the engine treats an empty output as a malformed
answer and cancels the form, the chat does not hang, and the model carries on as if no input had arrived —
an unanswered card can never wedge the chat.
