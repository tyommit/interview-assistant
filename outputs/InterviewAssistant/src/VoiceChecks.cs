using System;
using System.Threading;
using System.Threading.Tasks;

namespace Interview {
internal static class VoiceChecks {
 [STAThread] static int Main(){
  try{Run();MicChecks.Run();RepeatChecks.Run();return 0;}
  catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
 }
 static void Check(bool value,string name){
  if(!value)throw new Exception(name);
  Console.WriteLine("OK "+name);
 }
 sealed class Input:IMicInput {
  readonly Action<Action<byte[]>> read;
  readonly Action close;
  internal Input(Action<Action<byte[]>> read,Action close){this.read=read;this.close=close;}
  public void Read(Action<byte[]> emit,CancellationToken ct){read(emit);}
  public void Dispose(){close();}
 }
 static byte[] Tone(){
  byte[] b=new byte[24000];
  for(int i=0;i<b.Length/2;i++)Buffer.BlockCopy(BitConverter.GetBytes((short)(2000*Math.Sin(i*.09))),0,b,i*2,2);
  return b;
 }
 static void ReleaseEvents(){
  byte[] tone=Tone();
  var delayed=new VoiceRepeat{RequireRelease=true};
  int sent=0;
  delayed.Open=ct=>new Input(emit=>{
   int upTime=unchecked(Environment.TickCount-40);
   emit(tone);
   if(delayed.Tracking)F3Release.Transition(delayed,0x72,true,upTime);
   if(delayed.Tracking)F3Release.Transition(delayed,0x11,false);
  },()=>{});
  delayed.Select(VoiceMode.Key);delayed.Press(()=>true);
  delayed.Poll(()=>0,(pcm,id,ct)=>{sent++;return Task.FromResult(true);},CancellationToken.None);
  Check(sent==0,"delayed F3 release cannot authorize newer PCM, submitted="+sent);
  foreach(string stage in new[]{"before","opening","between","modified","missed","normal","unrelated"}){
   var voice=new VoiceRepeat{RequireRelease=true};
   bool held=true;
   int opens=0,reads=0,posts=0,n=0;
   Action up=()=>{held=false;F3Release.Transition(voice,0x72,true);};
   Action hidden=()=>{up();held=true;};
   voice.Open=ct=>{
    opens++;
    if(stage=="opening")hidden();
    return new Input(emit=>{
     reads++;
     if(stage=="unrelated"){F3Release.Transition(voice,0x71,true);F3Release.Transition(voice,0x72,false);}
     emit(tone);
     if(stage=="between"){hidden();emit(tone);}
     if(stage=="modified")F3Release.Transition(voice,0x11,false);
     if(stage=="missed")held=false;else up();
    },()=>{});
   };
   voice.Select(VoiceMode.Key);voice.Press(()=>held);
   if(stage=="before")hidden();
   voice.Poll(()=>0,(pcm,id,ct)=>{posts++;n=pcm.Length;return Task.FromResult(true);},CancellationToken.None);
   bool good=stage=="before"?opens==0&&posts==0:stage=="opening"?opens==1&&reads==0&&posts==0:
    stage=="normal"||stage=="between"||stage=="unrelated"?posts==1&&n==tone.Length:posts==0;
   Check(good,"F3 release event "+stage+" opens="+opens+" reads="+reads+" posted="+posts+" bytes="+n);
   Check(!voice.Tracking,"F3 stops handling input when capture ends "+stage);
  }
 }
 internal static void Run(){
  ReleaseEvents();
  byte[] tone=Tone();
  bool down=true;
  int staleOpens=0;
  var tap=new VoiceRepeat();
  tap.Open=ct=>{staleOpens++;return new Input(emit=>{emit(tone);down=false;},()=>{});};
  tap.Select(VoiceMode.Key);tap.Press(()=>down);
  down=false;
  Action poll=()=>tap.Poll(()=>0,(data,id,token)=>Task.FromResult(true),CancellationToken.None);
  poll();down=true;poll();
  Check(staleOpens==0,"a released tap cannot arm a later unrelated keypress");
  var batch=new VoiceRepeat();
  bool pressed=true;
  int length=0;
  batch.Open=ct=>new Input(emit=>{emit(tone);pressed=false;emit(tone);},()=>{});
  batch.Select(VoiceMode.Key);batch.Press(()=>pressed);
  batch.Poll(()=>0,(data,id,token)=>{length=data.Length;return Task.FromResult(true);},CancellationToken.None);
  Check(length==tone.Length,"F3 release inside one WASAPI poll discards later packets");
  pressed=true;
  bool busy=false;
  batch.Feedback=(ticket,msg,on)=>{if(msg!=null&&msg.Contains("ответа"))busy=true;};
  batch.Press(()=>pressed);
  batch.Poll(()=>0,(data,id,token)=>Task.FromResult(false),CancellationToken.None);
  Check(busy,"manual repeat rejected while busy is not silently lost");
  using(var stop=new CancellationTokenSource()){
   var arm=new VoiceRepeat();
   arm.Select(VoiceMode.Auto);
   arm.Open=ct=>new Input(emit=>{emit(tone);emit(new byte[48000]);},()=>{});
   bool revoked=false;
   arm.Poll(()=>3,(audio,id,token)=>{
    arm.Select(VoiceMode.Off);
    revoked=token.IsCancellationRequested;
    token.ThrowIfCancellationRequested();
    return Task.FromResult(true);
   },stop.Token);
   Check(revoked&&!stop.IsCancellationRequested,"switching off revokes queued repeat without stopping Zoom");
  }
  foreach(string kind in new[]{"off","key","auto","pause","switch","superseded","error","silence","reconnect","no-window"}){
   using(var stop=new CancellationTokenSource()){
    var state=new VoiceRepeat();
    bool held=true,missed=false;
    int opened=0,closed=0,sent=0;long window=kind=="no-window"?0:5;
    state.Open=ct=>{
     opened++;
     if(kind=="error")throw new UnauthorizedAccessException();
     return new Input(emit=>{
      emit(kind=="silence"?new byte[tone.Length]:tone);
      if(kind=="pause")stop.Cancel();
      if(kind=="switch")state.Select(VoiceMode.Off);
      if(kind=="superseded")window=6;
      if(kind=="auto")emit(new byte[48000]);
      held=false;
     },()=>closed++);
    };
    state.Feedback=(revision,msg,on)=>{if(!on && msg!=null && msg.Contains("недоступен"))missed=true;};
    var mode=kind=="off"?VoiceMode.Off:kind=="auto"||kind=="superseded"||kind=="no-window"?VoiceMode.Auto:VoiceMode.Key;
    state.Select(mode);
    if(mode==VoiceMode.Key)state.Press(()=>held);
    if(kind=="reconnect")state.Select(VoiceMode.Off);
    Func<byte[],long,CancellationToken,Task<bool>> post=(audio,id,ct)=>{
     if(closed!=1||ct.IsCancellationRequested||audio.Length<1000||id!=(kind=="auto"?5:0))throw new Exception("bad handoff");
     sent++;return Task.FromResult(true);
    };
    Action cycle=()=>state.Poll(()=>window,post,stop.Token);
    try{cycle();if(kind!="superseded")cycle();}
    catch(OperationCanceledException){if(kind!="pause")throw;}
    int expected=kind=="key"||kind=="auto"?1:0;
    Check(sent==expected && (kind!="error"?opened==closed:missed&&opened==1)&&
          opened==(kind=="off"||kind=="no-window"||kind=="reconnect"?0:1),
          "microphone routing "+kind+" opens="+opened+" sends="+sent);
   }
  }
 }
}
}
