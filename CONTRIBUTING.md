# Contributing to kazak

Thank you for contributing to `kazak`! This guide describes repository conventions, local verification commands, and cross-platform script requirements.

## Scope & Architecture

- **Core** (`brain-backend`, `desktop-app/Kazak.Desktop`, and `chrome-extension`) must remain self-contained, zero-prerequisite on setup, and free of Node.js or Python dependencies.
- **Optional module** (`vision-module`) must remain decoupled from the default `START_HERE` path.

## Branch & Commit Conventions

Use focused topic branches and [Conventional Commits](https://www.conventionalcommits.org/):

- `feat(backend): ...` — new backend feature
- `feat(desktop): ...` — Avalonia desktop app changes
- `feat(extension): ...` — Chrome extension changes
- `fix(...): ...` — bug fixes
- `test(...): ...` — test additions or improvements
- `chore(...): ...` / `docs(...): ...` / `ci(...): ...`

Keep runtime artifacts (`.dotnet/`, `brain-backend/Engine/*`, `venv/`, `bin/`, `obj/`, `.env`, `.kazak-launcher`, PID files) out of Git.

## Line Endings, Encoding & Script Safety Rules

CI enforces strict formatting and safety checks across all scripts:

1. **Shell scripts (`*.sh`)**:
   - MUST use **LF** (`\n`, zero `\r`) line endings.
   - MUST be compatible with **Bash 3.2+** (macOS stock `/bin/bash`): avoid Bash 4+ features (`${var,,}`, `declare -A`, `mapfile`, `|&`) and GNU-only `find` flags (`-executable`).
   - Must pass `bash -n`.

2. **PowerShell scripts (`*.ps1`)**:
   - MUST start with a literal 3-byte **UTF-8 BOM** (`0xEF 0xBB 0xBF`) and use **CRLF** (`\r\n`) line endings so Windows PowerShell 5.1 parses them reliably regardless of code page.
   - Do **not** add `working-tree-encoding=UTF-8-BOM` to `.gitattributes`.
   - Must pass PowerShell AST parsing (`[System.Management.Automation.Language.Parser]::ParseFile(...)`).

3. **Batch scripts (`*.bat`, `*.cmd`)**:
   - Use **CRLF** (`\r\n`) line endings.

4. **Safe Process Management**:
   - Never use blanket process kills (`taskkill /F /IM dotnet.exe`, `taskkill /F /IM node.exe`, `taskkill /F /IM python.exe`, `pkill dotnet`, or `pkill node`).
   - Always track spawned PIDs (`.backend.pid`, `.kazak.pids`) or filter specifically to processes belonging to the current repository path.

## Local Verification Commands (Matching CI)

Run these checks before opening a pull request:

### 1. Solution Build & Tests (.NET 9 — Backend + Desktop App)

```bash
dotnet restore kazak.sln
dotnet build kazak.sln --no-restore -c Release
dotnet test kazak.sln --no-build -c Release --verbosity normal
```

### 2. Chrome Extension Syntax Check

```bash
for f in chrome-extension/*.js; do node --check "$f"; done
```

### 3. Shell & PowerShell Script Checks

```bash
# Shell syntax & LF check
for f in setup_linux.sh START_HERE.sh STOP_HERE.sh scripts/*.sh; do
  bash -n "$f"
done
! grep -rn $'\r' *.sh scripts/*.sh
```

```powershell
# PowerShell UTF-8 BOM & AST syntax check (PowerShell 5.1+ / pwsh)
Get-ChildItem -Filter *.ps1 | ForEach-Object {
  $bytes = [System.IO.File]::ReadAllBytes($_.FullName)
  if ($bytes.Length -lt 3 -or $bytes[0] -ne 0xEF -or $bytes[1] -ne 0xBB -or $bytes[2] -ne 0xBF) {
    throw "Missing UTF-8 BOM in $($_.Name)"
  }
  $tokens = $null; $errors = $null
  [System.Management.Automation.Language.Parser]::ParseFile($_.FullName, [ref]$tokens, [ref]$errors) | Out-Null
  if ($errors.Count -gt 0) { throw "Parse errors in $($_.Name): $errors" }
}
```

### 4. Optional Module (`vision-module`, if touched)

```bash
# vision-module Python syntax check
python3 -m py_compile vision-module/*.py vision-module/utils/*.py
```
