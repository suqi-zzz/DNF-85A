"""Generate native packet names/values directly, retaining implicit C++ values."""
import hashlib
from pathlib import Path
import re

root=Path(__file__).resolve().parent.parent
source=root/'reference/85A-native-source/DOF-TAIWAN-SERVER-main/df_game_r/src/infra/network/packet/PacketEnum.h'
raw=source.read_bytes()
text=raw.decode('utf-8-sig')
text=re.sub(r'/\*.*?\*/','',text,flags=re.S)
text=re.sub(r'//[^\n]*','',text)
parts=['// Generated directly from the supplied 85A PacketEnum.h.\n'
       '// Source SHA256: '+hashlib.sha256(raw).hexdigest()+'\n'
       'namespace Native85Server.Protocol;\n']
for cpp_name,cs_name in [('ENUM_CMDPACKET','CommandType'),('ENUM_NOTIPACKET','NotificationType')]:
    match=re.search(r'\benum\s+'+cpp_name+r'(?:\s*:\s*[\w:]+)?\s*\{(.*?)\}',text,re.S)
    if not match:raise ValueError('Missing native enum '+cpp_name)
    value=-1
    rows=[]
    for declaration in match.group(1).split(','):
        declaration=declaration.strip()
        if not declaration:continue
        m=re.fullmatch(r'([A-Za-z_]\w*)\s*(?:=\s*(0x[\da-fA-F]+|\d+))?',declaration)
        if not m:raise ValueError('Unsupported native enum declaration: '+declaration)
        value=int(m.group(2),0) if m.group(2) else value+1
        rows.append((m.group(1),value))
    parts.append('internal enum '+cs_name+' : ushort\n{\n'+''.join(
        f'    {name} = {number},\n' for name,number in rows)+'}\n')
    print(cs_name,'entries='+str(len(rows)),'END='+str(value))
(root/'src/Native85Server/Protocol/PacketTypes.cs').write_text('\n'.join(parts),encoding='utf-8')
