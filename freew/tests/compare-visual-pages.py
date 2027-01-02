"""Report Linux/WPF page differences; fail for missing or blank captures, not visual parity."""

import json
import sys
from math import ceil
from pathlib import Path
from statistics import median

from PIL import Image, ImageChops, ImageStat


def load_page(path):
    with Image.open(path) as source:
        rgba = source.convert("RGBA")
    background = Image.new("RGBA", rgba.size, "white")
    background.alpha_composite(rgba)
    return background.convert("RGB")


def read_page_count(path):
    count = json.loads(path.read_text(encoding="utf-8-sig"))["actualPageCount"]
    if type(count) is not int or count < 1:
        raise ValueError(f"{path}: invalid actual page count {count!r}")
    return count


def ink_bounds(image):
    # Exclude the page outline drawn by the Linux surface.
    inset = 4
    mask = image.crop((inset, inset, image.width - inset, image.height - inset)).convert("L").point(lambda value: 255 if value < 235 else 0)
    if mask.histogram()[255] < 100:
        raise ValueError("capture has insufficient visible ink")
    return tuple(value + inset for value in mask.getbbox())


def normalized_bounds(bounds, size):
    return tuple(round(value / size[index % 2], 3) for index, value in enumerate(bounds))


def ink_bands(image, max_gap=2):
    """Return vertical ink bands, joining small gaps within a text line."""
    inset = 4
    mask = image.crop((inset, inset, image.width - inset, image.height - inset)).convert("L")
    mask = mask.point(lambda value: 255 if value < 160 else 0)
    rows = mask.getprojection()[1]
    bands = []
    for y, occupied in enumerate(rows, inset):
        if not occupied:
            continue
        if bands and y - bands[-1][1] <= max_gap:
            bands[-1] = (bands[-1][0], y + 1)
        else:
            bands.append((y, y + 1))
    return bands


def band_displacements(reference, actual, max_shift=12):
    """Align ordered ink bands; skipped bands are reported rather than forced together."""
    ref = [(a + b) / 2 for a, b in reference]
    found = [(a + b) / 2 for a, b in actual]
    n, m = len(ref), len(found)
    costs = [[0.0] * (m + 1) for _ in range(n + 1)]
    moves = {}
    penalty = max_shift + 1
    for i in range(1, n + 1):
        costs[i][0] = i * penalty
        moves[i, 0] = "ref"
    for j in range(1, m + 1):
        costs[0][j] = j * penalty
        moves[0, j] = "actual"
    for i in range(1, n + 1):
        for j in range(1, m + 1):
            shift = abs(found[j - 1] - ref[i - 1])
            choices = [(costs[i - 1][j] + penalty, "ref"),
                       (costs[i][j - 1] + penalty, "actual")]
            if shift <= max_shift:
                choices.append((costs[i - 1][j - 1] + shift, "match"))
            costs[i][j], moves[i, j] = min(choices)
    shifts = []
    i, j = n, m
    while i or j:
        move = moves[i, j]
        if move == "match":
            shifts.append(found[j - 1] - ref[i - 1])
            i, j = i - 1, j - 1
        elif move == "ref":
            i -= 1
        else:
            j -= 1
    shifts.reverse()
    return shifts, n - len(shifts), m - len(shifts)


def main():
    reference, linux = map(Path, sys.argv[1:3])
    fixtures = Path(__file__).with_name("visual-parity-fixtures.txt").read_text().splitlines()
    print("### FreeW Linux vs WPF page captures\n")
    print("Requested pages are compared individually. WPF is resized to the Linux raster for pixel metrics; differences are diagnostic, not a parity pass.\n")
    print("| Fixture | Actual pages WPF / Linux | WPF size | Linux size | Mean channel delta | Ink bounds WPF / Linux | Band shift median / max (px) | Unmatched WPF / Linux |")
    print("| --- | ---: | --- | --- | ---: | --- | ---: | ---: |")
    for entry in fixtures:
        fixture, _, count = entry.partition("|")
        pages = int(count) if count else 1
        if pages < 1:
            raise ValueError(f"{fixture}: invalid page count")
        stem = Path(fixture).stem
        wpf_count = read_page_count(reference / stem / f"{stem}.pagination.json")
        linux_count = read_page_count(linux / stem / "pagination.json")
        captures = list((linux / stem).glob("*.png"))
        if len(captures) != pages:
            raise ValueError(f"{stem}: expected {pages} Linux pages, found {len(captures)}")
        for page in range(1, pages + 1):
            matches = [path for path in captures if path.name.endswith(f"_p{page}.png")]
            if len(matches) != 1:
                raise ValueError(f"{stem}: expected one Linux capture for page {page}")
            wpf = load_page(reference / stem / f"{stem}_p{page}.png")
            actual = load_page(matches[0])
            wpf_bounds = normalized_bounds(ink_bounds(wpf), wpf.size)
            linux_bounds = normalized_bounds(ink_bounds(actual), actual.size)
            resized = wpf.resize(actual.size, Image.Resampling.LANCZOS)
            delta = ImageStat.Stat(ImageChops.difference(resized, actual)).mean
            shifts, missing_ref, missing_actual = band_displacements(ink_bands(resized), ink_bands(actual))
            shift = f"{median(shifts):+.1f} / {max(map(abs, shifts)):.1f}" if shifts else "n/a"
            print(f"| {stem} p{page} | {wpf_count} / {linux_count} | {wpf.size} | {actual.size} | {sum(delta) / 3:.2f} | {wpf_bounds} / {linux_bounds} | {shift} | {missing_ref} / {missing_actual} |")


if __name__ == "__main__":
    main()
