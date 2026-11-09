# -*- coding: utf-8 -*-
"""把 A21 版 channel_info.etc 转成 0828 纯文本风格：
1) [dungeon] 段第三行的 <4::key> 引用 -> 用第二行 kind 名做显示名
2) [server] 行里的 `<4::chn_channel_info_NNN>` -> 纯文本频道名
"""
import io
import re
import sys

SRC = r"D:\Users\苏柒\Documents\DSH工作区\DOF\85A模拟端\_tmp\probe-85a\channel_info.etc"
DST = r"D:\Users\苏柒\Documents\DSH工作区\DOF\85A模拟端\_tmp\probe-85a\channel_info.etc.0828style"

REF = re.compile(r"<4::([A-Za-z0-9_]+)>")


def kind_to_plain(kind_line):
    s = kind_line.strip()
    if s.startswith("`[") and s.endswith("]`"):
        return s[2:-2]
    if s.startswith("`") and s.endswith("`"):
        return s[1:-1]
    if s.startswith("[") and s.endswith("]"):
        return s[1:-1]
    return s


with io.open(SRC, "r", encoding="utf-8", errors="replace") as f:
    lines = f.read().splitlines()

out = []
i = 0
dungeon_count = 0
server_channel_count = 0
while i < len(lines):
    line = lines[i]
    if line.strip() == "[dungeon]":
        out.append("[dungeon]")
        i += 1
        if i >= len(lines):
            break
        kind_line = lines[i]
        out.append(kind_line)
        plain = kind_to_plain(kind_line)
        i += 1
        if i < len(lines) and REF.search(lines[i]):
            out.append(plain)
            dungeon_count += 1
            i += 1
        continue
    if line.strip() == "[server]":
        out.append("[server]")
        i += 1
        while i < len(lines) and lines[i].strip() != "[/server]":
            row = lines[i]
            m = REF.search(row)
            if m:
                parts = row.split()
                chan_no = parts[0] if parts else "0"
                row = row.replace(m.group(0), "ch" + chan_no)
                server_channel_count += 1
            out.append(row)
            i += 1
        continue
    out.append(line)
    i += 1

text = "\n".join(out) + "\n"
with io.open(DST, "w", encoding="utf-8", newline="\n") as f:
    f.write(text)

print("dungeon refs replaced:", dungeon_count)
print("server channel refs replaced:", server_channel_count)
print("bytes:", len(text.encode("utf-8")))
print("--- head ---")
for l in out[:16]:
    print("|" + l)
print("--- server head ---")
start = next((n for n, l in enumerate(out) if l.strip() == "[server]"), -1)
if start >= 0:
    for l in out[start:start + 8]:
        print("|" + l)
