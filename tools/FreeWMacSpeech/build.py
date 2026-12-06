"""Build the native macOS speech helper using the installed Apple SDK."""
import argparse
import os
from pathlib import Path
import subprocess
import tempfile


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--scratch-root", type=Path, required=True)
    parser.add_argument("--arch", choices=("arm64", "x86_64"))
    options = parser.parse_args()
    options.output.parent.mkdir(parents=True, exist_ok=True)
    options.scratch_root.mkdir(parents=True, exist_ok=True)
    clang = subprocess.check_output(["xcrun", "--find", "clang"], text=True, timeout=15).strip()
    with tempfile.TemporaryDirectory(prefix="freew-speech-build-", dir=options.scratch_root) as scratch:
        subprocess.run([
            clang, "-fobjc-arc", "-Wall", "-Wextra", "-Werror", "-Wno-unused-parameter",
            "-mmacosx-version-min=12.0", *(["-arch", options.arch] if options.arch else []),
            "-framework", "AVFoundation", str(Path(__file__).with_name("main.m")),
            "-o", str(options.output.resolve()),
        ], check=True, timeout=60, env=dict(os.environ, TMPDIR=scratch, CLANG_MODULE_CACHE_PATH=scratch))


if __name__ == "__main__":
    main()
