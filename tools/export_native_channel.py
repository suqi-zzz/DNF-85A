"""Export the current client's real channel table for the text wire importer."""
import argparse
from pathlib import Path

from native_pvf import NativePvf

def export(archive):
    tokens=archive.tokens('etc/channel_info.etc')
    out=[]
    i=0
    while i<len(tokens):
        t,_,v=tokens[i]
        if t!=5:raise ValueError(f'Expected section at token {i}')
        out.extend(['',v])
        i+=1
        if v=='[server]':
            if i>=len(tokens) or tokens[i][0] not in (2,3,4):raise ValueError(f'Expected server group at token {i}')
            out.append(str(int(tokens[i][2])));i+=1
            while i<len(tokens) and tokens[i][0]!=5:
                channel=tokens[i]
                i+=1
                if i<len(tokens) and tokens[i][0]==7:
                    name=tokens[i][2];i+=1
                elif i+1<len(tokens) and (tokens[i][0],tokens[i+1][0])==(9,10):
                    name=f'<{tokens[i][2]}::{tokens[i+1][2]}>'
                    i+=2
                else:raise ValueError(f'Invalid channel name at token {i}')
                row=tokens[i:i+13]
                numeric=(2,3,4)
                if channel[0] not in numeric or len(row)!=13 or row[0][0] not in numeric or row[1][0]!=7 or any(x[0] not in numeric for x in row[2:]):
                    raise ValueError(f'Unexpected channel row types at {i}: {[x[0] for x in row]}')
                vals=[str(int(channel[2])),f'`{name}`',str(int(row[0][2])),f'`{row[1][2]}`',str(int(row[2][2]))]
                vals.extend(str(float(x[2])) for x in row[3:])
                # The current client's text importer reads an additional
                # description string at 0x4647a7 after the ten float fields.
                # Compiled rows can end with one optional empty string.
                vals.append('``')
                out.append('\t'.join(vals));i+=13
                if i<len(tokens) and tokens[i][0]==7 and tokens[i][2]=='':i+=1
        else:
            while i<len(tokens) and tokens[i][0]!=5:
                t,_,v=tokens[i]
                if t==9:
                    assert tokens[i+1][0]==10
                    out.append(f'`<{v}::{tokens[i+1][2]}>`');i+=2
                elif t==7:out.append(f'`{v}`');i+=1
                else:out.append(str(v));i+=1
    return '\n'.join(out).lstrip('\n')+'\n'

def main():
    p=argparse.ArgumentParser()
    p.add_argument('archive')
    p.add_argument('out')
    a=p.parse_args()
    text=export(NativePvf(a.archive))
    data=text.encode('cp950')
    Path(a.out).write_bytes(data)
    print(f'Exported {len(data)} bytes from the original client PVF')

if __name__=='__main__':main()
