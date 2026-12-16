using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
namespace Interview {
class Failure:Exception{ internal Failure(string reason):base(reason){} }
static class Audio {
 internal static int[] ZoomRoots(){
  if(Harness.test=="replaced"&&Harness.opened==2)return new[]{101,103};
  return new[]{101,102};
 }
 internal static int Peak(byte[] b){return 20;}
 internal class StreamIn:IDisposable{
  internal StreamIn(int pid,CancellationToken token=default(CancellationToken)){
   ++Harness.streams;
   ++Harness.opened;
   if(Harness.test=="activate")Harness.stop.Cancel();
  }
  internal void Read(Action<byte[]> receive,CancellationToken token=default(CancellationToken)){
   if(Harness.test=="device"||Harness.test=="release")
    throw new COMException("device invalidated",Harness.Invalidated);
   receive(new byte[1920]);
   if(Harness.test=="read")Harness.stop.Cancel();
  }
  public void Dispose(){
   if(--Harness.streams==1&&Harness.test=="release")throw new InvalidComObjectException("stale stream");
  }
 }
}
class Realtime:IDisposable{
 internal Action<string> State,Trace,Outcome;
 internal bool English;
 internal Func<bool> AllQuestions;
 internal Func<bool> Expanded;
 internal Action<string,string,bool> Text;
 internal Action Completed;
 internal int Sent=0,Answers=0;
 internal Realtime Gate {get{return this;}}
 readonly TaskCompletionSource<bool> firstAudio=new TaskCompletionSource<bool>();
 internal void Feed(byte[] data){
  ++Sent;Harness.sent++;
  firstAudio.TrySetResult(true);
  if(Harness.test=="replaced")Harness.stop.Cancel();
 }
 internal async Task Open(string model,CancellationToken ct,string prior=""){
  if(English!=(Harness.test=="prior"))throw new Exception("wrong language before connecting");
  if(Harness.test=="connect"){
   Harness.stop.Cancel();
   if(!Harness.aborted)throw new Exception("no abort during Open");
  }
  if(Harness.test=="prior"){
   if(prior!="previous")throw new Exception("lost context");
   if(Expanded==null||!Expanded())throw new Exception("missing expanded mode on session transport");
   Harness.stop.Cancel();
  }
  await Task.FromResult(0);
 }
 internal async Task ReadLoop(CancellationToken token){
  Interlocked.Increment(ref Harness.workers);
  if(Harness.test=="reader")Harness.stop.Cancel();
  if(Harness.test=="speech"||Harness.test=="answer"){
   await firstAudio.Task;
   State("Слышу речь");
   if(Harness.test=="answer")State("Обрабатываю");
  }
  await Task.Delay(-1,token);
 }
 internal Task WriteLoop(CancellationToken token){
  Interlocked.Increment(ref Harness.workers);
  return Task.Delay(-1,token);
 }
 internal void Abort(){Harness.aborted=true;}
 public void Dispose(){}
}
class Harness {
 internal const int Invalidated=unchecked((int)0x88890004);
 internal static string test;
 internal static CancellationTokenSource stop;
 internal static bool aborted;
 internal static int sent,streams,opened,workers;
 static int Main(){
  var watchdog=new Thread(()=>{Thread.Sleep(5000);Console.WriteLine("FAIL deadlock");Environment.Exit(7);});watchdog.IsBackground=true;watchdog.Start();int errors=0;
  foreach(string name in new[]{"connect","activate","read","prior","replaced","connected","reader","speech","answer","device","release"}){
   test=name;aborted=false;sent=streams=opened=workers=0;
   using(stop=new CancellationTokenSource(2000)){
    try{
     var session=new Session();
     if(name=="prior"){session.English=true;session.Expanded=()=>true;}
     bool listening=false,paused=false;
     session.State=s=>{
      if(name=="connected"&&s=="Подключаю звук Zoom")stop.Cancel();
      if((name=="speech"&&s=="Слышу речь")||(name=="answer"&&s=="Обрабатываю")){
       paused=true;
       stop.Cancel();
      }
      if(s!="Слушаю Zoom")return;
      if(streams!=2)throw new Exception("listening before audio activation");
      listening=true;
     };
     var prior=typeof(Session).GetField("Prior",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
     if(prior!=null)prior.SetValue(session,"previous");
     try{session.Run("test",false,stop.Token).GetAwaiter().GetResult();}
     catch(OperationCanceledException){if(!stop.IsCancellationRequested)throw;}
     catch(COMException ex){
      if((name!="device"&&name!="release")||ex.HResult!=Invalidated||!aborted||streams!=0||opened!=2||sent!=0)throw;
      Console.WriteLine("OK "+name+" preserves device invalidation, releases both streams");
      continue;
     }
     catch(IOException){
      if(name!="replaced"||!aborted||streams!=0||opened!=2||sent!=0||listening)throw;
      Console.WriteLine("OK changed Zoom roots cannot enter listening or feed stale audio");
      continue;
     }
     if(name=="replaced")throw new Exception("expected reconnect before listening="+listening+", sent="+sent);
     if(name=="device"||name=="release")throw new Exception("device invalidation was lost");
     if(name=="connected"&&(!aborted||workers!=0))throw new Exception("workers started after pause: "+workers);
     if(name=="reader"&&(!aborted||workers!=1))throw new Exception("writer started after reader cancellation");
     if(name=="speech"||name=="answer"){
      if(!paused||!aborted||streams!=0||!listening||sent!=1)throw new Exception("pause did not stop capture");
      Console.WriteLine("OK pause during "+name+" after a single block");
      continue;
     }
     if(!stop.IsCancellationRequested||sent!=0||streams!=0||opened>(name=="activate"?1:name=="read"?2:0))
      throw new Exception("unexpected capture, opened="+opened+", active="+streams+", sent="+sent);
     Console.WriteLine("OK "+name);
    }catch(Exception ex){Console.WriteLine("FAIL "+name+" "+ex.Message);errors++;}
   }
  }
  return errors;
 }
}
}




