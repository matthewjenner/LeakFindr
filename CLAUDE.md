# CLAUDE.md

## Claude never sees secrets or bank data (non-negotiable)

This comes before every feature and every other instruction in this file.

- **Never read, open, cat, grep, print or summarize anything that could hold a secret, real financial data or mail:**
  credential stores, certificate and key files, `.env` files, the app's data folder (`%APPDATA%/LeakFindr`),
  exported CSVs, saved mail and the folders it is in, live API responses, logs from live runs.
- **Never run anything that uses real secrets or reaches live accounts,** and never take a screenshot of the app
  showing live data. Matt runs those. Work only against the provider sandbox and synthetic fixtures.
- To debug a live run, ask Matt for the **sanitized** CLI output. The app's redaction must make it safe to share.
- `.claude/settings.json` (deny rules) and `.claude/hooks/guard.mjs` (a hook on every tool call) enforce this, but
  they only match text: a script or a test that opens such a file would get past them. The rule holds anyway.
- If the guard blocks a call, stop. Never work around it, and never weaken it, the deny rules, `.gitleaks.toml` or
  the pre-commit hook to get something through. Changing them is its own reviewed change.
- Create and change source files with the Write and Edit tools, not through shell commands: the guard checks all the
  text of a command, so code that merely names a credential API is blocked there. For Write and Edit it checks which
  file is touched. This is only for source code; a block on anything else still means stop and ask Matt.

## What this is

LeakFindr: Matt's personal, read-only app that pulls bank and card transactions through Plaid and shows where the
money goes, above all recurring charges. One user, one machine, and it never moves money: no payment or transfer
endpoint is ever called or included. (The original plan was Teller, which withdrew its API in 2026.)

.NET 10, with an Avalonia app and a Spectre.Console CLI over the same core, set up like NetWatchr.

Status (2027-01-01): **checkpoints 1 to 7 are done.** What is open, above all a plan for unsubscribing that Matt has not
approved yet, is in `docs/HANDOFF.md`. The CLI is proven against Plaid's
sandbox, including a bank that signs in on its own site (OAuth); the bank app so far only on fakes; the mail program, in
its Windows sandbox, on Matt's real mail. Only Matt runs them live. New work stops at each checkpoint until Matt approves.

1. Plan (done)
2. Security scaffolding (done)
3. Secret store, secret-lifetime wrapper, redactor, canary tests, architecture tests (done)
4. Plaid against the sandbox; Setup, Connect, Reconnect, Accounts, Sync in the CLI (done)
5. Report, CSV import (Apple Card, which Plaid does not cover here), Export, Disconnect, Wipe in the CLI (done)
6. Avalonia app (done)
7. Email, as a separate program in a Windows sandbox, and a launcher for both (done)

## The app

- The same `AppServices` as the CLI, from `AppServicesFactory.Open(live)`. A calculation, a rule or wording that both
  front ends need goes into Core (`ReportText`, `Removed.Describe`).
- It always opens in the sandbox. "Use my real accounts" switches to live and replaces every page, so nothing crosses over.
- `Desk` runs one thing at a time and is the only way to run anything: it redacts every error. While `KeepAsync` runs,
  `Desk.Protect` keeps the window from closing, since that could waste a connection.
- Whatever costs or deletes something asks through `Question`. Enter never agrees to one: no default button.
- The key boxes in `SettingsView` are not bound, on purpose. Their text goes to `SetupService.Save` and they are cleared.
- Look: "Darkroom", from `~/.claude/stack/dotnet.md`, but with Windows' own fonts. A new package (Inter is one) needs
  Matt's approval and a change to the approved list in `ArchitectureTests`; Space Grotesk's license names a web host that
  `.gitleaks.toml` does not allow.
- Not from the stack defaults, on purpose: no `AvaloniaUI.DiagnosticsSupport` and no `LogToTrace`, since both can show
  bound values; no Velopack.
