## Summary
Briefly describe what this PR changes and why.

## Scope
- [ ] Core (`brain-backend` / `chrome-extension`)
- [ ] Setup / lifecycle scripts (`setup_*`, `START_HERE.*`, `STOP_HERE.*`)
- [ ] Optional modules (`overlay-ui` / `vision-module`)
- [ ] Tests / CI / Documentation

## Verification Checklist
- [ ] `dotnet build kazak.sln -c Release` passes with 0 warnings/errors
- [ ] `dotnet test kazak.sln -c Release --no-build` passes
- [ ] `node --check` passes for all `chrome-extension/*.js`
- [ ] `.sh` scripts use LF and pass `bash -n`; `.ps1` scripts keep UTF-8 BOM and pass AST parse
- [ ] If `overlay-ui` changed: `npm ci && npm run lint && npm run build` passes
- [ ] No runtime/build artifacts (`venv/`, `Engine/*`, `node_modules/`, `bin/`, `obj/`, `.env`) committed
