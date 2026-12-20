"""Run the default Avalonia tests in isolated class batches.

The project excludes separately routed capture tests. Preserve that filter during
discovery and execution. Requires Python 3 and the repository's .NET SDK.
"""

import argparse
from collections import Counter
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--batches", type=int, default=20)
    parser.add_argument("--batch", type=int, help="Run only this 1-based batch")
    parser.add_argument("--no-build", action="store_true", help="Use existing Release binaries")
    args = parser.parse_args()
    if args.batches < 1 or (args.batch is not None and not 1 <= args.batch <= args.batches):
        parser.error("batch numbers must be positive and within --batches")

    root = Path(__file__).resolve().parents[1]
    project = "tests/FreeX.App.Avalonia.Tests/FreeX.App.Avalonia.Tests.csproj"
    default_filter = ET.parse(root / project).find(".//VSTestTestCaseFilter")
    if default_filter is None or not default_filter.text:
        raise RuntimeError("The Avalonia project must declare its default test filter.")
    common = ["dotnet", "test", project, "-c", "Release", "--nologo"]
    discovery = common + (["--no-build", "--no-restore"] if args.no_build else [])
    discovery += ["--list-tests", "--filter", default_filter.text]
    result = subprocess.run(discovery, cwd=root, text=True, stdout=subprocess.PIPE, check=True)
    names = [
        line.strip().split("(", 1)[0].rsplit(".", 1)[0]
        for line in result.stdout.splitlines()
        if line.startswith("    FreeX.App.Avalonia.Tests.")
    ]
    if not names:
        raise RuntimeError("No Avalonia tests were discovered.")

    batches = [([], 0) for _ in range(args.batches)]
    for name, count in Counter(names).most_common():
        index = min(range(len(batches)), key=lambda i: batches[i][1])
        items, total = batches[index]
        batches[index] = (items + [name], total + count)

    for index, (classes, count) in enumerate(batches, 1):
        if not classes or (args.batch is not None and index != args.batch):
            continue
        selected = "|".join(f"FullyQualifiedName~{name}." for name in classes)
        test_filter = f"({default_filter.text})&({selected})"
        print(f"Avalonia batch {index}/{args.batches}, {count} discovered cases", flush=True)
        subprocess.run(
            common + ["--no-build", "--no-restore", "--filter", test_filter],
            cwd=root,
            check=True,
        )


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as error:
        sys.exit(error.returncode)
