# Task board (GitHub task lists)

With **GitHub** as its source, the **Task board** widget shows the task lists (`- [ ]`) of your GitHub issues. You choose
the repositories once; after that a label on an issue decides what is on the phone, without a visit to Settings.

It only reads, unless you let a widget [tick tasks](#tick-a-task-from-the-phone).

## Set it up

1. On the computer, install [GitHub CLI](https://cli.github.com) and sign in with `gh auth login`, as for the GitHub widget.
2. Add a **Task board** widget (Web & data) and set **Source** to **GitHub**.
3. Under **Repositories**, enter up to eight as `owner/name`, one per line, and save.
4. On GitHub, put the label `phonebox` on an open issue that has a task list. Its tasks show on the phone within three
   minutes, or at once when you refresh the panel. **Show the open issues with this label** takes another label.

Take the label off or close the issue, and its list goes away.

## On the phone

- One issue shows at a time, with how many of its tasks are done, in the issue's own order.
- **Swipe the title bar** sideways, or tap ‹ and ›, for the next issue. A swipe anywhere else on the card turns the page.
- **Tap the title** to choose from all the issues. With more than five, a counter takes the place of the dots.
- Each widget remembers its issue. When that one is closed or loses its label, the next one shows.

## Tick a task from the phone

Off by default. Turn on **Tick tasks from the phone** in the widget's settings, and a tap on a task ticks or unticks it on
GitHub, as a click on its box there does. Anyone who can use the panel can then do it, under your GitHub account. Each
widget has its own switch.

The agent reads the issue again right before it writes, and changes only the character in that task's box. It changes
nothing, and the widget says so, when:

- the task's line is no longer in the issue as shown, or the issue was closed or lost its label;
- the same line is in the issue more than once, so it can't tell which one you mean;
- your account may not edit the issue.

GitHub takes an issue's text as a whole. An edit someone saves on GitHub in the instant between that reading and the
write is overwritten; it stays in the issue's edit history.

## Which lines are tasks

Lines that start with `-`, `*`, `+` or a number, then `[ ]` or `[x]`, nested ones too. Lines inside code blocks and HTML
comments are left out, and so are lists in a quote. A task is shown as plain text, cut after 200 characters: Markdown
marks go, and a link shows its text only (an address typed out in a task stays, as it is the text). The widget reads the 20 newest labelled issues of each repository and lists up to 100 tasks
of each; the count in the title is of all of them.

## When there is no list

| The widget says | Means |
|---|---|
| Choose a repository in this widget's settings | No repository is entered, or the widget is not saved yet |
| No open issue has this label | The repositories were read; put the label on an issue |
| GitHub CLI (gh) is not on the computer | Install it, then restart PhoneBox |
| Sign in on the computer: gh auth login | `gh` has no sign-in, or GitHub no longer accepts it |
| GitHub refused access to these repositories | The names are wrong, or your account can't see them |
| Repositories GitHub did not show | The same, for some of them only; the others are shown |
| GitHub did not answer | No connection, or GitHub's limit is reached. The last lists stay, and the agent tries again |

## What it reads, and what reaches the phone

- Every 3 minutes, and when you refresh the panel, only while a Task board with GitHub as its source and a repository is
  on an enabled page. One `gh api graphql` query to `github.com` serves every such widget and every phone (one more for every 40 repositories past the first 40). PhoneBox does
  not read or store a token. Repositories on GitHub Enterprise are not supported.
- The phone gets each issue's number and title, and its tasks with whether they are done. Never the rest of the issue,
  its comments or the address behind a link, nor the repository's name unless a title or task spells it out. **Titles and tasks can come from private repositories.**
- A tick sends the issue's whole text back to GitHub with that one box changed. It goes to `gh` on its standard input, not in
  its command line. The phone only names the issue and the task by an id.
- Everything stays in memory, and none of it is written to the log.
