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

LeakFindr: Matt's personal, read-only app that pulls his bank and card transactions through a bank-data API (Teller
first, Plaid later) and shows where the money goes, above all recurring charges. One user, one machine, and it never
moves money: no payment or transfer endpoint is ever called or included.

.NET 10, with an Avalonia app and a Spectre.Console CLI over the same core, set up like NetWatchr.

Status: **checkpoint 3, the security core.** The App and the CLI are empty shells (`version` only) and nothing talks
to a provider yet. Work stops at each checkpoint until Matt approves.

1. Plan (approved)
2. Security scaffolding (done)
3. Secret store, secret-lifetime wrapper, redactor, canary tests, architecture tests; prove the certificate approach
4. Teller against the sandbox; Connect, Accounts, Sync in the CLI
5. Report, Export, Disconnect, Wipe in the CLI
6. Avalonia app
7. Plaid

## Layout

```
Src/LeakFindr.Core       pure logic, no packages or I/O: models, redactor, secret wrapper, recurring detection,
                         reports, interfaces
Src/LeakFindr.Platform   everything that touches the outside: provider HTTP, credential store, encrypted data,
                         link listener, export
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
- **Exception: Teller's client certificate** is imported once into the Windows certificate store with a
  non-exportable key, because Windows TLS does not work reliably with in-memory keys. The app never loads that key.
  RSA only: importing an EC key failed when this was tried, so one is refused with a clear message.
- **Redaction:** one redactor in Core sits before every log line, exception message and front-end model.
- **Network:** the only listener is the one-shot link listener on `127.0.0.1` with a random port. It serves one page
  (Teller Connect is a JavaScript widget), accepts one callback with a checked state value, then shuts down.
- **Data at rest:** AES-GCM, key in the credential store, under `%APPDATA%/LeakFindr`, with separate folders for
  sandbox and live.
- **Live mode** needs `--live` and refuses to start in a Claude Code session. Stores take a `RunContext`, and
  `RunContexts.Resolve` is the only way to a live one.
- **Export** is opt-in, warns that the file is unencrypted, and refuses to write inside a git repository.
- **Tests** use synthetic data only. Build token- and card-shaped values at run time so gitleaks stays strict.

## Commands

```bash
dotnet build LeakFindr.slnx
dotnet test --solution LeakFindr.slnx           # unit, canary, architecture, headless UI; uses fake entries in the
                                                # real Windows credential and certificate stores, then removes them
dotnet run --project Src/LeakFindr.Cli -- version
git config core.hooksPath .githooks             # once per clone: the gitleaks pre-commit hook
node --test .claude/hooks/guard.test.mjs        # the guard's tests
gitleaks git . --config .gitleaks.toml --redact # scan the whole history, as CI does
./scripts/check-vulnerable.sh [solution]        # fail on packages with known vulnerabilities
```

## Conventions

- This repo is public: anything committed is published. No user folders, LAN addresses, emails or real hosts.
- US English everywhere, including commit messages (`UsEnglishConventionTests`). `conventions/us-english-words.txt` is
  shared with Matt's other repos and append-only. ASCII only (`AsciiConventionTests`).
- Bash and forward slashes everywhere, including on Windows. No PowerShell.
- Few packages, pinned in `Directory.Packages.props`, checked against nuget.org before every change, on the .NET 10
  line. No telemetry or analytics, and any telemetry a framework offers is turned off
  (Avalonia's build reporting: `Directory.Build.targets`). `packages.lock.json` files are committed; CI restores
  in locked mode.
- Matt makes every commit. Stage the work and hand over one line: `git commit -m "..."`, imperative, about 50-72
  characters, no body, no trailers.
