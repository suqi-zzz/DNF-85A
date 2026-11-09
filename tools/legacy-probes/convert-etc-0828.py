#!/usr/bin/env python3
# 把 A21 版 channel_info.etc 转成 0828 df_bridge_r 的精确文本格式。
#
# 0828 的 ChannelInfoWriter::Render 输出:
#   [dungeon]
#   `[kind_name]`
#   <display_name 纯文本>
#   <dungeon_id>  (每行一个)
#   [/dungeon]
#   \n\n
#   ...
#   [server]
#   <group 数字>
#      3 空格分隔: channel_number, channel_name, channel_kind, `[kind_name]`, exp_rate, exp_bonus...
#      所有浮点用 setprecision(1) -> "0.0"
#   [/server]
import re
import sys

SRC = sys.argv[1] if len(sys.argv) > 1 else "channel_info.etc.a21-original"
DST = sys.argv[2] if len(sys.argv) > 2 else "channel_info.etc.0828"

lines = open(SRC, "r", encoding="utf-8", errors="replace").read().splitlines()

out = []
i = 0
n = len(lines)

def strip_ticks(s):
    return s.strip().strip("`").strip()

while i < n:
    line = lines[i]
    if line.strip() == "[dungeon]":
        kind = ""
        display = ""
        ids = []
        i += 1
        if i < n and lines[i].strip().startswith("`["):
            kind = lines[i].strip()
            i += 1
        if i < n and not lines[i].strip().startswith("[/"):
            display = lines[i].strip()
            i += 1
        while i < n and lines[i].strip() != "[/dungeon]":
            t = lines[i].strip()
            if t:
                ids.append(t)
            i += 1
        i += 1  # skip [/dungeon]
        # display_name 若是 PVF 引用就用 kind 名兜底;kind 是 `[Alfhlyra]` 形式,去掉方括号才是显示名
        if display.startswith("<") or not display:
            display = strip_ticks(kind).strip("[]").strip() or "Channel"
        out.append("[dungeon]")
        out.append(kind)
        out.append(display)
        out.extend(ids)
        out.append("[/dungeon]")
        out.append("")
        out.append("")
        continue
    if line.strip() == "[server]":
        i += 1
        group = lines[i].strip() if i < n else "1"
        i += 1
        rows = []
        while i < n and lines[i].strip() != "[/server]":
            raw = lines[i]
            if raw.strip():
                # 按空白切分,但反引号引用里可能含空格(这里没有)
                parts = re.split(r"\s+", raw.strip())
                parts = [p for p in parts if p]
                # 去掉末尾的空反引号字段
                while parts and parts[-1] == "``":
                    parts.pop()
                if len(parts) >= 5:
                    ch_num = parts[0]
                    ch_name = strip_ticks(parts[1])  # <4::chn_channel_info_001> -> 去掉 <> 后无意义
                    if ch_name.startswith("<"):
                        ch_name = "#ch." + ch_num
                    ch_kind = parts[2]
                    kind_ref = parts[3]
                    nums = [p for p in parts[4:] if re.fullmatch(r"-?\d+(\.\d+)?", p)]
                    if not nums:
                        nums = ["0"]
                    exp_rate = nums[0]
                    bonus = nums[1:] if len(nums) > 1 else ["0"]
                    def f(x):
                        try:
                            return f"{float(x):.1f}"
                        except ValueError:
                            return "0.0"
                    row = [ch_num, ch_name, ch_kind, kind_ref, f(exp_rate)]
                    row.extend(f(b) for b in bonus)
                    rows.append("   ".join(row))
            i += 1
        i += 1  # skip [/server]
        out.append("[server]")
        out.append(group)
        out.extend(rows)
        out.append("[/server]")
        out.append("")
        out.append("")
        continue
    i += 1

text = "\n".join(out)
if not text.endswith("\n"):
    text += "\n"
open(DST, "w", encoding="utf-8", newline="\n").write(text)
print(f"wrote {DST}: {len(text)} bytes, {text.count(chr(10))} lines")
