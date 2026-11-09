"""Read original GUID-header PVF archives without changing client resources."""
import argparse
import json
from pathlib import Path
import struct
import sys

import numpy as np

def decrypt(data, crc):
    if len(data)%4:
        raise ValueError('PVF encrypted block is not word aligned')
    words=np.frombuffer(data,dtype='<u4') ^ np.uint32(crc ^ 0x81A79011)
    return ((words>>np.uint32(6)) | (words<<np.uint32(26))).astype('<u4').tobytes()

class NativePvf:
    def __init__(self,path):
        self.path=Path(path)
        self.f=self.path.open('rb')
        size=struct.unpack('<I',self.f.read(4))[0]
        if size>4096:raise ValueError('Not a GUID-header PVF')
        self.guid=self.f.read(size).decode('ascii')
        self.version,tree_size,crc,count=struct.unpack('<4I',self.f.read(16))
        tree=decrypt(self.f.read(tree_size),crc)
        self.data_offset=self.f.tell()
        self.files={}
        pos=0
        for _ in range(count):
            file_id,n=struct.unpack_from('<2I',tree,pos);pos+=8
            if n>4096:raise ValueError('Invalid PVF path length')
            name=tree[pos:pos+n].decode('utf-8',errors='replace');pos+=n
            length,crc,offset=struct.unpack_from('<3I',tree,pos);pos+=12
            self.files[name.lower()]=(file_id,length,crc,offset)
        self.strings=None

    def read(self,path):
        _,size,crc,offset=self.files[path.lower()]
        self.f.seek(self.data_offset+offset)
        return decrypt(self.f.read((size+3)&~3),crc)[:size]

    def string(self,index):
        if self.strings is None:
            self.strings=self.read('stringtable.bin')
        count=struct.unpack_from('<I',self.strings)[0]
        if index<0 or index>=count:return f'<bad-string:{index}>'
        a,b=struct.unpack_from('<2I',self.strings,4+index*4)
        return self.strings[4+a:4+b].decode('cp950',errors='replace').rstrip('\x00')

    def tokens(self,path):
        data=self.read(path)
        if (len(data)-2)%5:raise ValueError('Unexpected native script token length')
        out=[]
        for pos in range(2,len(data),5):
            t=data[pos];v=struct.unpack_from('<I',data,pos+1)[0]
            if t in (5,6,7,8,10):value=self.string(v)
            elif t in (3,4):value=struct.unpack_from('<f',data,pos+1)[0]
            else:value=struct.unpack_from('<i',data,pos+1)[0]
            out.append((t,v,value))
        return out

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('archive')
    parser.add_argument('path')
    parser.add_argument('--out')
    parser.add_argument('--tokens',action='store_true')
    a=parser.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    pvf=NativePvf(a.archive)
    if a.path not in pvf.files:
        print(json.dumps([p for p in pvf.files if a.path.lower() in p],ensure_ascii=False));return
    data=pvf.read(a.path)
    if a.out:Path(a.out).write_bytes(data)
    if a.tokens:print(json.dumps(pvf.tokens(a.path),ensure_ascii=False,indent=2))
    else:print(json.dumps({'guid':pvf.guid,'version':pvf.version,'files':len(pvf.files),'path':a.path,'bytes':len(data),'head_hex':data[:100].hex(),'head_text':data[:400].decode('utf-8',errors='replace')},ensure_ascii=False))

if __name__=='__main__':main()
