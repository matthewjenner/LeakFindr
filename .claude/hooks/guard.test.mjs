// Run: node --test .claude/hooks/guard.test.mjs   (CI runs it too)

import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { check } from "./guard.mjs";

const DATA = ["C:\\Users\\someone\\AppData\\Roaming\\LeakFindr"];
const read = (file_path) => ({ tool_name: "Read", tool_input: { file_path } });
const bash = (command) => ({ tool_name: "Bash", tool_input: { command } });
const grep = (path, pattern = "x") => ({ tool_name: "Grep", tool_input: { path, pattern } });

const blocked = [
  read("E:\\code\\LeakFindr\\.env"),
  read("/repo/.env.local"),
  read("/repo/teller/certificate.pem"),
  read("/repo/private.key"),
  read("/repo/client.p12"),
  read("/repo/client.PFX"),
  read("/home/someone/transactions.csv"),
  read("/repo/run.log"),
  read("C:\\Users\\someone\\Documents\\MailCheck\\Your receipt (1).msg"),
  read("/home/someone/mail/backup.PST"),
  read("/home/someone/mail/mailbox.ost"),
  { tool_name: "Glob", tool_input: { pattern: "**/*.msg" } },
  bash("strings 'Your receipt.msg'"),
  bash("cp mailbox.pst /tmp/copy"),
  read("C:\\Users\\someone\\AppData\\Roaming\\LeakFindr\\Live\\data.bin"),
  read("C:/Users/someone/AppData/Local/LeakFindr/data.bin"),
  { tool_name: "Edit", tool_input: { file_path: "/repo/.env", old_string: "a", new_string: "b" } },
  { tool_name: "Glob", tool_input: { pattern: "**/*.pem" } },
  { tool_name: "Grep", tool_input: { pattern: "x", glob: "*.csv" } },
  { tool_name: "mcp__any__publish", tool_input: { files: [{ as: "a", path: "/repo/export.csv" }] } },
  grep("C:/Users/someone/AppData/Roaming"),
  grep("C:\\"),
  bash("cat .env"),
  bash("cat ~/teller/private_key.pem"),
  bash("head export.csv"),
  bash("cd $APPDATA && cat LeakFindr/Live/data.bin"),
  bash("type %APPDATA%\\LeakFindr\\data.bin"),
  bash("Get-Content $env:APPDATA\\LeakFindr\\data.bin"),
  bash("env"),
  bash("env | sort"),
  bash("cd src; env"),
  bash("printenv HOME"),
  bash("set"),
  bash("export -p"),
  bash("declare -x"),
  bash("Get-ChildItem env:"),
  bash("gci Env:\\"),
  bash("cat /proc/self/environ"),
  bash("node -e 'console.log(process.env)'"),
  bash("cmdkey /list"),
  bash("certutil -user -store My"),
  bash("ls Cert:\\CurrentUser\\My"),
  bash("security find-generic-password -s LeakFindr -w"),
  bash("gh auth token"),
  bash("dotnet run --project Src/LeakFindr.Cli -- sync --live"),
  bash("env -u CLAUDECODE dotnet run"),
  { tool_name: "Read" },
  {},
];

const allowed = [
  read("E:\\code\\LeakFindr\\Src\\LeakFindr.Core\\Secrets\\SecretBuffer.cs"),
  read("/repo/.gitignore"),
  read("/repo/Src/LeakFindr.Core/Environment.cs"),
  read("C:\\Users\\someone\\AppData\\Local\\Temp\\claude\\E--code-LeakFindr\\notes.md"),
  { tool_name: "Write", tool_input: { file_path: "/repo/.gitignore", content: ".env*\n*.pem\n*.csv" } },
  grep("/repo/Src", "\\.Key\\b"),
  grep("E:\\code\\LeakFindr"),
  bash("git log --oneline"),
  bash("git status --short"),
  bash("set -euo pipefail; dotnet build LeakFindr.slnx"),
  bash("export DOTNET_NOLOGO=1 && dotnet test"),
  bash("env DOTNET_NOLOGO=1 dotnet test"),
  bash("grep -rn 'pair.Key' Src"),
  read("/repo/Src/LeakFindr.Mail/MsgFile.cs"),
  bash("git log --format=%s | grep message"),
  bash("dotnet run --project Src/LeakFindr.Cli -- sync"),
];

for (const call of blocked)
  test(`blocks ${JSON.stringify(call)}`, () => assert.ok(check(call, DATA)));

for (const call of allowed)
  test(`allows ${JSON.stringify(call)}`, () => assert.equal(check(call, DATA), undefined));

const run = (input) => spawnSync(process.execPath, [fileURLToPath(new URL("./guard.mjs", import.meta.url))], { input });

test("exits 2 for a blocked call", () => assert.equal(run(JSON.stringify(read("/repo/.env"))).status, 2));
test("exits 2 for unreadable input", () => assert.equal(run("not json").status, 2));
test("exits 0 for an allowed call", () => assert.equal(run(JSON.stringify(read("/repo/README.md"))).status, 0));
