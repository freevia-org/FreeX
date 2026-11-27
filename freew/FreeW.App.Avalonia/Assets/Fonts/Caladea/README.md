# Caladea document fallback assets

These four unchanged Caladea 1.002 fonts come from the original Crosextra 20130214
archive distributed by LibreOffice. `UPSTREAM.json` pins the archive URL and SHA-256,
the exact LibreOffice metadata commit, original archive members and font hashes.
The font binaries identify Apache License 2.0 and Copyright (c) 2012 Huerta Tipografia.
The archive contains no standalone license or NOTICE; `LICENSE-2.0.txt` supplies the
exact license from Apache's official website. The same license is available offline
in the product license text and `docs/legal/licenses/Caladea-Apache-2.0.txt`.

FreeW tries installed Cambria first and uses bundled Caladea only for that exact
missing document family, followed by Avalonia's `$Default` token to retain the
platform-default glyph fallback outside Caladea's coverage. It does not rename
source fonts, install system fonts,
change the global UI font, or substitute Cambria Math or explicit family chains.
All four faces are included to retain real bold and italic styles.

This is the legacy Crosextra variant used for Cambria substitution, not the separate
Google Fonts OFL Caladea release with different metrics. The pinned LibreOffice
`download.lst` explicitly warns about the two variants. Compatibility must be
measured for the actual text and host; this package does not promise universal
Cambria equivalence, script shaping or identical PDF font-size rounding.
