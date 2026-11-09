# -*- coding: utf-8 -*-
"""二进制安全地改写 channel_info.etc（保留原换行 LF 与无 BOM）。"""
import sys, os

dst = r'D:\Users\苏柒\Documents\DSH工作区\DOF\85A模拟端\_tmp\probe-85a'
src = os.path.join(dst, 'channel_info.etc.a21-original')
raw = open(src, 'rb').read()
print('original bytes:', len(raw))

def write(name, data):
    p = os.path.join(dst, name)
    with open(p, 'wb') as f:
        f.write(data)
    print(f'{name}: {len(data)} bytes')

# 变体 1：组号 1 -> cain
lines = raw.split(b'\n')
out = []
for i, ln in enumerate(lines):
    if ln.strip() == b'[server]' and i + 1 < len(lines) and lines[i+1].strip().isdigit():
        out.append(ln)
        out.append(b'cain')
        continue
    if i > 0 and lines[i-1].strip() == b'[server]' and ln.strip().isdigit():
        continue  # 已被上一步替换
    out.append(ln)
write('etc.cain-group-lf', b'\n'.join(out))

# 变体 2：键名 chn_channel_info_ -> channel_info_cname_，保留 LF
write('etc.cname-lf', raw.replace(b'chn_channel_info_', b'channel_info_cname_'))

# 变体 3：两者都改
write('etc.cname-caingroup-lf', b'\n'.join(out).replace(b'chn_channel_info_', b'channel_info_cname_'))