- Tests click through the real window (`UiHarness`) on `FakeWorld`; `AssertNoCanary` reads the screen and every view model.
  `LEAKFINDR_SHOTS=<folder>` makes them draw the screens with made-up data.

## The mail program

A separate program, run once in a while, that reads the mailboxes classic Outlook keeps on this PC (`.ost`, `.pst`) where
they are, with Outlook closed, or a folder with messages saved from it (`.msg`). It answers three questions:

1. **Subscriptions to cancel:** price, rhythm, last mail, next renewal, and why it was flagged.
2. **Junk to stop:** bulk senders, by how much they send, and whether they offer a way to unsubscribe.
3. **Accounts to move:** services that write to an old address and look like an account there. Matt enters the
   old address once in the window's settings; it is never written in this repository.

Rules:

- It has no sign-in, no network code and no provider's code. Settings are stored, since Matt does not want to type them
  every time (`MailSettingsStore`; the guard covers both places): the old address, how the lists are sorted and the period by the mail
  program, in `%APPDATA%/LeakFindrMail`, and what to read by the launcher, in `%APPDATA%/LeakFindrLauncher`. Nothing from the mail is
  stored: results are gone when it closes.
- The mail window runs only in a Windows AppContainer without capabilities, which the launcher starts (`MailSandbox`): no
  network, and no files but the chosen mail (reading) and its own settings. Outside one it refuses to work. Never add
  a capability, and never fall back to starting it without the sandbox.
- Of Outlook's folder, it gets access to the ticked mailbox files only, never to the folder.
- The sandboxed program can change its own settings, so the launcher never takes what to read from there once it has
  saved its own: it gives access to that (`MailAccess`).
- It opens the mail for reading only, and never loads anything of the bank app's.
- Mail is hostile input: plain text only, no HTML, remote images or attachments, and no link can be clicked. A sender that
  fails email authentication is marked as suspicious, since fake renewal notices are a common scam.
- The launcher holds no secrets and runs one program at a time: the first has ended before the second starts.
- The program does the finding; Matt does the canceling, unsubscribing and moving.
- Limit to state plainly: none of this protects against malware running as the same Windows user.

How it is built:

- `leakfindr-mail-cli [folder]` prints counts that are safe to share. `--show` adds the three lists, `--mail` lists every
  message; both are for Matt only. It uses the saved settings, and asks for the address when there is none (it is not
  an argument: a shell keeps those). It is for trying things out, and is not sandboxed.
- `leakfindr-mail-cli --check-outlook [folder]` says whether Outlook's mailbox files can be read: format and counts, safe
  to share. `MadeUpMailbox` follows the same description as the reader (`MailboxFile`, `MailboxHeap`, `MailboxProperties`),
  so only Matt's run on real files can prove the layout. His are format 36, not encoded; an encoded file is refused.
- From a mailbox, only mail is read (`IPM.Note`), and not from deleted, junk, sent and draft folders, which are known by
  their English names (`MailboxFile.LeftOut`). Copies count once, by Message-ID and sender.
- The launcher references neither program: the build puts each in its own folder next to it. It starts one only when
  neither is running, whoever started it. `MailSandboxTests` run a real sandbox, next to the same script without one.
- `Src/Shared` holds the look (Darkroom) and the icon, compiled into each program by `LeakFindrDarkroom` in its project file.
- `Findings.From` makes the lists from `Wording`, which reads English only. What a body says counts for less than a
  subject, since advertising is full of "renews" and "your account".
- Waiting is fine for Matt, a window that freezes is not. Both stay responsive: lists make only the rows in view (`LongList`), and the launcher does Windows' work (access,
  starting) away from its window's thread, one thing at a time. A `spinner` shows while something takes a moment.
- `Orders` has the ways to sort each list. Accounts are sorted within their priority only.
- `Period` hides senders whose last mail is older, in all three lists. It starts at 3 years, which is what Matt cares about. Each page says how many, and hidden ticks do not count.
- `UnsubscribeBy` says how a sender can be told to stop, from the standard headers. One click (RFC 8058) counts only when the
  sender check passed and a valid signature covers both headers. The address itself is not kept, ticks in Junk are in memory only, and nothing is sent.
