"""Verify FreeW's Xdnd source and target against an independent GTK process."""
import base64
import json
import os
import subprocess
import sys
import time
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

state = os.environ["FREEW_DRAG_STATE"]

if len(sys.argv) > 1 and sys.argv[1] == "--target":
    import gi
    gi.require_version("Gtk", "3.0")
    from gi.repository import Gdk, Gtk

    window = Gtk.Window(title="FreeW Xdnd Target")
    window.set_default_size(700, 750)
    column = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
    window.add(column)
    png = base64.b64decode("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=")

    def source_box(label, formats, provide):
        box = Gtk.EventBox()
        box.add(Gtk.Label(label=label))
        column.pack_start(box, True, True, 0)
        box.drag_source_set(Gdk.ModifierType.BUTTON1_MASK,
                            [Gtk.TargetEntry.new(name, 0, i) for i, name in enumerate(formats)],
                            Gdk.DragAction.COPY)
        box.connect("drag-data-get", provide)

    def provide(widget, context, selection, info, timestamp):
        if info == 0:
            selection.set(selection.get_target(), 8, b"<p><b>IncomingRich</b></p>")
        else:
            selection.set_text("IncomingRich", -1)

    source_box("Rich text", ["text/html", "UTF8_STRING"], provide)
    source_box("PNG image", ["image/png"],
               lambda widget, context, selection, info, timestamp: selection.set(selection.get_target(), 8, png))
    def provide_link(widget, context, selection, info, timestamp):
        if info == 0:
            selection.set(selection.get_target(), 8, b"https://example.org/" + bytes([13, 10]))
        else:
            selection.set(selection.get_target(), 8, b'<p><b><a href="https://example.org/">IncomingLink</a></b></p>')

    source_box("Web link", ["text/uri-list", "text/html"], provide_link)
    uri = Path(state, "incoming.docx").resolve().as_uri() + "\r\n"
    source_box("Document file", ["text/uri-list"],
               lambda widget, context, selection, info, timestamp: selection.set(selection.get_target(), 8, uri.encode()))
    targets = [Gtk.TargetEntry.new(name, 0, i) for i, name in enumerate(
        ["UTF8_STRING", "text/plain;charset=utf-8", "text/plain"])]
    window.drag_dest_set(Gtk.DestDefaults.ALL, targets, Gdk.DragAction.COPY | Gdk.DragAction.MOVE)

    def received(widget, context, x, y, selection, info, timestamp):
        action = context.get_selected_action()
        with open(os.path.join(state, "drops.jsonl"), "a", encoding="utf-8") as output:
            output.write(json.dumps({"text": selection.get_text(), "move": action == Gdk.DragAction.MOVE}) + "\n")
        Gtk.drag_finish(context, True, action == Gdk.DragAction.MOVE, timestamp)

    window.connect("drag-data-received", received)
    window.show_all()
    Gtk.main()
    sys.exit(0)

import pyatspi


def cmd(*args):
    return subprocess.check_output(args, text=True).strip()


def wait(predicate, description):
    end = time.monotonic() + 25
    while time.monotonic() < end:
        try:
            value = predicate()
            if value:
                return value
        except (OSError, ValueError, zipfile.BadZipFile, subprocess.CalledProcessError):
            pass
        time.sleep(0.25)
    raise RuntimeError("Timed out: " + description)


def nodes():
    pending = [pyatspi.Registry.getDesktop(0)]
    for _ in range(12000):
        if not pending:
            break
        node = pending.pop()
        try:
            yield node
            pending.extend(node.getChildAtIndex(i) for i in range(node.childCount))
        except Exception:
            pass


