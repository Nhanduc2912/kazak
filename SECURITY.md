# Security Policy

## Local-First Architecture

`kazak` is designed to run **100% locally** on your machine:

- No board positions, user accounts, or telemetry are sent to external servers.
- Both the `brain-backend` service and the optional Windows `Kazak.Desktop` app communicate exclusively over localhost.
- During one-time setup, the setup scripts only download official `.NET 9` installers (from Microsoft) and official Stockfish binaries (from `official-stockfish/Stockfish` GitHub Releases) if they are not already installed locally.
- The local backend (`http://localhost:5000`) restricts CORS origins via `CorsOriginValidator` to `chrome-extension://`, `localhost`, `127.0.0.1`, and explicitly configured `Cors:AllowedOrigins`.

## Supported Versions

| Version | Supported |
| ------- | --------- |
| `1.x`   | Yes       |

## Reporting a Vulnerability

If you discover a security vulnerability (for example, CORS bypass, command injection in scripts/UCI handling, or unsafe process handling):

1. **Do not** open a public issue with exploit details.
2. Report it privately using GitHub Security Advisories on [Nhanduc2912/kazak](https://github.com/Nhanduc2912/kazak/security/advisories/new) or contact the maintainer directly.
3. Include steps to reproduce, affected OS/version, and any suggested mitigation.