- `Sender` tells services apart. Mail that failed the sender check is never mixed with the real sender's.
- `MailFolder` refuses to read in a Claude Code session, as live mode does. Tests use `MadeUpMessage`, written by Windows'
  own code for the format, so the reader is not tested against our own idea of it.
- `CompoundFile` checks every number in a file before using it. Keep it so: the files come from strangers.

Still open: `CardStatement` was written from memory of Apple's CSV format and has not met a real export. Ask Matt for
the header line only, never a row.

## Plaid's ten connections (do not waste one)

Plaid's trial allows **10 live connections ("Items") in total, ever**. Removing one does not give it back.

- An access token is what counts, so only `ConnectService.KeepAsync` uses one up. It runs after Matt has seen what was
  linked and confirmed, and only once storing the result is known to work.
- A login at an institution that is already connected is refused, unless `--second-login` says it is on purpose.
- An expired connection is renewed with `reconnect` (Plaid's update mode), never by connecting again.
- `days_requested` is 730 from the start: it cannot be raised later without a new connection.
- `TrialBudget` counts before the exchange, and gives back only when Plaid clearly refused. Plaid's dashboard has the
  true number: `connections --live --used N` corrects ours. The count must survive Disconnect and Wipe.
- A stored token with no connection on file (a crash) is adopted by the next sync, not linked again.
- Try every linking change in the sandbox first. The sandbox is unlimited and is not counted.
- Only the endpoints listed in `ArchitectureTests` are called. Others can cost money (balance refresh, recurring).

## Reports

- Amounts follow Plaid: positive is money out. Imports are converted to that.
- Transfers between own accounts and card payments are not spending (`Spending.IsMovement`), or the same money would
  count twice. The report says how much it left out.
- Recurring charges are looked for in everything on file (`RecurringDetector`): one merchant, similar amounts, a steady
  rhythm. Bills whose amount varies count when they come like clockwork.
- Redact text before changing it in any other way (case, trimming words): changed text can slip past the redactor.
- Imports (`CardStatement`) find columns by name and take the sign from the Type column. A file that does not fit is
  refused whole, and errors name the row but never quote it. Importing overlapping files adds nothing twice.
- Removal order is always: revoke at Plaid, then the token, then the data. What cannot be revoked is kept.

## Layout

```
Src/LeakFindr.Core       pure logic, no packages or I/O: models, redactor, secret wrapper, recurring detection,
                         reports, interfaces
Src/LeakFindr.Platform   everything that touches the outside: Plaid's HTTP API, credential store, encrypted data,
                         opening the browser, import, export
Src/LeakFindr.App        Avalonia, thin   -> LeakFindr.exe
Src/LeakFindr.Cli        Spectre, thin    -> leakfindr-cli.exe
Src/LeakFindr.Mail       the mail program's logic: no packages, no network, no reference to the bank app
Src/LeakFindr.Mail.Cli   tries the mail reader on a folder -> leakfindr-mail-cli.exe
Src/LeakFindr.Mail.App   the mail window  -> LeakFindrMail.exe
Src/LeakFindr.Launcher   starts the bank app or the mail program -> LeakFindrLauncher.exe
Src/Shared               the look of all three windows
Tests/<project>.Tests    one test project per Src project
scripts/                 bash only, also on Windows
```

Core and Platform together are the shared core. **All logic lives there.** The App and the CLI collect input, call
a service and show the result: no HTTP, credential store, crypto, data-folder access or calculations. They receive
display-ready, redacted models, never raw provider responses, tokens or full account numbers. Architecture tests
enforce this.

## Security design

- **Secrets** live only in the OS credential store (Windows Credential Manager; macOS Keychain later, behind the
  same interface). Never in files, `appsettings`, user-secrets, environment variables or command-line arguments.
- **In memory,** load a secret only when it is needed, through the one disposable wrapper that zeroes it. Keep any
  forced `string` as short-lived as possible and document it. No caching, no static fields.
  Plaid's keys and tokens go into request bodies, and come out of answers, as bytes. The exception is the CLI's masked
  prompt, which gives a string.
- **Redaction:** one redactor in Core sits before every log line, exception message and front-end model. Of Plaid's
  errors only the code is passed on.
- **Network:** nothing listens, ever. Linking uses Plaid's Hosted Link: the browser opens Plaid's own page and the app
  asks Plaid for the outcome. Only `https://*.plaid.com` pages are opened.
- **Data at rest:** AES-GCM, key in the credential store, under `%APPDATA%/LeakFindr`, with separate folders for
  sandbox and live.
- **Live mode** needs `--live` and refuses to start in a Claude Code session. Stores take a `RunContext`, and
  `RunContexts.Resolve` is the only way to a live one.
- **Export** is opt-in, warns that the file is unencrypted, and refuses to write inside a git repository.
- **Tests** use synthetic data only. Build token- and card-shaped values at run time so gitleaks stays strict.

## Commands

```bash
dotnet build LeakFindr.slnx
dotnet test --solution LeakFindr.slnx           # unit, canary, architecture, headless UI; puts fake entries in the real
                                                # Windows credential store and removes them. PlaidSandboxTests run once
                                                # sandbox keys are stored, and are skipped until then
dotnet run --project Src/LeakFindr.Cli -- <command>   # --help lists them
                                                # the sandbox, unless Matt adds the live option
dotnet run --project Src/LeakFindr.Launcher     # both windows; Matt runs it, as the mail one reads real mail
git config core.hooksPath .githooks             # once per clone: the gitleaks pre-commit hook
node --test .claude/hooks/guard.test.mjs        # the guard's tests
gitleaks git . --config .gitleaks.toml --redact # scan the whole history, as CI does
./scripts/check-vulnerable.sh [solution]        # fail on packages with known vulnerabilities
```

## Gotchas

- Plaid can report `HISTORICAL_UPDATE_COMPLETE` a moment before it hands out the first transactions, with an empty cursor.
  A login is ready only with both. This showed in about one sandbox run in five: repeat those tests before trusting them.
- Data synced by an older version lacks fields added since (such as `DetailedCategory`). `sync --all` reads everything
  again, at no cost.
- `wipe` in the sandbox deletes the sandbox keys too, and `PlaidSandboxTests` are then skipped, not failed. Matt stores
  the keys again with `setup`.
- The CLI parses strictly on purpose: Spectre otherwise ignores unknown options, such as a mistyped `--live`.
- Write non-ASCII characters as a number, `(char)0xFEFF`: escapes can arrive in the file as the character itself.
- `DirectoryInfo.ResolveLinkTarget` throws on a drive's root.

## Conventions

- This repo is public: anything committed is published. No user folders, LAN addresses, emails or real hosts.
- US English everywhere, including commit messages (`UsEnglishConventionTests`). `conventions/us-english-words.txt` is
  shared with Matt's other repos and append-only. ASCII only (`AsciiConventionTests`).
- Bash and forward slashes everywhere, including on Windows. No PowerShell.
- Few packages, pinned in `Directory.Packages.props`, checked against nuget.org before every change, on the .NET 10
  line. No telemetry or analytics, and any telemetry a framework offers is turned off
  (Avalonia's build reporting: `Directory.Build.targets`). `packages.lock.json` files are committed; CI restores
  in locked mode.
- MIT, Odd Acre Studios. A new package goes into `THIRD-PARTY-NOTICES.md` (`ArchitectureTests`); `Notices.targets` copies its own notices.
- Matt makes every commit. Stage the work and hand over one line: `git -C "E:/code/apps/LeakFindr" commit -m "..."`,
  imperative, about 50-72 characters, no body, no trailers.
