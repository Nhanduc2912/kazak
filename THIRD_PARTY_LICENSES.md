# Third-Party Licenses & Notices

**kazak** itself is open-source software licensed under the **MIT License** (see [`LICENSE`](./LICENSE)).

This project integrates with or depends on the following third-party open-source software components and data sources:

---

## 1. Stockfish 17 (Chess Engine — External Provisioned Binary)

- **Project**: [Stockfish](https://stockfishchess.org/) (`sf_17`)
- **License**: **GNU General Public License v3.0 (GPL-3.0)**
- **Official Releases**: <https://github.com/official-stockfish/Stockfish/releases/tag/sf_17>
- **Official Source Code**: <https://github.com/official-stockfish/Stockfish/tree/sf_17>
- **Distribution Note**:
  - Default **kazak** MIT source repositories and official GitHub Release archives do **not** bundle the Stockfish executable.
  - Instead, `setup_windows.ps1` and `setup_linux.sh` download the official Stockfish 17 binary directly from the upstream Stockfish GitHub release onto the user's local machine (with automatic AVX2 detection and non-AVX2 fallback) and place it in `brain-backend/Engine/` (or `backend/Engine/` in packaged releases).
  - `kazak` communicates with Stockfish strictly over standard UCI stdin/stdout process pipes.
  - Anyone who creates a custom redistribution bundling a Stockfish binary alongside `kazak` must comply with the **GPL-3.0** license terms for the Stockfish binary (including providing the GPL-3.0 license text and corresponding Stockfish source code or written source offer).

---

## 2. .NET 9 Runtime, ASP.NET Core & SignalR

- **Project**: [.NET / ASP.NET Core](https://github.com/dotnet/aspnetcore)
- **Copyright**: Copyright (c) .NET Foundation and Contributors
- **License**: **MIT License** (<https://github.com/dotnet/aspnetcore/blob/main/LICENSE.txt>)

## 3. Avalonia UI

- **Project**: [Avalonia](https://github.com/AvaloniaUI/Avalonia) (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Fonts.Inter`)
- **Copyright**: Copyright (c) AvaloniaUI OÜ and Contributors
- **License**: **MIT License** (<https://github.com/AvaloniaUI/Avalonia/blob/master/licence.md>)

## 4. Inter Font Family

- **Project**: [Inter](https://github.com/rsms/inter) (bundled via `Avalonia.Fonts.Inter`)
- **Copyright**: Copyright (c) 2020 The Inter Project Authors
- **License**: **SIL Open Font License 1.1 (OFL-1.1)** (<https://github.com/rsms/inter/blob/master/LICENSE.txt>)

## 5. CommunityToolkit.Mvvm

- **Project**: [.NET Community Toolkit](https://github.com/CommunityToolkit/dotnet)
- **Copyright**: Copyright (c) .NET Foundation and Contributors
- **License**: **MIT License** (<https://github.com/CommunityToolkit/dotnet/blob/main/License.md>)

## 6. ECO Chess Opening Classification Data

- **Scope**: Standard Encyclopaedia of Chess Openings (ECO A00–E99) codes, classical opening names, and public move sequences embedded in `brain-backend/Data/eco-openings.tsv`.
- **License**: **CC0 1.0 Universal (Public Domain Dedication)** — standard public chess opening nomenclature and move trees.

## 7. Test Tooling (Development / CI Only)

- **xUnit.net**: Apache License 2.0 (<https://github.com/xunit/xunit/blob/main/LICENSE>)
- **Microsoft.NET.Test.Sdk**: MIT License