def source_position():
    for node in nodes():
        if (node.name or "").startswith("Paragraph ") and "NativeDragSource" in node.name:
            rect = node.queryComponent().getExtents(pyatspi.DESKTOP_COORDS)
            if rect.width > 0 and rect.height > 0:
                return rect.x + min(25, rect.width // 2), rect.y + rect.height // 2
    return None


def fixture(path, text="NativeDragSource"):
    ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("[Content_Types].xml", '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
                   '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
                   '<Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>')
        z.writestr("_rels/.rels", '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
                   '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>')
        z.writestr("word/document.xml", f'<w:document xmlns:w="{ns}"><w:body><w:p><w:r><w:t>{text}</w:t></w:r></w:p><w:sectPr/></w:body></w:document>')


def drops():
    with open(os.path.join(state, "drops.jsonl"), encoding="utf-8") as f:
        return [json.loads(line) for line in f]


def drag(sx, sy, copy):
    cmd("xdotool", "mousemove", "--sync", str(sx), str(sy), "click", "1", "key", "ctrl+a")
    time.sleep(0.4)
    cmd("xdotool", "mousedown", "1")
    if copy:
        cmd("xdotool", "keydown", "Control_L")
    try:
        for i in range(1, 17):
            cmd("xdotool", "mousemove", "--sync", str(sx + (1200 - sx) * i // 16), str(sy + (400 - sy) * i // 16))
            time.sleep(0.1)
        time.sleep(0.7)
        cmd("xdotool", "mouseup", "1")
    finally:
        if copy:
            cmd("xdotool", "keyup", "Control_L")


def incoming_drag(start_y, sx, sy):
    cmd("xdotool", "mousemove", "--sync", "1200", str(start_y), "mousedown", "1")
    try:
        for i in range(1, 17):
            cmd("xdotool", "mousemove", "--sync", str(1200 + (sx - 1200) * i // 16),
                str(start_y + (sy - start_y) * i // 16))
            time.sleep(0.1)
        time.sleep(0.7)
    finally:
        cmd("xdotool", "mouseup", "1")


app = sys.argv[1]
path = os.path.join(state, "source.docx")
fixture(path)
fixture(os.path.join(state, "incoming.docx"), "IncomingFile")
processes = []
try:
    processes.append(subprocess.Popen([app, path]))
    source = wait(lambda: cmd("xdotool", "search", "--onlyvisible", "--pid", str(processes[0].pid)).splitlines(),
                  "FreeW window")[0]
    cmd("xdotool", "windowsize", source, "820", "850", "windowmove", source, "0", "0")
    processes.append(subprocess.Popen([sys.executable, __file__, "--target"]))
    target = wait(lambda: cmd("xdotool", "search", "--onlyvisible", "--name", "^FreeW Xdnd Target$").splitlines(),
                  "GTK target")[0]
    cmd("xdotool", "windowmove", target, "900", "0")
    sx, sy = wait(source_position, "source paragraph")
    cmd("xdotool", "windowfocus", source)
    drag(sx, sy, True)
    first = wait(lambda: drops()[0] if os.path.exists(os.path.join(state, "drops.jsonl")) else None, "copy drop")
    if first != {"text": "NativeDragSource", "move": False}:
        raise RuntimeError(f"Unexpected copy: {first}")
    cmd("xdotool", "windowfocus", source)
    drag(sx, sy, False)
    second = wait(lambda: drops()[1] if len(drops()) > 1 else None, "move drop")
    if second != {"text": "NativeDragSource", "move": True}:
        raise RuntimeError(f"Unexpected move: {second}")
    time.sleep(1)
    cmd("xdotool", "windowfocus", source, "key", "ctrl+s")
    def source_empty():
        with zipfile.ZipFile(path) as z:
            root = ET.fromstring(z.read("word/document.xml"))
        return not any(t.text for t in root.iter("{http://schemas.openxmlformats.org/wordprocessingml/2006/main}t"))
    wait(source_empty, "source deletion after accepted move")
    incoming_drag(94, sx, sy)
    time.sleep(1)
    cmd("xdotool", "windowfocus", source, "key", "ctrl+s")

    def incoming_rich():
        with zipfile.ZipFile(path) as z:
            root = ET.fromstring(z.read("word/document.xml"))
        ns = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
        return any(run.find("./" + ns + "rPr/" + ns + "b") is not None
                   and any("IncomingRich" in (t.text or "") for t in run.iter(ns + "t"))
                   for run in root.iter(ns + "r"))

    wait(incoming_rich, "incoming rich GTK drop")

    incoming_drag(469, sx, sy)
    time.sleep(1)
    cmd("xdotool", "windowfocus", source, "key", "ctrl+s")

    def incoming_link():
        with zipfile.ZipFile(path) as z:
            root = ET.fromstring(z.read("word/document.xml"))
        ns = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
        return any("IncomingLink" in (t.text or "") for t in root.iter(ns + "t"))

    wait(incoming_link, "incoming web link HTML fallback")
    incoming_drag(281, sx, sy)
    time.sleep(1)
    cmd("xdotool", "windowfocus", source, "key", "ctrl+s")

    def incoming_image():
        with zipfile.ZipFile(path) as z:
            root = ET.fromstring(z.read("word/document.xml"))
        return root.find(".//{http://schemas.openxmlformats.org/wordprocessingml/2006/main}drawing") is not None

    wait(incoming_image, "incoming PNG GTK drop")
    incoming_drag(656, sx, sy)

    def file_opened():
        for node in nodes():
            if (node.name or "").startswith("Paragraph ") and "IncomingFile" in node.name:
                return True
        return False

    wait(file_opened, "incoming document URI GTK drop")
    print("freew_native_xdnd_smoke=passed")
finally:
    subprocess.run(["xdotool", "mouseup", "1"], check=False)
    subprocess.run(["xdotool", "keyup", "Control_L"], check=False)
    for process in processes:
        process.terminate()
    for process in processes:
        try:
            process.wait(timeout=5)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
