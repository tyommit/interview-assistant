using System;
using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
#if !PORTABLE_DESKTOP
using System.Speech.Synthesis;
using System.Speech.AudioFormat;
#endif
using System.Runtime.InteropServices;
namespace Interview {
internal sealed class ZoomTail {
 // PCM16 mono at 24 kHz. One second covers VAD silence and a partial final block.
 const int BytesPerMs=48;
 readonly byte[] silence=new byte[40*BytesPerMs];
 long nextDueBytes,tailStart;
 // Padding stops at one second. Late batches can still overlap past that cap.
 long deliveredBytes=1000*BytesPerMs;
 int padded;
 byte[] RemoveOverlap(byte[] samples,long nowBytes){
  // A delayed WASAPI batch may cover time we already filled. Only its
  // digital-zero prefix can overlap. A quiet nonzero sample is still audio.
  long excess=deliveredBytes+samples.Length-(nowBytes-tailStart);
  if(excess<=0)return samples;
  int limit=(int)Math.Min(excess,Math.Min(samples.Length,padded));
  int skip=0;
  while(skip+1<limit&&samples[skip]==0&&samples[skip+1]==0)skip+=2;
  if(skip==0)return samples;
  padded-=skip;
  if(skip==samples.Length)return null;
  var suffix=new byte[samples.Length-skip];
  Buffer.BlockCopy(samples,skip,suffix,0,suffix.Length);
  return suffix;
 }
 internal byte[] Next(byte[] samples,int peak,long now,CancellationToken ct){
  ct.ThrowIfCancellationRequested();
  long elapsedBytes=now*BytesPerMs;
  if(samples!=null){
   if(padded>0){
    samples=RemoveOverlap(samples,elapsedBytes);
    if(samples==null)return null;
   }
   if(peak>12){tailStart=elapsedBytes;padded=0;deliveredBytes=0;}
   else deliveredBytes+=samples.Length;
   // A short silent packet covers only its own duration, not the gap before it.
   long due=elapsedBytes+120*BytesPerMs;
   nextDueBytes=peak>12?due:Math.Min(due,nextDueBytes+samples.Length);
   return samples;
  }
  if(deliveredBytes>=1000*BytesPerMs||elapsedBytes<nextDueBytes)return null;
  // Preserve the original cadence through one late Windows poll. After a
  // larger stall rebase on now rather than replaying missed packets in a burst.
  if(elapsedBytes-nextDueBytes>16*BytesPerMs)nextDueBytes=elapsedBytes;
  nextDueBytes+=silence.Length;
  deliveredBytes+=silence.Length;
  padded+=silence.Length;
  return silence;
 }
}
internal partial class Session{
 internal bool English=false;
 internal string Prior="";
 internal Func<bool> AllQuestions=()=>false;
 internal Func<bool> Expanded=()=>false;
 internal Action<string> Outcome=delegate{};
 internal Action<string> State=delegate{};
 internal Action<string,string,bool> Text=delegate{};
 internal Action<int> Level=delegate{};
 internal Action<Realtime,CancellationToken> RepeatCapture {get;set;}
 internal Action<string> Trace=delegate{};
 internal const string TestQuestion="В чём разница между HDD и SSD?";
 internal const string EnglishTestQuestion="What is the difference between an HDD and an SSD?";
 internal string DemoQuestion {get{return English?EnglishTestQuestion:TestQuestion;}}
 internal string DemoLanguage {get{return English?"en":"ru";}}
#if !PORTABLE_DESKTOP
 internal static byte[] Voice(string question){
  return VoiceAsync(question,CancellationToken.None).GetAwaiter().GetResult();
 }
 internal static Task<byte[]> VoiceAsync(string question,CancellationToken stop){
  return VoiceAsync(question,stop,"ru");
 }
 static Task<byte[]> VoiceAsync(string question,CancellationToken stop,string language){
  // SAPI raises completion on its creator's context. Keep it off the dispatcher.
  return Task.Run(()=>Synthesize(question,stop,language),stop);
 }
 static async Task<byte[]> Synthesize(string question,CancellationToken stop,string language){
  stop.ThrowIfCancellationRequested();
  using(var buffer=new MemoryStream())
  using(var voice=new SpeechSynthesizer()){
   stop.ThrowIfCancellationRequested();
   var selected=voice.GetInstalledVoices().FirstOrDefault(v=>v.Enabled&&v.VoiceInfo.Culture.TwoLetterISOLanguageName==language);
   stop.ThrowIfCancellationRequested();
   if(selected==null)throw new Failure(language=="en"?
    "The test requires an English Windows voice. Zoom audio works without it.":
    "Для теста нужен русский голос Windows. Звук Zoom от него не зависит.");
   voice.SelectVoice(selected.VoiceInfo.Name);
   stop.ThrowIfCancellationRequested();
   voice.SetOutputToAudioStream(buffer,new SpeechAudioFormatInfo(24000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
   var finished=new TaskCompletionSource<SpeakCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
   var paused=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   voice.SpeakCompleted+=(sender,e)=>finished.TrySetResult(e);
   stop.ThrowIfCancellationRequested();
   voice.SpeakAsync(question);
   // Cancel on the worker, then wait for SAPI to release the stream before disposal.
   using(stop.Register(()=>paused.TrySetResult(true))){
    if(await Task.WhenAny(finished.Task,paused.Task).ConfigureAwait(false)==paused.Task)
     voice.SpeakAsyncCancelAll();
    var result=await finished.Task.ConfigureAwait(false);
    stop.ThrowIfCancellationRequested();
    if(result.Error!=null)throw result.Error;
    if(result.Cancelled)throw new Failure("Windows прервала синтез тестового вопроса.");
   }
   voice.SetOutputToNull();
   stop.ThrowIfCancellationRequested();
   return buffer.ToArray();
  }
 }
#endif
 void TestSource(Realtime api,byte[] voice,CancellationToken ct){

  for(int i=0;i<voice.Length+72000;i+=1920){
   ct.ThrowIfCancellationRequested();
   var b=new byte[1920];
   if(i<voice.Length)Buffer.BlockCopy(voice,i,b,0,Math.Min(1920,voice.Length-i));
   Level(Audio.Peak(b));ct.ThrowIfCancellationRequested();api.Gate.Feed(b);
   if(i<voice.Length&&i+1920>=voice.Length)Trace("end of sample");
   ct.WaitHandle.WaitOne(40);
  }
  if(!ct.WaitHandle.WaitOne(18000))throw new Failure("Тест не получил ответ. Проверьте подключение и доступ к модели.");
 }
#if !PORTABLE_DESKTOP
 internal static void CheckRoots(int[] pids,int[] current){
  if(current.Length==0)throw new Failure("Zoom закрыт. Откройте встречу и запустите прослушивание снова.");
  if(!current.SequenceEqual(pids))throw new IOException("Состав процессов Zoom изменился.");
 }
 void ZoomSource(Realtime api,int[] pids,CancellationToken ct){
  var inputs=new System.Collections.Generic.List<Audio.StreamIn>();
  try{
   ct.ThrowIfCancellationRequested();
   CheckRoots(pids,Audio.ZoomRoots());
   foreach(var id in pids){
    ct.ThrowIfCancellationRequested();
    inputs.Add(new Audio.StreamIn(id,ct));
   }
   ct.ThrowIfCancellationRequested();
   // Windows activation can outlive the Zoom processes selected before it.
   CheckRoots(pids,Audio.ZoomRoots());
   ct.ThrowIfCancellationRequested();
   State("Слушаю Zoom");
   var check=Stopwatch.StartNew();var meter=Stopwatch.StartNew();
   var elapsed=Stopwatch.StartNew();var tail=new ZoomTail();
   int peak=0;
   while(!ct.IsCancellationRequested){
    // Choose the strongest Zoom root when two clients run in the same Windows session.
    byte[] chosen=null;int loudest=-1;
    foreach(var input in inputs){
     using(var data=new MemoryStream()){
      input.Read(b=>data.Write(b,0,b.Length),ct);
      if(data.Length==0)continue;
      byte[] samples=data.ToArray();
      int value=Audio.Peak(samples);
      if(value>loudest){chosen=samples;loudest=value;}
     }
    }
    chosen=tail.Next(chosen,loudest,elapsed.ElapsedMilliseconds,ct);
    ct.ThrowIfCancellationRequested();
    if(chosen!=null){api.Gate.Feed(chosen);peak=Math.Max(peak,loudest);}
    if(meter.ElapsedMilliseconds>75){Level(peak);peak=0;meter.Restart();}
    if(check.ElapsedMilliseconds>=3000){
     CheckRoots(pids,Audio.ZoomRoots());
     check.Restart();
    }
    ct.WaitHandle.WaitOne(10);
   }
  }catch(COMException){
   ct.ThrowIfCancellationRequested();
   CheckRoots(pids,Audio.ZoomRoots());
   throw;
  }finally{
   // A disconnected COM wrapper must not hide the capture error or strand other roots.
   foreach(var s in inputs){
    try{s.Dispose();}catch(InvalidComObjectException){}catch(COMException){}
   }
  }
 }
 internal async Task Run(string model,bool test,CancellationToken stop){
  stop.ThrowIfCancellationRequested();
  int[] pids=null;byte[] sample=null;
  if(test){
   State("Готовлю тест");
   stop.ThrowIfCancellationRequested();
   sample=await VoiceAsync(DemoQuestion,stop,DemoLanguage).ConfigureAwait(false);
  }
  else{
   pids=Audio.ZoomRoots();
   if(pids.Length==0)throw new Failure("Запустите Zoom Workplace для Windows. Веб-версия не поддерживается.");
  }
  stop.ThrowIfCancellationRequested();
  using(var api=new Realtime()){
   await Serve(api,test,ct=>api.Open(model,ct,Prior),ct=>{
    if(test)TestSource(api,sample,ct);else ZoomSource(api,pids,ct);
   },stop).ConfigureAwait(false);
  }
 }
#endif
 // Keep the cancellation/abort boundary identical for Windows and the
 // offline transport that holds a microphone upload in progress.
 internal async Task Serve(Realtime api,bool test,Func<CancellationToken,Task> connect,
                           Action<CancellationToken> source,CancellationToken stop){
  using(var cts=CancellationTokenSource.CreateLinkedTokenSource(stop))
  using(cts.Token.Register(api.Abort)){
   CancellationToken ct=cts.Token;
   var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
   api.Trace=Trace;api.Text=Text;api.AllQuestions=AllQuestions;api.Outcome=Outcome;
   api.English=English;
   api.Expanded=Expanded;
   api.State=s=>State(test&&s=="Слушаю Zoom"?"Проверка":s);
   api.Completed=()=>{if(test)done.TrySetResult(api.Answers>0);};
   State("Подключаюсь");
   ct.ThrowIfCancellationRequested();
   await connect(ct).ConfigureAwait(false);
   ct.ThrowIfCancellationRequested();
   State(test?"Тестовый вопрос":"Подключаю звук Zoom");
   ct.ThrowIfCancellationRequested();
   var reader=api.ReadLoop(ct);
   var writer=Task.Run(()=>api.WriteLoop(ct),ct);
   var capture=Task.Factory.StartNew(()=>source(ct),ct,TaskCreationOptions.LongRunning,TaskScheduler.Default);
   var workers=new System.Collections.Generic.List<Task>{reader,writer,capture};
   var repeat=RepeatCapture;
   if(!test && repeat!=null){
    workers.Add(Task.Factory.StartNew(()=>repeat(api,ct),ct,TaskCreationOptions.LongRunning,TaskScheduler.Default));
   }
   var first=await Task.WhenAny(workers.Concat(new Task[]{done.Task})).ConfigureAwait(false);
   cts.Cancel();
   // Cancellation can run inline on a worker. Never synchronously join that worker.
   try{await Task.WhenAll(workers).ConfigureAwait(false);}
   catch(Exception){/* Report the original result below, not shutdown errors. */}
   Trace("blocks "+api.Sent);
   stop.ThrowIfCancellationRequested();
   if(first==done.Task){
    if(!done.Task.Result)throw new Failure("Тестовый вопрос пропущен. Повторите проверку.");
   }else await first.ConfigureAwait(false);
  }
 }
}
}




