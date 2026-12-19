# -*- coding: utf-8 -*-
"""把 Noto Sans SC 子集化成只含工程实际用到字符的小字体。

背景：Unity WebGL 没有系统字体回退，界面文字全靠工程内嵌字体
（Assets/Resources/Fonts/ui.otf）。完整思源/Noto Sans SC 8MB+，不能直接进包；
每次改完文案（Assets/Scripts 下任意 .cs）都要重新跑这个脚本，再构建 WebGL。
BuildScript.BuildWebGL 会自动调用它。

源字体放在 tools/fonts/（Assets 之外），Unity 不会把它打进包。
产物：
  Assets/Resources/Fonts/ui.otf       —— 动态字体，运行时按需栅格化
  Assets/Resources/font_charset.txt   —— 子集实际包含的字符清单（开放文本过滤用）
"""
import glob
import os
import sys

from fontTools import subset
from fontTools.ttLib import TTFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC_FONT = os.path.join(ROOT, "tools", "fonts", "NotoSansSC-Regular.otf")
OUT_FONT = os.path.join(ROOT, "Assets", "Resources", "Fonts", "ui.otf")
OUT_CHARSET = os.path.join(ROOT, "Assets", "Resources", "font_charset.txt")

# 代码里不一定以字面量出现、但运行时可能拼出来的符号（尽量收全一点，代价很小）
EXTRA_SYMBOLS = "·…—–×÷≤≥±°←→↑↓▲▼■□●○★☆✓✕「」『』《》【】、。，；：？！（）“”‘’％～"


def collect_text():
    chars = set()
    # 可打印 ASCII：数字、时钟、F4/Q 等提示、玩家名等
    chars.update(chr(c) for c in range(0x20, 0x7F))
    chars.update(EXTRA_SYMBOLS)
    for path in glob.glob(os.path.join(ROOT, "Assets", "Scripts", "**", "*.cs"), recursive=True):
        with open(path, "r", encoding="utf-8") as f:
            chars.update(f.read())
    # 控制字符 / 换行不要
    return "".join(sorted(c for c in chars if ord(c) >= 0x20))


def main():
    if not os.path.exists(SRC_FONT):
        print("[subset_font] ERROR: source font missing: " + SRC_FONT)
        return 1

    text = collect_text()
    src_cmap = TTFont(SRC_FONT).getBestCmap()
    wanted = [c for c in text if ord(c) in src_cmap]
    missing = [c for c in text if ord(c) not in src_cmap and not c.isspace()]

    os.makedirs(os.path.dirname(OUT_FONT), exist_ok=True)
    args = [
        SRC_FONT,
        "--text=" + "".join(wanted),
        "--output-file=" + OUT_FONT,
        "--layout-features=*",
        "--no-hinting",
        "--drop-tables+=DSIG",
    ]
    subset.main(args)

    out_cmap = TTFont(OUT_FONT).getBestCmap()
    kept = "".join(c for c in wanted if ord(c) in out_cmap)
    dropped = [c for c in wanted if ord(c) not in out_cmap]
    with open(OUT_CHARSET, "w", encoding="utf-8", newline="\n") as f:
        f.write(kept)

    print("[subset_font] used=%d kept=%d size=%d bytes" % (
        len(set(text)), len(set(kept)), os.path.getsize(OUT_FONT)))
    if missing:
        print("[subset_font] WARN source font lacks %d chars (skipped): %r" % (
            len(missing), "".join(missing)[:80]))
    if dropped:
        print("[subset_font] WARN subset dropped %d chars: %r" % (
            len(dropped), "".join(dropped)[:80]))
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
