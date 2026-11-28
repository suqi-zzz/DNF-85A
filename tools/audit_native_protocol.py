"""Inventory the native85 protocol owners without treating a switch case as implemented business."""
import argparse
import json
from pathlib import Path
import re

ROOT = Path(__file__).resolve().parent.parent

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--out', default='_tmp/native-protocol-audit.json')
    parser.add_argument('--log', default='runtime85/logs/server.log')
    args = parser.parse_args()
    packet_types = (ROOT/'src/Native85Server/Protocol/PacketTypes.cs').read_text(encoding='utf-8-sig')
    commands = {int(value): name for name,value in re.findall(r'(ENUM_CMDPACKET_\w+)\s*=\s*(\d+)',packet_types)}
    notifications = {int(value): name for name,value in re.findall(r'(ENUM_NOTIPACKET_\w+)\s*=\s*(\d+)',packet_types)}
    host = (ROOT/'src/Native85Server/Runtime/ServerHost.cs').read_text(encoding='utf-8-sig')
    cases = set(re.findall(r'case\s+CommandType\.(ENUM_CMDPACKET_\w+)\s*(?=:|when\b)',host)) | {'ENUM_CMDPACKET_LOGIN'}
    reference = ROOT/'reference/85A-native-source/DOF-TAIWAN-SERVER-main/df_game_r/src'
    dispatcher = (reference/'infra/security/policy/packet_dispatcher.cpp').read_text(encoding='utf-8-sig')
    owners = dict(re.findall(r'dispatchers_\[(ENUM_CMDPACKET_\w+)\]\s*=\s*new\s+([\w:]+)',dispatcher))
    initializers = {1:['0x57ea40','0x55b830','0x93ebc0'],0:['0x5af3c0','0x58f8b0','0x93ecd0']}
    readers = {0:{},1:{}}
    for cls, functions in initializers.items():
        for function in functions:
            source = (ROOT/f'_tmp/registry-full-{function}.c').read_text(encoding='utf-8-sig')
            for opcode, handler in re.findall(r'sub_93EC80\(opcode: (\d+), handler: &?(\w+), context: 0\)',source):
                opcode = int(opcode)
                previous = readers[cls].get(opcode)
                if previous and previous['handler'] != handler:
                    raise ValueError(f'Conflicting native registrations: {cls}/{opcode}: {previous} and {handler}')
                readers[cls][opcode] = {'handler':handler,'initializer':function}
    # Registered at the PVF tutorial owner, after the ordinary ACK table.
    readers[1][143] = {'handler':'sub_137DA00','initializer':'sub_137DAB0 -> sub_93B000'}
    log_path = ROOT/args.log
    log = log_path.read_text(encoding='utf-8-sig') if log_path.exists() else ''
    observed = sorted(set(map(int,re.findall(r'RECV .*class=1 id=(\d+)',log))))
    records = []
    for opcode,name in sorted(commands.items()):
        records.append({'opcode':opcode,'name':name,'reference_owner':owners.get(name),
            'has_dispatch_case':name in cases,'client_ack_reader':readers[1].get(opcode),
            'observed':opcode in observed})
    output = {'baseline':'native85, full 32-bit registry keys; caller pseudocode cache refreshed',
        'warning':'Dispatch presence and a registered ACK do not prove business behavior or runtime acceptance.',
        'commands':records,'notifications':[{'opcode':n,'name':notifications.get(n),'client_reader':r} for n,r in sorted(readers[0].items())],
        'observed_without_dispatch':[row for row in records if row['observed'] and not row['has_dispatch_case']]}
    destination = ROOT/args.out; destination.parent.mkdir(parents=True,exist_ok=True)
    destination.write_text(json.dumps(output,ensure_ascii=False,indent=2)+'\n',encoding='utf-8')
    print(json.dumps({'command_definitions':len(records),'client_ack_readers':len(readers[1]),
        'client_notification_readers':len(readers[0]),'observed_without_dispatch':[(row['opcode'],row['name']) for row in output['observed_without_dispatch']],
        'output':str(destination)},ensure_ascii=False))

if __name__ == '__main__':
    main()
