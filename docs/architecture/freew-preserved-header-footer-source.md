# Opt-in header/footer source preservation

`HeaderFooterImportMode.SupportedOrderedOrPreserveSource` is an explicit IO foundation. Public reader,
adapter catalog, WPF and Avalonia defaults remain `Legacy`. It is not enabled by a user setting.
`StrictOrdered` retains the migration reader's refusal of unsupported structures.

The preserving mode admits a deliberately small editable subset: ordinary text paragraphs and tables,
with a finite set of modeled formatting properties. It checks source structure before decoding.
Controls, fields, floating or positioned objects, unknown metadata and other unsupported content keep
their **whole story part** and reachable local OPC relationship graph in `Preserved.Parts`.
External targets are retained as relationships and are not fetched. Strict input is captured after
the existing package-wide Strict-to-Transitional namespace normalization.

A preserved-only `HeaderFooter` has an immutable `OriginalSource` identity and graph fingerprints,
`IsReadOnly=true`, and `HasContent=true` even for an empty accepted paragraph list. It intentionally
has **no editable or display projection**. This is not a legacy rendering fallback and does not make
opaque stories visible in the editor. A future host activation needs shared edit guards and a truthful
display policy before changing any default.

For direct path saves with opaque stories, the complete compressed package is buffered in memory
before opening the destination, so a late policy refusal cannot truncate an existing file. Ordinary
documents retain their existing streaming path. This extra output buffer is limited to the opt-in case.

Native save retains the original root, local relationship IDs and reachable payload bytes. Its part
allocator reserves preserved names and keeps inactive first/even slots. Clone operations copy the
source snapshot and the document's existing preserved-part copy mechanism separates mutable bytes.
Adding content to the empty accepted projection, replacing a source graph payload, or dropping a
required source part or content-type default fails before the writer accesses a supplied stream or truncates a file.

The first foundation refuses transformations it cannot apply safely: source numbering/comment
references, unvalidated global bindings/bookmarks/note/drawing identities, dependencies on generated
global parts or VBA policy parts, privacy removal, and a
watermark overlay onto an opaque header. Macro classification uses the existing target policy;
unrelated VBA parts still follow that policy. These refusals may prevent a body-only save of such a
document, rather than silently changing or restoring protected source data. Strict save uses the
existing package-wide namespace transform. Compatibility saves use the existing preserved-package
loss warning; normal native passthrough adds no gratuitous compatibility warning.

No renderer parses source XML. This foundation neither activates ordered import in a host nor proves
WPF structural-control runtime readiness or general Word rendering parity.
