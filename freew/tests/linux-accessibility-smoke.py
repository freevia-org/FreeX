"""Verify the live X11 editor is exposed through AT-SPI after a native edit."""
import subprocess
import sys
import time
import zipfile

import pyatspi


def write_fixture(path):
    def paragraph(text):
        return f"<w:p><w:r><w:t>{text}</w:t></w:r></w:p>"

    def table(content):
        return ("<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid>"
                "<w:tr><w:tc><w:tcPr/>" + content + "</w:tc></w:tr></w:tbl>")

    document = ('<?xml version="1.0" encoding="UTF-8"?>'
                '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">'
                "<w:body>" + table(table(paragraph("NestedAlpha")) + table(paragraph("NestedBeta"))
                                  + paragraph("OuterCell")) + "<w:sectPr/></w:body></w:document>")
    types = ('<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
             '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
             '<Default Extension="xml" ContentType="application/xml"/>'
             '<Override PartName="/word/document.xml" '
             'ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>'
             '</Types>')
    rels = ('<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
            '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" '
            'Target="word/document.xml"/></Relationships>')
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as package:
        package.writestr("[Content_Types].xml", types)
        package.writestr("_rels/.rels", rels)
        package.writestr("word/document.xml", document)


def descendants(root):
    pending = [root]
    visited = 0
    while pending and visited < 10000:
        node = pending.pop()
        visited += 1
        try:
            yield node
            pending.extend(node.getChildAtIndex(i) for i in range(node.childCount))
        except Exception:
            # A peer can disappear while the window is being constructed.
            continue


def wait_for(predicate, description):
    deadline = time.monotonic() + 30
    while time.monotonic() < deadline:
        desktop = pyatspi.Registry.getDesktop(0)
        for node in descendants(desktop):
            try:
                if predicate(node):
                    return node
            except Exception:
                continue
        time.sleep(0.5)
    raise RuntimeError(f"Timed out waiting for {description}")


if len(sys.argv) == 3 and sys.argv[1] == "--fixture":
    write_fixture(sys.argv[2])
    sys.exit(0)

wait_for(lambda node: node.name == "Document editor", "document editor on AT-SPI")
alpha = wait_for(lambda node: node.name == "Paragraph 1: NestedAlpha", "first nested paragraph")
beta = wait_for(lambda node: node.name == "Paragraph 1: NestedBeta", "second nested paragraph")
for node, expected in ((alpha, "NestedAlpha"), (beta, "NestedBeta")):
    text = node.queryText()
    if text.characterCount != len(expected) or text.getText(0, text.characterCount) != expected:
        raise RuntimeError(f"AT-SPI Text content mismatch for {node.name!r}")
    if text.getText(0, 6) != expected[:6]:
        raise RuntimeError(f"AT-SPI Text range lookup failed for {node.name!r}")
alpha_rect = alpha.queryComponent().getExtents(pyatspi.DESKTOP_COORDS)
beta_rect = beta.queryComponent().getExtents(pyatspi.DESKTOP_COORDS)
if alpha_rect.width <= 0 or beta_rect.width <= 0 or beta_rect.y <= alpha_rect.y:
    raise RuntimeError(f"Nested paragraph bounds are not distinct: {alpha_rect}, {beta_rect}")
window = subprocess.check_output(
    ["timeout", "20", "xdotool", "search", "--sync", "--onlyvisible", "--name", "FreeW"],
    text=True,
).splitlines()[0]
subprocess.run(["xdotool", "windowfocus", "--sync", window], check=True)
if not beta.queryComponent().grabFocus():
    raise RuntimeError("Could not focus the second nested paragraph through AT-SPI")
subprocess.run(["xdotool", "type", "--clearmodifiers", "--delay", "30",
                "FreeWAccessibilityProbe"], check=True)
wait_for(lambda node: (node.name or "").startswith("Paragraph 1:")
         and "FreeWAccessibilityProbe" in node.name and "NestedBeta" in node.name,
         "edited second nested paragraph in the accessibility tree")
print("freew_native_atspi_smoke=passed")
