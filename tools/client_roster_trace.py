"""Observe the current 85A USERINFO reader and UI readiness without writes."""
from client_lobby_trace import main
import client_lobby_trace

client_lobby_trace.SCRIPT = r'''
let frameObject=null, last='',lastAction='',lastActionTime=0;
function snapshot(p) {
  return {object:p.toString(),ready:p.add(0x3c).readU8(),pending:p.add(0x6c).readU8(),
    count:p.add(0x48).readPointer().sub(p.add(0x44).readPointer()).toInt32()/4};
}
Interceptor.attach(ptr('0x138d910'),{
  onEnter(){
    frameObject=this.context.ecx;
    const s=JSON.stringify(snapshot(frameObject));
    if(s!==last){last=s;send({event:'visible-role-window',...snapshot(frameObject)});}
  }
});
Interceptor.attach(ptr('0x93e4d0'),{
  onEnter(args){
    this.id=args[0].add(1).readU16();
    if(this.id!==2)return;
    this.frame=args[0];this.body=args[1];
    send({event:'roster-before-inflate',length:this.frame.add(3).readU32(),
      prefix:Array.from(new Uint8Array(args[1].readByteArray(16)))});
  },
  onLeave(value){
    if(this.id===2)send({event:'roster-after-inflate',success:value.toUInt32()&255,
      length:this.frame.add(3).readU32(),
      body:Array.from(new Uint8Array(this.body.readByteArray(this.frame.add(3).readU32()-15)))});
  }
});
Interceptor.attach(ptr('0x13de5c0'),{
  onEnter(args){this.id=args[0].toUInt32();},
  onLeave(value){if(this.id===2)send({event:'antibot-downlist-check',id:this.id,result:value.toInt32()});}
});
Interceptor.attach(ptr('0x93b090'),{
  onEnter(args){this.id=args[0].add(1).readU16();if(this.id===2)send({event:'roster-dispatch-enter'});},
  onLeave(value){if(this.id===2)send({event:'roster-dispatch-leave',result:value.toInt32()});}
});
Interceptor.attach(ptr('0x737640'),{
  onEnter(){send({event:'userinfo-reader-enter'});},
  onLeave(){send({event:'userinfo-reader-leave'});}
});
Interceptor.attach(ptr('0x138c9c0'),{
  onEnter(){this.window=this.context.ecx;send({event:'roster-finalize-enter',...snapshot(this.window)});},
  onLeave(){send({event:'roster-finalize-leave',...snapshot(this.window)});}
});
for(const address of ['0x14502a0','0x1450370']) {
  Interceptor.attach(ptr(address),{
    onEnter(){this.caller=this.returnAddress.toString();this.button=this.context.ecx;},
    onLeave(value){
      if((value.toUInt32()&255)===0||frameObject===null)return;
      const pc=Number(this.caller);
      if(pc<0x1380000||pc>0x1395000)return;
      const offsets=[0x78,0x7c,0x80,0x84,0x88,0x180,0x1a4,0x1a8].filter(offset=>{
        try{return frameObject.add(offset).readPointer().equals(this.button);}catch(e){return false;}
      });
      const key=address+this.caller+this.button.toString(), now=Date.now();
      if(key===lastAction&&now-lastActionTime<1000)return;
      lastAction=key;lastActionTime=now;
      send({event:'role-ui-action',method:address,caller:this.caller,
        button:this.button.toString(),offsets,...snapshot(frameObject)});
    }
  });
}
send({ready:true,pid:Process.id,policy:'observation-only'});
'''

if __name__ == '__main__':
    main()
