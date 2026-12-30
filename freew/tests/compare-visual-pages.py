"""Report Linux/WPF page differences; fail for missing or blank captures, not visual parity."""

import sys
from pathlib import Path

from PIL import Image, ImageChops, ImageStat


def load_page(path):
    with Image.open(path) as source:
        rgba = source.convert("RGBA")
    background = Image.new("RGBA", rgba.size, "white")
    background.alpha_composite(rgba)
    return background.convert("RGB")


def ink_bounds(image):
    # Exclude the page outline drawn by the Linux surface.
    inset = 4
    mask = image.crop((inset, inset, image.width - inset, image.height - inset)).convert("L").point(lambda value: 255 if value < 235 else 0)
    if mask.histogram()[255] < 100:
        raise ValueError("capture has insufficient visible ink")
    return tuple(value + inset for value in mask.getbbox())


def normalized_bounds(bounds, size):
    return tuple(round(value / size[index % 2], 3) for index, value in enumerate(bounds))


def main():
    reference, linux = map(Path, sys.argv[1:3])
    fixtures = Path(__file__).with_name("visual-parity-fixtures.txt").read_text().splitlines()
    print("### FreeW Linux vs WPF page captures\n")
    print("Requested pages are compared individually. WPF is resized to the Linux raster for pixel metrics; differences are diagnostic, not a parity pass.\n")
    print("| Fixture | WPF size | Linux size | Mean channel delta | Ink bounds WPF / Linux |")
    print("| --- | --- | --- | ---: | --- |")
    for entry in fixtures:
        fixture, _, count = entry.partition("|")
        pages = int(count) if count else 1
        if pages < 1:
            raise ValueError(f"{fixture}: invalid page count")
        stem = Path(fixture).stem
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
            print(f"| {stem} p{page} | {wpf.size} | {actual.size} | {sum(delta) / 3:.2f} | {wpf_bounds} / {linux_bounds} |")


if __name__ == "__main__":
    main()
