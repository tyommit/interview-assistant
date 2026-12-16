using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Interview;

internal static class SessionChecks {
 sealed class FailedActivation:IOperation{
  public void GetActivateResult(out int hr,out object result){
   hr=unchecked((int)0x80004005);
   result=null;
  }
 }
 sealed class CapturePacket:ICapture{
  internal Action sized=delegate{},acquired=delegate{};
  internal int reads,releases;
  internal IntPtr buffer;
  internal uint status=2;
  public void GetNextPacketSize(out uint size){
   size=reads==0?240u:0u;
   sized();
  }
  public void GetBuffer(out IntPtr data,out uint size,out uint flags,out ulong position,out ulong time){
   ++reads;
   data=buffer;size=240;flags=status;position=time=0;
   acquired();
  }
  public void ReleaseBuffer(uint size){
   if(size!=240)throw new Exception("wrong frame count on release");
   ++releases;
  }
 }
 static void CaptureFormat(){
  var pcm=new byte[480];pcm[479]=128;
  var handle=GCHandle.Alloc(pcm,GCHandleType.Pinned);
  try{
   foreach(uint status in new uint[]{0,2}){
    var source=new CapturePacket{buffer=handle.AddrOfPinnedObject(),status=status};
    byte[] samples=null;
    Audio.StreamIn.ReadPackets(source,b=>samples=b,CancellationToken.None);
    if(samples==null||samples.Length!=480||Audio.Peak(samples)!=(status==2?0:32768)||source.releases!=1)
     throw new Exception("incorrect PCM16 or silent packet");
   }
  }finally{handle.Free();}
  Console.WriteLine("OK PCM16 peak, silent flag and packet release");
 }
 static void CaptureCancellation(){
  using(var stop=new CancellationTokenSource()){
   var source=new CapturePacket{acquired=stop.Cancel};
   Expect<OperationCanceledException>(()=>Audio.StreamIn.ReadPackets(source,b=>{throw new Exception("audio after cancel");},stop.Token),"pause while acquiring a packet");
   if(source.reads!=1||source.releases!=1)throw new Exception("packet not released after cancel");
  }
  using(var stop=new CancellationTokenSource()){
   var source=new CapturePacket{sized=stop.Cancel};
   Expect<OperationCanceledException>(()=>Audio.StreamIn.ReadPackets(source,b=>{throw new Exception("audio after cancel");},stop.Token),"pause while querying packet size");
   if(source.reads!=0||source.releases!=0)throw new Exception("acquired a new packet after pause");
  }
 }
 static void Expect<T>(Action run,string name) where T:Exception {
  try {run();}
  catch(T){Console.WriteLine("OK "+name);return;}
  throw new Exception(name);
 }
 static void MissingPackets(){
  var tail=new ZoomTail();
  var ct=CancellationToken.None;
  if(tail.Next(null,-1,0,ct)!=null)throw new Exception("padding before first speech");
  byte[] voice=new byte[480];voice[0]=100;
  int sent=0;
  var gate=new SpeechGate(b=>sent++);
  gate.Feed(tail.Next(voice,100,10,ct));
  if(tail.Next(null,-1,90,ct)!=null)throw new Exception("ordinary packet jitter padded");
  for(int t=130;t<2200;t+=10){
   var b=tail.Next(null,-1,t,ct);
   if(b!=null){
    if(Audio.Peak(b)!=0)throw new Exception("padding contains sound");
    gate.Feed(b);
   }
  }
  if(sent<16||sent>32)throw new Exception("missing VAD tail after last partial packet: "+sent);
  if(tail.Next(null,-1,10000,ct)!=null)throw new Exception("unbounded silence");
  tail.Next(voice,100,11000,ct);
  if(tail.Next(null,-1,16000,ct)==null||tail.Next(null,-1,16010,ct)!=null)
   throw new Exception("missing or burst padding after a scheduling delay");
  tail.Next(new byte[48000],0,16020,ct);
  if(tail.Next(null,-1,17000,ct)!=null)throw new Exception("real silence counted twice");
  tail.Next(voice,100,18000,ct);
  Expect<OperationCanceledException>(()=>tail.Next(null,-1,19000,new CancellationToken(true)),"no padding during pause");
  Console.WriteLine("OK bounded Zoom silence for missing packets");
 }
 static void TailCadence(){
  var ct=CancellationToken.None;
  var samples=new byte[1920];
  foreach(int period in new[]{10,11,13,15,16}){
   var tail=new ZoomTail();
   tail.Next(samples,500,0,ct);
   int count=0,previous=-100;
   for(int t=period;t<1600;t+=period){
    var b=tail.Next(null,-1,t,ct);
    if(b==null)continue;
    int expected=120+40*count;
    if(t<expected||t>=expected+period||t-previous<24||b.Length!=1920)
     throw new Exception("silence drift: poll="+period+" block="+count+" expected="+expected+" actual="+t);
    previous=t;count++;
   }
   if(count!=25)throw new Exception("unexpected silence length");
  }
  var stalled=new ZoomTail();
  stalled.Next(samples,500,0,ct);
  if(stalled.Next(null,-1,510,ct)==null||stalled.Next(null,-1,549,ct)!=null||
     stalled.Next(null,-1,550,ct)==null)throw new Exception("late poll must reset cadence");
  Console.WriteLine("OK Zoom tail keeps 40 ms cadence despite 10-16 ms polling and cannot burst after stalls");
 }
 static void ReturningPackets(){
  var ct=CancellationToken.None;
  foreach(int now in new[]{377,455}){
   foreach(bool mixed in new[]{false,true}){
    var tail=new ZoomTail();
    int bytes=0;
    tail.Next(new byte[]{42,0},42,0,ct);
    for(int ms=13;ms<now;ms+=13){
     var fill=tail.Next(null,-1,ms,ct);
     if(fill!=null)bytes+=fill.Length;
    }
    var real=new byte[120*48];
    if(mixed){real[110*48]=71;real[real.Length-1]=1;}
    var resumed=tail.Next(real,Audio.Peak(real),now,ct);
    if(resumed==null||bytes+resumed.Length!=now*48)
     throw new Exception("padded silence overlap: now="+now+" sent="+(bytes+(resumed==null?0:resumed.Length))/48);
    if(mixed&&!resumed.Skip(resumed.Length-480).SequenceEqual(real.Skip(real.Length-480)))
     throw new Exception("lost resumed speech");
    Console.WriteLine("OK no overcount on delayed packet ms="+now+" mixed="+mixed);
   }
  }
  var state=new ZoomTail();
  var speech=new byte[480*12];speech[0]=1;
  state.Next(speech,300,0,ct);
  for(int t=13;t<377;t+=13)state.Next(null,-1,t,ct);
  if(!ReferenceEquals(state.Next(speech,1,377,ct),speech))throw new Exception("quiet onset trimmed");
  Console.WriteLine("OK never trim a nonzero sample when audio resumes");
  var late=new ZoomTail();
  late.Next(new byte[]{42,0},42,0,ct);
  int delivered=0;
  for(int t=10;t<=1090;t+=10){
   var block=late.Next(null,-1,t,ct);
   if(block!=null)delivered+=block.Length;
  }
  var silence=late.Next(new byte[140*48],0,1100,ct);
  if(silence==null||delivered+silence.Length!=1100*48)
   throw new Exception("overlap after padding cap: sent="+(delivered+(silence==null?0:silence.Length))/48);
  var next=new byte[90*48];next[80*48]=55;
  var back=late.Next(next,55,1140,ct);
  if(back==null||back.Length!=40*48||!back.SequenceEqual(next.Skip(50*48)))
   throw new Exception("repeated overlap after padding cap");
  Console.WriteLine("OK compensate two returning packets after one second of padding");
 }
 static void SparseSilence(){
  var ct=CancellationToken.None;
  var tail=new ZoomTail();
  var voice=new byte[1920];voice[0]=100;
  int sent=0;
  var gate=new SpeechGate(b=>sent++);
  gate.Feed(tail.Next(voice,100,0,ct));
  // Poll every 10 ms. Only one 10 ms packet out of ten arrives after the last word.
  for(int ms=10;ms<=900;ms+=10){
   var b=tail.Next(ms%100==0?new byte[480]:null,0,ms,ct);
   if(b!=null)gate.Feed(b);
  }
  int quiet=(sent-1)*40;
  if(quiet<580||quiet>900)throw new Exception("sparse packets: "+quiet+" ms of silence after 900 ms");
  Console.WriteLine("OK sparse packets deliver VAD silence ("+quiet+" ms after 900 ms)");
 }
 static void DemoLanguages(){
  var session=new Session();
  if(session.English||session.DemoLanguage!="ru"||session.DemoQuestion!="В чём разница между HDD и SSD?")
   throw new Exception("unexpected default demo language");
  session.English=true;
  if(session.DemoLanguage!="en"||session.DemoQuestion!="What is the difference between an HDD and an SSD?")
   throw new Exception("English demo must use an English question and voice");
  Console.WriteLine("OK demo voice and question follow the session language");
 }
 internal static void Run(){
  DemoLanguages();
  MissingPackets();
  TailCadence();
  ReturningPackets();
  SparseSilence();
  CaptureFormat();
  CaptureCancellation();
  using(var stop=new CancellationTokenSource()){
   stop.Cancel();
   var session=new Session();
   session.State=s=>{throw new Exception("Cancelled session started preparing audio");};
   Expect<OperationCanceledException>(()=>session.Run("",true,stop.Token).GetAwaiter().GetResult(),"stop before audio preparation");
  }
  using(var stop=new CancellationTokenSource()){
   var session=new Session();
   session.State=s=>{
    if(s!="Готовлю тест"||stop.IsCancellationRequested)throw new Exception("session advanced after demo pause");
    stop.Cancel();
   };
   Expect<OperationCanceledException>(()=>session.Run("",true,stop.Token).GetAwaiter().GetResult(),"pause during demo preparation without a Windows voice");
  }
  Session.CheckRoots(new[]{11},new[]{11});
  Expect<Failure>(()=>Session.CheckRoots(new[]{11},new int[0]),"stop if Zoom closes");
  Expect<IOException>(()=>Session.CheckRoots(new[]{11},new[]{12}),"retry if Zoom changes process");
  using(var stop=new CancellationTokenSource()){
   var pending=new Completion();
   stop.CancelAfter(25);
   Expect<OperationCanceledException>(()=>pending.Wait(stop.Token),"cancel a pending Windows audio activation");
   // Windows may finish activating after the capture thread has already left.
   pending.ActivateCompleted(new FailedActivation());
   var completed=new Completion();
   completed.ActivateCompleted(new FailedActivation());
   Expect<OperationCanceledException>(()=>completed.Wait(stop.Token),"cancel wins against simultaneous audio failure");
  }
  var failure=new Completion();
  failure.ActivateCompleted(new FailedActivation());
  Expect<COMException>(()=>failure.Wait(CancellationToken.None),"preserve an uncancelled Windows audio failure");
 }
}
