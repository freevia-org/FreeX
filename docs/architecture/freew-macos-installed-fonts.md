# FreeW installed Office fonts on macOS

FreeW preserves the font families authored in a document. Its native blank-document policy uses
Aptos 12pt; that metadata does not imply that the typeface is available on every machine.

Before Avalonia creates its font caches, the macOS entry point checks whether CoreText already
resolves Aptos. An existing family takes precedence. Otherwise, FreeW asks NSWorkspace for a bounded
list of installed Office application bundle identifiers and verifies each returned bundle's identity.
It reads the regular, bold, italic and bold-italic Aptos descriptors from that bundle's `DFonts`
resources. A complete matching family may be registered with CoreText's **process** scope. It is
available only to the running FreeW process; paths are not saved to application settings.

FreeW does not download fonts, install them for the user or login session, copy Office font files,
or include them in its package. Missing, inaccessible or malformed optional assets retain the normal
platform fallback. A partial registration attempts to unregister only the successful registrations
owned by that attempt, without combining font versions from several applications. Fatal runtime
errors are propagated rather than classified as missing fonts.

The implementation's unit tests use an injected service and never register fonts in the shared test
process. Native verification must use separate processes for the baseline, optional registration and
post-exit baseline. It checks actual Avalonia glyph typefaces and selected font tables in addition to
CoreText's resolved names. Packaged UI verification remains necessary when startup integration or
rendering changes; logical font metadata alone cannot prove the physical face selected for display.
