# Contributing to FreeX

Thanks for helping. FreeX is a spreadsheet app with a Windows (WPF) host and a cross-platform
(Avalonia) host for macOS and Linux; FreeW and FreeP share the same `shared/` tier in this
repository.

## Reporting problems

- Bugs and feedback: open an issue with the **User test report** or **Feedback** form, which asks
  for the app, version, platform and reproduction steps.
- Security problems: do not open a public issue; follow [SECURITY.md](SECURITY.md).
- Never attach workbooks that contain personal or confidential data.

## Building

Install the .NET SDK pinned in `global.json` (10.0.400), then:

```powershell
dotnet build FreeX.slnx --configuration Release
```

On Linux and macOS the portable projects (`FreeX.Core.*`, the Avalonia host and their tests) build
directly; the WPF projects need Windows (or `-p:EnableWindowsTargeting=true` to compile only).
Run focused tests for what you changed, for example
`dotnet test tests/FreeX.Core.Formula.Tests`, rather than the whole solution.

## Pull requests

- Branch from the latest `main` and keep each pull request to one change.
- Run `pwsh -NoProfile -File tools/Test-RepositoryPreflight.ps1 -Mode Static` before pushing; it
  checks workflow policy, local-only paths and generated docs.
- Add or update tests with behaviour changes. New UI strings go into every `.resx` culture file.
- Do not commit screenshots, parity reports, machine-specific paths, or files with personal
  metadata (see "Local-Only Content" in [AGENTS.md](AGENTS.md)).
- GitHub Actions are manual-only; a maintainer dispatches CI for your pull request.

## Licensing of contributions

FreeX is licensed under the [Apache License, Version 2.0](LICENSE). As section 5 of that license
says, any contribution you submit is provided under the same license, and you confirm you have the
right to submit it. Third-party code or assets must come with a license compatible with
Apache-2.0 and be added to [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
