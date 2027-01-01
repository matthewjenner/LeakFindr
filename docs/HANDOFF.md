# Handoff, 2027-01-01

Where things stood when the project moved to a new folder. `CLAUDE.md` has the lasting rules and how everything is built;
this has what is open. This repository is public, so what is private is only named here, not told.

## Open bugs

- [ ] **CI still fails: one of the three `MailSandboxTests`, and its cause is not known.** Stopped after two attempts, for a fresh session. Don't skip or weaken the test.
  - Attempt 1 (`443290e`) worked for two of the three: a sandbox on GitHub's runner may not open `NUL`, so `cmd` skipped every command. The output now goes to a file.
  - Left: `InTheSandboxOnlyTheFolderCanBeReadAndOnlyTheSettingsChanged`. On the runner (Windows Server 2025, build 26100) the sandbox reads `a.txt` and writes to
    the settings, but cannot read `late.txt`, which was moved into the mail folder after the folder got its access. It passes on Matt's PC.
  - Attempt 2 (`2b842f7`) did not help: same failure. The guess was that Windows does not pass a folder's unchanged rights on, so `MailSandbox.Allow` now gives
    them to each file that lacks them (`InheritAgain`). Leaving out Windows' own step on Matt's PC gave the same failure and this cured it, but the runner differs.
    So whether `InheritAgain` is needed at all is open: take it out again if the real cause makes it pointless.
  - Not checked: `InheritAgain` ignores a refusal without a word, and skips a file that is cut off from its folder's rights. Either could be what happens there.
  - Next: no third guess. First have the test say, when it fails, what rights `late.txt` has before and after `Prepare`, whether it is cut off, and what `type`
    answered (`output.txt` is overwritten by each command, so keep that line's own). One push then shows the cause.

Done on 2027-01-01: the build queue rule in `ci.yml` (a running build is never stopped for a newer one), and the MIT license with notices, which the build puts
next to every program (`Notices.targets`). The old repository address was nowhere in the files, so nothing had to change for the move to `Odd-Acre-Studios/LeakFindr`.

Later, only when Matt says so:

- [ ] Build queue, second half: a build that only waits for a free runner isn't replaced by GitHub. Runewire has a first step that fixes this; copy it from there.
- [ ] The shared app standard: everything in `~/.claude/stack/avalonia.md` that this app doesn't do yet. It waits for `avalonia-template`. Findings per app are in
  `E:/code/tools/standards-report/notes` (`avalonia-ui.md`, `avalonia-engineering.md`). Where its `REPORT.md` and `DECISIONS.md` disagree, `DECISIONS.md` wins.

For Matt to decide:

- [ ] Delete `LeakFindr-claude-code-prompt.md`? See the end of this file.
- [ ] The plan for unsubscribing, below, waits for a yes and for the six count lines from the Junk page. He gave the first line; its numbers are kept out of this public file.

## Where it stands

Checkpoints 1 to 7 are done, committed and pushed (`4556e23`). No code is half done. One feature is planned but **not
approved**: telling senders of junk to stop.

Done for it, in the mail program:

- The Junk page says for each sender how it can be told to stop (`UnsubscribeBy`): one click, web page, mail, a link in
  the text only, or no way.
- Checkboxes for the first three. Ticks are in memory only, and lead to nothing yet. Suspicious senders have no box.
- Six lines of counts, safe to share: senders and messages of the last 3 months for each way.
- The `Period` filter, which starts at the last 3 years.

Next steps, in order:

1. Ask Matt for the six count lines of the new version. Before the filter and the stricter check, one click covered about
   3 in 10 senders, not most of them. How many recent messages each way accounts for decides what is worth building.
2. Matt then chooses: the sending program first, or buttons that open the web page or a mail for each sender.
3. Nothing of either is built before Matt approves it.

### The plan for the sending program

Proposed to Matt, who answered with the counts and the wish for a filter by date, not with a yes.

1. In Mail, "Save my picks" writes a short-lived file: name, domain and one-click address of each ticked sender. Today the
   address is thrown away after reading (`MailHeaders.UnsubscribeBy`), so it would have to be kept.
2. After Mail is closed, the launcher offers "Unsubscribe from N senders" and starts a separate program for it.
3. That one lists every sender and the server it would contact. Nothing goes out before a yes, and each can be unticked.
4. It sends one request at a time and shows accepted, refused or no answer. Accepted does not prove that the mail stops.
5. The file is deleted at the end or on cancel, and after a crash by the launcher's next start.

Its limits:

- Its own AppContainer with the internet capability only, which can read the picks file and no mail or bank data. That
  this also keeps it off the home network is expected, and has to be proven by a test.
- RFC 8058 to the letter: an HTTPS POST of `List-Unsubscribe=One-Click`, no cookies, no sign-in, no redirects, no retries.
- Tested against a fake server only. Matt does the first real run, with one sender.
- Not a script with the addresses pasted in, which was Matt's first idea: strangers wrote them, and could run commands.
- It changes two rules in `CLAUDE.md` (no network code on the mail side, nothing from the mail is stored). That needs
  Matt's yes to exactly that. The mail window itself stays without network.

Later, if wanted: a flag for senders that keep writing, which means remembering their domain and the date.

## Decisions that were not written down

- Matt cares about the last 3 years of mail, hence where the filter starts. One choice holds for all three lists.
- Waiting is fine, a window that freezes is not. A spinner shows when something takes a moment.
- Mail is read where Outlook keeps it. Matt does not want to make copies or exports, and wants all of it read, not a part.
- What does not change is asked once and kept in the settings.
- The icon is the "repeating leak", the same in all three programs.
- A hidden tick does not count, so that nobody is unsubscribed from unseen. (Claude's choice; Matt did not object.)

## Tried and failed

- Lists that make every row at once: 3,000 rows froze the window for up to 3 seconds. Hence `LongList`.
- Setting file access and starting programs on the launcher's window thread. Now done away from it.
- Counting one click from the two headers and the sender check alone. RFC 8058 also wants a valid signature over both.
- `UriHostNameType.Dns` in the mail code: the architecture test takes the word for network access. Name what is left out.
- Tests that click after one drawn frame: now and then the row was not there yet. `MailHarness.Click` waits for it.
- Git commands for Matt with `"...!..."` in double quotes: Git Bash expands the `!`. Use single quotes.
- Teller, the first bank-data provider, shut down. That is why it is Plaid.

## Known bugs and doubts

- One window test in 24 runs failed once with a null reference inside Avalonia (`AvaloniaObject.get_Dispatcher`, while a
  window was being taken down), in `WithoutAnAddressTheAccountsPageSaysWhatToDo`. Not explained. Repeat the window tests.
- Test runs before 2026-12-30 now and then crashed inside the .NET runtime, each time somewhere else. If that still
  happens, treat it as a new problem.
- The counts say "1 senders" and "1 messages".
- `CardStatement` has not met a real Apple export (see `CLAUDE.md`).
- The bank app has run on fakes only, as far as Claude knows. How far Matt's live use has come is not known here: ask.
- The two `PlaidSandboxTests` are skipped until Matt stores the sandbox keys again with `setup`.
- Not confirmed by Matt: how many real messages could not be read, and that the freezing is gone on the real mailboxes.

## Outside this folder

Needed:

- `%APPDATA%/LeakFindr`: the encrypted bank data. Its key, Plaid's keys and the access tokens are in Windows Credential
  Manager. **Losing a token wastes one of ten connections.** None of it depends on where the project is.
- `%APPDATA%/LeakFindrMail` and `%APPDATA%/LeakFindrLauncher`: the settings of the mail program and the launcher.
- The AppContainer profile `LeakFindr.Mail`, and its right to read the chosen mailbox files in Outlook's folder
  (`%LOCALAPPDATA%/Microsoft/Outlook`). The launcher gives the access again at each start, also to its new folder.
- `%USERPROFILE%/.claude/CLAUDE.md` and `%USERPROFILE%/.claude/stack/dotnet.md`: Matt's rules, and where the look is from.
- `%USERPROFILE%/.claude/projects/E--code-LeakFindr/memory`: Claude's notes, with what is too private for here. It goes by
  the old folder, so **a session in the new folder does not see it** until the folder is copied to the new name.
- Tools on the PATH: the .NET SDK (`global.json`), Node for the guard, gitleaks, Git Bash.
- On GitHub: `.github/workflows/ci.yml` runs there.

Only as a model, not needed to build: `E:/code/apps/NetWatchr`.

In `E:/code/scratch`: none. Nothing in this project refers to it, and nothing in it is recognized as from here.

Can go: what Claude's sessions left in the Windows temp folder (test output and screens with made-up data).

To do again after the move: a taskbar pin or shortcut to a program in the old folder's `bin` still starts the old copy.

## What a fresh clone does not have

- Ignored files that matter: none. Only `bin`, `obj` and an empty `TestResults` are ignored here.
- Local settings: `git config core.hooksPath .githooks`, once per clone. Without it nothing scans for secrets on a commit.
- Stashes: none. Local branches other than `main`: none. Other worktrees: none.
- Untracked: `LeakFindr-claude-code-prompt.md`, Matt's first prompt for this project. It has no private details, but it is
  out of date (Teller, a local listener, another order of checkpoints) and `CLAUDE.md` replaces it.
