"""Writes src/EelDitor.App/Assets/unicode-names.txt: the Unicode names of the characters the special-character window
offers (its categories' ranges, read from SpecialCharacters.cs) and of the ASCII symbols, for the search by name.

.NET has no character names; Python's unicodedata has them. Run again after changing the categories:
    py tools/make_unicode_names.py
"""
import pathlib
import re
import unicodedata

root = pathlib.Path(__file__).resolve().parent.parent
source = (root / "src" / "EelDitor.App" / "Views" / "SpecialCharacters.cs").read_text(encoding="utf-8")
block = source[source.index("Categories ="):source.index("];", source.index("Categories ="))]
ranges = [(int(a, 16), int(b, 16)) for a, b in re.findall(r"\(0x([0-9A-Fa-f]+), 0x([0-9A-Fa-f]+)\)", block)]
ranges.append((0x21, 0x7E))  # ASCII symbols: "plus sign" finds +

codes = sorted({c for a, b in ranges for c in range(a, b + 1)})
lines = []
for code in codes:
    ch = chr(code)
    if ch.isascii() and ch.isalnum():
        continue
    name = unicodedata.name(ch, "")
    if name:
        lines.append(f"{code:X}\t{name.lower()}")

out = root / "src" / "EelDitor.App" / "Assets" / "unicode-names.txt"
out.write_text(f"# Unicode {unicodedata.unidata_version} names, made by tools/make_unicode_names.py\n" + "\n".join(lines) + "\n",
               encoding="utf-8", newline="\n")
print(f"{len(lines)} names, {out.stat().st_size // 1024} KB -> {out.relative_to(root)}")
