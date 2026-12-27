# Test font

`labradio-test-glyphs.otf` ("LabRadio Test Glyphs") is a small CJK font for the tests of the display. Its default glyphs are
the Simplified Chinese forms, and its `locl` table gives the Japanese form for text marked as Japanese. A test that draws 直骨
can therefore fail when the text is not drawn as Japanese; with a Japanese font it could not.

| | |
|---|---|
| Upstream | Noto Sans CJK SC Regular 2.004, https://github.com/notofonts/noto-cjk, tag `Sans2.004`, `Sans/OTF/SimplifiedChinese/NotoSansCJKsc-Regular.otf` |
| SHA-256 of the upstream file (not committed) | `2c76254f6fc379fddfce0a7e84fb5385bb135d3e399294f6eeb6680d0365b74b` |
| SHA-256 of `labradio-test-glyphs.otf` | `d7ba20c8db38bb0499d6eacb7d07c0b6d74abf67cc5ad7831ffd47366c59c1f9` (47,368 bytes) |
| Licence | OFL-1.1 (`LICENSES/OFL-1.1.txt`), © 2014-2021 Adobe (http://www.adobe.com/) |

## Changes

- Only these characters are left: printable ASCII, hiragana, the katakana block, `…、。「」` and the 13 kanji 今図大字学撮日書生直行館骨.
- Only the layout feature `locl` is left.
- The font has a new name in its name table and its CFF table. The trademark, designer, vendor and URL entries are removed;
  the copyright and licence entries of the name table are unchanged, and the notice of the CFF table says the same.

## Command

With the upstream file in the current folder (fonttools 4.60.1):

```sh
uvx --from fonttools==4.60.1 pyftsubset NotoSansCJKsc-Regular.otf \
  --unicodes=U+0020-007E,U+2026,U+3001-3002,U+300C-300D,U+3041-3096,U+30A0-30FF --text=今図大字学撮日書生直行館骨 \
  --layout-features=locl --name-IDs=0,13,14 --no-recalc-timestamp --output-file=subset.otf
uvx --from fonttools==4.60.1 python rename.py
```

`rename.py`:

```python
from fontTools.ttLib import TTFont

font = TTFont("subset.otf", recalcTimestamp=False)
family, post_script = "LabRadio Test Glyphs", "LabRadioTestGlyphs-Regular"
names = {1: family, 2: "Regular", 3: "2.004;" + post_script, 4: family, 5: "Version 2.004", 6: post_script}
for name_id, text in names.items():
    font["name"].setName(text, name_id, 3, 1, 0x409)
cff = font["CFF "].cff
upstream = cff.fontNames[0]
cff.fontNames = [post_script]
top = cff.topDictIndex[0]
top.FamilyName = top.FullName = family
top.Notice = "Copyright 2014-2021 Adobe (http://www.adobe.com/)."
for part in top.FDArray:
    part.FontName = part.FontName.replace(upstream, post_script)
font.save("labradio-test-glyphs.otf")
```
