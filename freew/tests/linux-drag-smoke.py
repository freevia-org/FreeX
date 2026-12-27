"""Exercise a real X11 drag between two isolated FreeW editor windows."""

import os
import subprocess
import sys
import time
import xml.etree.ElementTree as ET
import zipfile

import pyatspi


state = os.environ["FREEW_DRAG_STATE"]
app = sys.argv[1]
ns = {"w": "http://schemas.openxmlformats.org/wordprocessingml/2006/main"}


def command(*args):
    return subprocess.check_output(args, text=True).strip()


def fixture(name, text):
    path = os.path.join(state, name + ".docx")
    document = ('<w:document xmlns:w="' + ns["w"] + '"><w:body><w:p><w:r><w:t>'
                + text + '</w:t></w:r></w:p><w:sectPr/></w:body></w:document>')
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
    return path


def descendants(root):
    pending = [root]
    for _ in range(12000):
        if not pending:
            break
        node = pending.pop()
        try:
            yield node
            pending.extend(node.getChildAtIndex(i) for i in range(node.childCount))
        except Exception:
            pass


def wait_paragraph(fragment):
    deadline = time.monotonic() + 25
    while time.monotonic() < deadline:
        for node in descendants(pyatspi.Registry.getDesktop(0)):
            try:
                if (node.name or "").startswith("Paragraph ") and fragment in node.name:
                    return node
            except Exception:
                pass
        time.sleep(0.3)
    raise RuntimeError("Missing accessible paragraph: " + fragment)


def window_for(pid, x):
    window = command("timeout", "25", "xdotool", "search", "--sync", "--onlyvisible",
                     "--pid", str(pid)).splitlines()[0]
    command("xdotool", "windowsize", window, "820", "850")
    command("xdotool", "windowmove", window, str(x), "0")
    time.sleep(1)
    return window


def location(fragment):
    rect = wait_paragraph(fragment).queryComponent().getExtents(pyatspi.DESKTOP_COORDS)
    if rect.width <= 0 or rect.height <= 0:
        raise RuntimeError(f"Invalid paragraph bounds: {rect}")
    return rect.x + min(25, rect.width // 2), rect.y + rect.height // 2


def move(x, y):
    command("xdotool", "mousemove", "--sync", str(x), str(y))


def begin_drag(x, y, target_x, target_y):
    move(x, y)
    command("xdotool", "mousedown", "1")
    for step in range(1, 13):
        move(x + (target_x - x) * step // 12, y + (target_y - y) * step // 12)
        time.sleep(0.12)


def saved_text(path):
    with zipfile.ZipFile(path) as package:
        root = ET.fromstring(package.read("word/document.xml"))
    return "".join(t.text or "" for t in root.findall(".//w:t", ns))


processes = []
logs = []
try:
    source = fixture("source", "NativeDragSource")
    target = fixture("target", "TargetDocument")
    for path in (source, target):
        log = open(path + ".log", "w", encoding="utf-8")
        logs.append(log)
        processes.append(subprocess.Popen([app, path], stdout=log, stderr=subprocess.STDOUT,
                                          env={**os.environ, "FREEW_NATIVE_DRAG_TRACE": "1"}))
        window_for(processes[-1].pid, 0 if len(processes) == 1 else 900)
    source_window = command("xdotool", "search", "--onlyvisible", "--pid", str(processes[0].pid)).splitlines()[0]
    target_window = command("xdotool", "search", "--onlyvisible", "--pid", str(processes[1].pid)).splitlines()[0]
    sx, sy = location("NativeDragSource")
    tx, ty = location("TargetDocument")
    print(f"drag coordinates: source=({sx},{sy}) target=({tx},{ty})", flush=True)
    command("xdotool", "windowfocus", "--sync", source_window)
    move(sx, sy)
    command("xdotool", "click", "1", "key", "--clearmodifiers", "ctrl+a")
    time.sleep(0.5)
    begin_drag(sx, sy, tx, ty)
    command("xdotool", "keyup", "Control_L", "mouseup", "1")
    wait_paragraph("NativeDragSource")  # Source must remain present for a copy.
    deadline = time.monotonic() + 20
    while time.monotonic() < deadline:
        try:
            command("xdotool", "windowfocus", "--sync", target_window)
            command("xdotool", "key", "--clearmodifiers", "ctrl+s")
            time.sleep(1)
            if "NativeDragSource" in saved_text(target):
                break
        except (OSError, zipfile.BadZipFile):
            pass
        time.sleep(0.3)
    else:
        for path in (source, target):
            with open(path + ".log", encoding="utf-8") as log:
                print(log.read()[-4000:], file=sys.stderr)
        raise RuntimeError("Native drag did not insert source text into target")
    command("xdotool", "windowfocus", "--sync", source_window)
    sx, sy = location("NativeDragSource")
    move(sx, sy)
    command("xdotool", "click", "1", "key", "--clearmodifiers", "ctrl+a")
    time.sleep(0.5)
    begin_drag(sx, sy, tx, ty)
    command("xdotool", "key", "Escape", "mouseup", "1")
    command("xdotool", "windowfocus", "--sync", source_window)
    command("xdotool", "key", "--clearmodifiers", "ctrl+s")
    time.sleep(1)
    if saved_text(source) != "NativeDragSource":
        raise RuntimeError("Cancelled drag modified the source")
    print("freew_native_drag_smoke=passed")
finally:
    subprocess.run(["xdotool", "mouseup", "1"], check=False)
    for process in processes:
        process.terminate()
    for process in processes:
        try:
            process.wait(timeout=5)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
    for log in logs:
        log.close()
