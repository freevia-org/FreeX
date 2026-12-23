"""Verify the live X11 editor is exposed through AT-SPI after a native edit."""
import subprocess
import time

import pyatspi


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


editor = wait_for(lambda node: node.name == "Document editor", "document editor on AT-SPI")
window = subprocess.check_output(
    ["timeout", "20", "xdotool", "search", "--sync", "--onlyvisible", "--name", "FreeW"],
    text=True,
).splitlines()[0]
subprocess.run(["xdotool", "windowfocus", "--sync", window], check=True)
subprocess.run(["xdotool", "mousemove", "--window", window, "400", "400", "click", "1",
                "key", "--clearmodifiers", "ctrl+a"], check=True)
subprocess.run(["xdotool", "type", "--clearmodifiers", "--delay", "30",
                "FreeWAccessibilityProbe"], check=True)
wait_for(lambda node: "FreeWAccessibilityProbe" in (node.name or ""),
         "edited paragraph in the accessibility tree")
print("freew_native_atspi_smoke=passed")
