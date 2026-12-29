// Claude Code PreToolUse hook: keeps Claude away from secrets, real bank data and mail.
//
// Every tool call arrives as JSON on stdin. Exit 2 blocks the call and shows stderr to Claude; exit 0 lets
// it continue to the normal permission checks. Anything unexpected blocks (settings.json also turns a
// missing node or a crash into exit 2).
//
// This matches text, so it is a backstop and not a sandbox: a program Claude runs could still open these
// files. Never widen an exception to get one call through. Tests: guard.test.mjs, next to this file.

import { pathToFileURL } from "node:url";

// Files that may hold a secret, bank data, mail, or the log of a live run.
const SENSITIVE_FILES = [
  [/(^|[^a-z0-9_])\.env(?![a-z0-9_])/i, "a .env file"],
  [/\.(pem|p12|pfx|p8|cer|crt|der)(?![a-z0-9_])/i, "a certificate or key file"],
  // Not case-insensitive: C# is full of pair.Key.
  [/\.(key|KEY)(?![A-Za-z0-9_(])/, "a key file"],
  [/\.csv(?![a-z0-9_])/i, "a CSV file (exports hold real transactions)"],
  [/\.log(?![a-z0-9_(])/i, "a log file (it may come from a live run)"],
  [/\.(msg|pst|ost)(?![a-z0-9_(])/i, "saved mail"],
];

// Places that hold secrets or the app's data.
const SENSITIVE_PLACES = [
  [/appdata[\\/]+(roaming|local)[\\/]+leakfindr/i, "LeakFindr's data folder"],
  [/(application support|\.local[\\/]+share|\.config)[\\/]+leakfindr/i, "LeakFindr's data folder"],
  [/microsoft[\\/]+(credentials|protect|crypto|vault|systemcertificates)/i, "a Windows credential store"],
  [/library[\\/]+keychains/i, "the macOS Keychain"],
  [/\bcert:/i, "the Windows certificate store"],
];

const SENSITIVE_COMMANDS = [
  // The roaming folder as a whole: "cd $APPDATA && cat LeakFindr/..." must not slip past the path rules.
  [/appdata[\\/]+roaming|[$%{:]appdata\b/i, "the roaming app-data folder"],
  [/\b(cmdkey|vaultcmd|certutil|secret-tool)\b/i, "a credential store tool"],
  [/\bsecurity\s+(find-|dump-|export|unlock-)/i, "the macOS Keychain"],
  [/\b(CredRead|CredEnumerate|CryptUnprotectData|Get-StoredCredential|PasswordVault)/i, "a credential store API"],
  [/\bProtectedData\b.*\bUnprotect\b/i, "a credential store API"],
  [/\bgit\s+credential\b|\bgh\s+auth\s+token\b/i, "stored Git credentials"],
  [/\bprintenv\b/i, "a command that prints environment variables"],
  [/(^|[;&|(`\n]\s*)(env|set|export|export\s+-p|declare\s+-[xp]+|typeset\s+-x)\s*($|[;&|)>`\n])/, "a command that prints environment variables"],
  [/\benv:(\*|[\\/]|\s|["']|$|[;|)])/i, "a command that prints environment variables"],
  [/[\\/]proc[\\/][^\s]*environ/i, "a command that prints environment variables"],
  [/\bGetEnvironmentVariables\b|\bos\.environ\s*\)|\bprocess\.env\s*\)/, "a command that prints environment variables"],
  [/(^|\s)--live\b/i, "live mode (only Matt runs LeakFindr against real accounts)"],
  [/\bCLAUDECODE\b/, "the variable that keeps live mode off in Claude sessions"],
];

const PATH_KEYS = new Set(["file_path", "notebook_path", "path", "glob"]);

function firstMatch(text, rules) {
  return rules.find(([pattern]) => pattern.test(text))?.[1];
}

// Every path and command in the input, however deeply a tool nests them.
function* fields(value, key) {
  if (typeof value === "string") yield [key, value];
  else if (Array.isArray(value)) for (const item of value) yield* fields(item, key);
  else if (value && typeof value === "object") for (const [k, v] of Object.entries(value)) yield* fields(v, k);
}

const normalize = (path) => path.replace(/[\\/]+/g, "/").replace(/\/$/, "").toLowerCase();

// A search started above the data folder would walk into it.
function contains(path, dataFolders) {
  const root = normalize(path);
  return dataFolders.some((folder) => normalize(folder).startsWith(root + "/"));
}

/** Returns why the call is blocked, or undefined if it may continue. */
export function check({ tool_name: tool, tool_input: input }, dataFolders = []) {
  if (typeof tool !== "string" || !input || typeof input !== "object") return "a tool call the guard cannot read";
  for (const [key, text] of fields(input, "")) {
    const isPath = PATH_KEYS.has(key) || (tool === "Glob" && key === "pattern");
    const isCommand = key === "command";
    if (!isPath && !isCommand) continue;
    const reason = firstMatch(text, SENSITIVE_FILES) ?? firstMatch(text, SENSITIVE_PLACES)
      ?? (isCommand ? firstMatch(text, SENSITIVE_COMMANDS) : undefined);
    if (reason) return reason;
    if ((tool === "Grep" || tool === "Glob") && key === "path" && contains(text, dataFolders))
      return "a search that would include LeakFindr's data folder";
  }
  return undefined;
}

function localDataFolders() {
  return [process.env.APPDATA, process.env.LOCALAPPDATA].filter(Boolean).map((folder) => `${folder}/LeakFindr`);
}

async function main() {
  let json = "";
  for await (const chunk of process.stdin) json += chunk;
  const reason = check(JSON.parse(json), localDataFolders());
  if (!reason) return;
  console.error(`Blocked by LeakFindr's guard: this touches ${reason}. Do not work around it; ask Matt for sanitized output.`);
  process.exitCode = 2;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main().catch((error) => {
    console.error(`LeakFindr's guard failed, so the call is blocked: ${error.message}`);
    process.exitCode = 2;
  });
}
