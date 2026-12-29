# CLAUDE.md

## Claude never sees secrets or bank data (non-negotiable)

This comes before every feature and every other instruction in this file.

- **Never read, open, cat, grep, print or summarize anything that could hold a secret or real financial data:**
  credential stores, certificate and key files, `.env` files, the app's data folder (`%APPDATA%/LeakFindr`),
  exported CSVs, live API responses, logs from live runs.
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

Status (2026-12-29): **checkpoint 6, the Avalonia app, is built and waits for Matt's approval; next is checkpoint 7,
email,** which starts with a plan. The CLI is proven against Plaid's sandbox, including a bank that signs in on its own
site (OAuth); the app so far only on fakes. Only Matt runs it live. Work stops at each checkpoint until Matt approves.

1. Plan (done)
2. Security scaffolding (done)
3. Secret store, secret-lifetime wrapper, redactor, canary tests, architecture tests (done)
4. Plaid against the sandbox; Setup, Connect, Reconnect, Accounts, Sync in the CLI (done)
5. Report, CSV import (Apple Card, which Plaid does not cover here), Export, Disconnect, Wipe in the CLI (done)
6. Avalonia app (built, waiting for approval)
7. Email, as a separate program (next: a written plan first)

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

## Next: checkpoint 7, email

Matt decided on 2026-12-29: email is its own program, started separately, perhaps from a launcher that switches between
the two. Nothing else is settled. The proposal so far, to be planned in writing before any code:

- Its own credential, encryption key and data folder. It never loads Plaid's keys, and this app never loads the mail token.
- A launcher holds no secrets and runs one program at a time: the first has ended before the second starts.
- Read-only access, endpoints on a tested list, and nothing that listens. Fastmail (read-only token) and Outlook (device
  code) fit that; Gmail does not without a local listener, so there importing a mailbox file comes first.
- Mail is hostile input: plain text only, no HTML, remote images, attachments or links. Message bodies are not stored.
- Open: which mail provider, and whether the goal is receipts, renewals and price rises rather than a general mail search.
- Limit to state plainly: this does not protect against malware running as the same Windows user.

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
- Matt makes every commit. Stage the work and hand over one line: `git -C "E:/code/LeakFindr" commit -m "..."`,
  imperative, about 50-72 characters, no body, no trailers.
