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
        self._string_table = None

    def read(self,path):
        _,size,crc,offset=self.files[path.lower()]
        self.f.seek(self.data_offset+offset)
        return decrypt(self.f.read((size+3)&~3),crc)[:size]

    def _read_string_table(self):
        data = self.read('stringtable.bin')
        if len(data) < 8:
            raise ValueError('PVF string table is truncated')
        count, origin = struct.unpack_from('<Ii', data)
        data_start = (count + 2) * 4
        if data_start > len(data):
            raise ValueError('PVF string offset table is truncated')

        # The native importer uses adjacent offsets as lengths and reads the
        # string bytes immediately after the offset table.
        previous = origin
        offsets = struct.iter_unpack('<i', memoryview(data)[8:data_start])
        for index, (offset,) in enumerate(offsets):
            if offset < previous or offset - origin > len(data) - data_start:
                raise ValueError(f'Invalid PVF string range at index {index}')
            previous = offset
        return data, count, data_start, origin

    def string(self, index):
        if self._string_table is None:
            self._string_table = self._read_string_table()
        data, count, data_start, origin = self._string_table
        if not 0 <= index < count:
            raise ValueError(f'PVF string index out of range: {index}')

        start, end = struct.unpack_from('<2i', data, 4 + index * 4)
        start = data_start + (start - origin)
        end = min(data_start + (end - origin), start + 1023)
        terminator = data.find(b'\0', start, end)
        if terminator != -1:
            end = terminator
        return data[start:end].decode('cp950', errors='replace')

    def _compiled_tokens(self, path, *, included):
        data = self.read(path)
        has_header = data.startswith(b'\xb0\xd0')
        if not has_header and not included:
            raise ValueError(f'Not a compiled PVF script: {path}')
        pos = 2 if has_header else 0
        while pos < len(data):
            kind = data[pos]
            if kind == 0:
                if pos + 1 != len(data):
                    raise ValueError(f'PVF script contains data after EOF: {path}')
                return
            if kind == 1 or kind > 11:
                raise ValueError(f'Unknown PVF script token: {path} @{pos}')
            if kind == 11:
                if len(data) - pos < 6 or data[pos + 1] != 7:
                    raise ValueError(f'Truncated PVF script include: {path} @{pos}')
                index, = struct.unpack_from('<I', data, pos + 2)
                yield kind, index, self.string(index)
                pos += 6
                continue
            if len(data) - pos < 5:
                raise ValueError(f'Truncated PVF script token: {path} @{pos}')
            raw, = struct.unpack_from('<I', data, pos + 1)
            if kind in (5, 6, 7, 8, 10):
                value = self.string(raw)
            elif kind == 4:
                value, = struct.unpack_from('<f', data, pos + 1)
            else:
                value, = struct.unpack_from('<i', data, pos + 1)
            yield kind, raw, value
            pos += 5

    def resolve_server_script(self, path):
        path = path.replace('\\', '/')
        if path.lower() in self.files:
            return path
        directory, slash, leaf = path.rpartition('/')
        server_path = directory + '/(r)' + leaf
        if slash and server_path.lower() in self.files:
            return server_path
        raise KeyError(path)

    def tokens(self, path):
        path = self.resolve_server_script(path)
        ancestors = {path.lower()}
        streams = [(path, self._compiled_tokens(path, included=False))]
        out = []
        while streams:
            current, tokens = streams[-1]
            token = next(tokens, None)
            if token is None:
                streams.pop()
                ancestors.remove(current.lower())
            elif token[0] == 11:
                child = token[2].replace('\\', '/')
                if not child.strip():
                    raise ValueError(f'Empty PVF script include path: {current}')
                child = self.resolve_server_script(child)
                identity = child.lower()
                if identity in ancestors:
                    raise ValueError(f'Circular PVF script include: {child}')
                ancestors.add(identity)
                streams.append((child, self._compiled_tokens(child, included=True)))
            else:
                out.append(token)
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
    path = a.path.replace('\\', '/')
    if a.tokens:
        try:
            path = pvf.resolve_server_script(path)
        except KeyError:
            pass
    if path.lower() not in pvf.files:
        print(json.dumps([p for p in pvf.files if a.path.lower() in p],ensure_ascii=False));return
    data=pvf.read(path)
    if a.out:Path(a.out).write_bytes(data)
    if a.tokens:print(json.dumps(pvf.tokens(a.path),ensure_ascii=False,indent=2))
    else:print(json.dumps({'guid':pvf.guid,'version':pvf.version,'files':len(pvf.files),'path':a.path,'bytes':len(data),'head_hex':data[:100].hex(),'head_text':data[:400].decode('utf-8',errors='replace')},ensure_ascii=False))

if __name__=='__main__':main()
