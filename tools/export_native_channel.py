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
            assert tokens[i][0]==2
            out.append(str(tokens[i][2]));i+=1
            while tokens[i][0]!=5:
                row=tokens[i:i+16]
                if [x[0] for x in row]!=[2,9,10,2,7,2]+[4]*10:
                    raise ValueError(f'Unexpected channel row types at {i}: {[x[0] for x in row]}')
                vals=[str(row[0][2]),f'`<{row[1][2]}::{row[2][2]}>`',str(row[3][2]),f'`{row[4][2]}`',str(row[5][2])]
                vals.extend(str(float(x[2])) for x in row[6:])
                # The current client's text importer reads an additional
                # description string at 0x4647a7 after the ten float fields.
                # The native binary table has no corresponding token.
                vals.append('``')
                out.append('\t'.join(vals));i+=16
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
    Path(a.out).write_bytes(text.encode('utf-8'))
    print(f'Exported {len(text)} bytes from the original client PVF')

if __name__=='__main__':main()
