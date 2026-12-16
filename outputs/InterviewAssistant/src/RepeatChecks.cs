using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#if PORTABLE_DESKTOP
using JavaScriptSerializer=Interview.WireJson;
#else
using System.Web.Script.Serialization;
#endif
using Interview;
using Json=System.Collections.Generic.Dictionary<string,object>;

internal static class RepeatChecks {
 static void Check(bool valid,string name){
  if(!valid)throw new Exception(name);
  Console.WriteLine("OK "+name);
 }
 // Hand the real receive loop one event at a time. Steps run between events
 // and may submit local audio, cancel it, or inspect the actual outgoing JSON.
 sealed class Wire:WebSocket {
  readonly Queue<Func<Task<object>>> steps=new Queue<Func<Task<object>>>();
  readonly List<Json> sent=new List<Json>();
  internal readonly List<string> Answers=new List<string>();
  internal readonly List<string> Drafts=new List<string>();
  internal string StateText;
  internal readonly byte[] Pcm=new byte[]{0,1,3,5,7,9,0,1};
  internal Realtime Api;
  internal bool Hang;
  internal Func<Json,CancellationToken,Task> OnSend;
  internal long Now=0;
  internal Json[] Messages(string type){lock(sent)return sent.Where(e=>(string)e["type"]==type).ToArray();}
  internal Json[] Requests {get{return Messages("response.create").Select(e=>(Json)e["response"]).ToArray();}}
  internal string Removed {get{return string.Join(",",Messages("conversation.item.delete").Select(e=>(string)e["item_id"]));}}
  internal Json[] Repeats {get{return Messages("conversation.item.create").Select(e=>(Json)e["item"]).ToArray();}}
  internal string Mic {get{return (string)Repeats.Last()["id"];}}
  internal long Window {get{return Api.RepeatWindow;}}
  internal Task<bool> Repeat(long window=0,byte[] pcm=null,CancellationToken ct=default(CancellationToken)){
   return Api.RepeatAsync(pcm??Pcm,window,ct);
  }
  internal string Refs(int index){
   return string.Join(",",((System.Collections.IList)Requests[index]["input"]).Cast<Json>()
    .Where(i=>(string)i["type"]=="item_reference").Select(i=>(string)i["id"]));
  }
  internal string Input(int index){return new JavaScriptSerializer().Serialize(Requests[index]["input"]);}
  internal void Step(Func<Task> action){steps.Enqueue(async ()=>{await action();return new {type="ping"};});}
  internal void Inspect(Action action){Step(()=>{action();return Task.FromResult(0);});}
  internal void Frame(Func<object> create){steps.Enqueue(()=>Task.FromResult(create()));}
  internal void Added(string id=null){Frame(()=>new {type="conversation.item.added",item=new {id=id??Mic,role="user",type="message"}});}
  internal void Start(string id){Frame(()=>new {type="input_audio_buffer.speech_started",item_id=id});}
  internal void Stop(string id){Frame(()=>new {type="input_audio_buffer.speech_stopped",item_id=id});}
  internal void Commit(string id){
   Frame(()=>new {type="input_audio_buffer.committed",item_id=id});
   Added(id);
  }
  internal void Speech(string id){Start(id);Stop(id);Commit(id);}
  internal void Blocks(int count,int amplitude=0,bool click=false){
   var data=new byte[1920];
   for(int i=0;i<(click?1:data.Length/2);i++){
    short sample=(short)(amplitude*Math.Cos(i*.1));
    data[2*i]=(byte)sample;data[2*i+1]=(byte)(sample>>8);
   }
   while(count-->0){Now+=40;Api.Gate.Feed(data);}
  }
  internal void Reply(string id,string answer){
   Frame(()=>new {type="response.created",response=new {id="answer"+(id??Mic),metadata=new {audio_item_id=id??Mic}}});
   Frame(()=>new {type="response.output_text.done",response_id="answer"+(id??Mic),text=answer});
   Frame(()=>new {type="response.done",response=new {id="answer"+(id??Mic),status="completed"}});
  }
  internal void Run(int timeout=1500){
   using(Api=new Realtime(this,()=>Now,timeout))
   using(var stop=new CancellationTokenSource(5000)){
    Api.Text=(q,a,final)=>(final?Answers:Drafts).Add(q+"|"+a);
    Api.State=text=>StateText=text;
    try{Api.ReadLoop(stop.Token).GetAwaiter().GetResult();}
    catch(EndOfStreamException){if(Hang||steps.Count!=0)throw;}
   }
  }
  public override Task SendAsync(ArraySegment<byte> data,WebSocketMessageType type,bool end,CancellationToken ct){
   ct.ThrowIfCancellationRequested();
   var evt=new JavaScriptSerializer().Deserialize<Json>(Encoding.UTF8.GetString(data.Array,data.Offset,data.Count));
   lock(sent)sent.Add(evt);
   return OnSend==null?Task.FromResult(0):OnSend(evt,ct);
  }
  public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> data,CancellationToken ct){
   if(steps.Count==0){
    if(Hang)await Task.Delay(-1,ct);
    throw new EndOfStreamException();
   }
   var frame=await steps.Dequeue()();
   var json=new JavaScriptSerializer().Serialize(frame);
   int size=Encoding.UTF8.GetBytes(json,0,json.Length,data.Array,data.Offset);
   return new WebSocketReceiveResult(size,WebSocketMessageType.Text,true);
  }
  public override WebSocketState State {get{return WebSocketState.Open;}}
  public override WebSocketCloseStatus? CloseStatus {get{return null;}}
  public override string CloseStatusDescription {get{return null;}}
  public override string SubProtocol {get{return null;}}
  public override void Abort(){}
  public override void Dispose(){}
  public override Task CloseAsync(WebSocketCloseStatus status,string message,CancellationToken ct){throw new NotSupportedException();}
  public override Task CloseOutputAsync(WebSocketCloseStatus status,string message,CancellationToken ct){throw new NotSupportedException();}
 }
 static void Manual(){
  var s=new Wire();
  s.Step(async ()=>{
   Check(s.Window==0&&await s.Repeat(),"F3 submits a standalone repeat even with no Zoom turn");
   var item=s.Repeats.Single();
   var audio=((System.Collections.IList)item["content"]).Cast<Json>().Single();
   Check(s.Mic.Length>0&&(string)item["role"]=="user"&&(string)item["type"]=="message"&&
    (string)audio["type"]=="input_audio"&&(string)audio["audio"]=="AAEDBQcJAAE="&&
    s.Messages("input_audio_buffer.append").Length==0&&s.Messages("input_audio_buffer.commit").Length==0&&
    s.Messages("input_audio_buffer.clear").Length==0&&s.Requests.Length==0,
    "repeat uses exact PCM in a separate input_audio item and waits for its own acknowledgement");
  });
  s.Added();s.Added();s.Reply(null,"TECH\nКэш\nСокращает задержки.");
  s.Commit("zoom");s.Reply("zoom","SKIP");s.Run();
  Check(s.Requests.Length==2&&s.Refs(0)==s.Mic&&s.Refs(1)=="zoom"&&s.Answers.Single()=="Кэш|Сокращает задержки."&&
   s.Input(1).Contains("Сокращает задержки.")&&s.Removed==s.Mic+",zoom",
   "repeat acknowledgement needs no VAD and cannot replay, leak its audio, or starve Zoom");
 }
 static void Timeout(){
  var s=new Wire{Hang=true};
  s.Step(async ()=>{Check(await s.Repeat(),"F3 submitted before missing acknowledgement");});
  s.Commit("other");s.Reply("other","SKIP");
  Exception failure=null;
  try{s.Run(150);}catch(Exception ex){failure=ex;}
  Check(failure is IOException&&failure.Message.Contains("повтор")&&s.Requests.Length==1&&s.Refs(0)=="other",
   "missing microphone acknowledgement keeps its own recoverable deadline across other Zoom responses");
 }
 static void Bounds(){
  var s=new Wire();
  s.Step(async ()=>{
   bool cancelled=false;
   try{await s.Repeat(0,null,new CancellationToken(true));}catch(OperationCanceledException){cancelled=true;}
   Check(cancelled&&!await s.Repeat(-1)&&!await s.Repeat(0,new byte[0])&&!await s.Repeat(0,new byte[3])&&
    !await s.Repeat(0,new byte[384002])&&s.Repeats.Length==0,"cancelled, empty, unaligned and oversized repeats never reach the socket");
   Check(await s.Repeat(0,new byte[384000])&&!await s.Repeat()&&s.Repeats.Length==1,
    "a full eight second repeat fits and only one upload can await acknowledgement");
  });
  s.Added();s.Reply(null,"CONTINUE");s.Commit("next");s.Reply("next","SKIP");s.Run();
  Check(s.Removed==s.Mic+",next"&&s.Refs(1)=="next","a microphone fragment never prefixes a later Zoom turn");
 }
 static void Pending(){
  foreach(string result in new[]{"SKIP","~","CONTINUE","TECH\nСкорость\nЗависит от нагрузки."}){
   var s=new Wire();
   long window=0;Task<bool> attempt=null;
   bool answered=result.StartsWith("TECH");
   string verdict=answered?"TECH":result;
   s.Start("A");s.Inspect(()=>s.Now=1000);s.Stop("A");
   s.Inspect(()=>{window=s.Window;Check(window>0,"auto can start recording at Zoom stop before "+verdict);});
   s.Commit("A");
   s.Inspect(()=>{
    attempt=s.Repeat(window);
    Check(s.Window==window&&!attempt.IsCompleted&&s.Repeats.Length==0,
     "auto holds the same recording locally until "+verdict);
   });
   s.Reply("A",result);
   s.Step(async ()=>{
    Check((await attempt)==!answered&&s.Window==0&&!await s.Repeat(window)&&s.Repeats.Length==(answered?0:1),
     "one auto attempt after "+verdict+" and none after an accepted Zoom answer");
   });
   if(!answered){
    s.Added();s.Reply(null,"TECH\nСкорость\nЗависит от нагрузки.");
    s.Step(async ()=>{Check(!await s.Repeat(window),"completed repeat cannot reopen the same "+verdict+" window");});
   }
   s.Run();
   Check(s.Answers.Count==1&&(answered?s.Removed=="A":s.Removed=="A,"+s.Mic&&
    s.Refs(1)==(result=="SKIP"?"":"A,")+s.Mic),"repeat keeps only relevant Zoom fragments for "+verdict);
  }
 }
 static void Stale(){
  var s=new Wire();long first=0,current=0;Task<bool> held=null;
  s.Speech("A");
  s.Inspect(()=>{first=s.Window;Check(first>0,"a pending Zoom turn opens an auto window");held=s.Repeat(first);});
  s.Start("B");
  s.Step(async ()=>{Check(s.Window==0&&!await held&&s.Repeats.Length==0,"new Zoom speech invalidates a pending auto upload");});
  s.Stop("B");s.Commit("B");
  s.Inspect(()=>current=s.Window);
  s.Reply("A","TECH\nПрошлый\nОтвет.");s.Reply("B","SKIP");
  s.Step(async ()=>{
   Check(first!=current&&current>0&&s.Window==current&&!await s.Repeat(first),
    "late answer for A cannot consume B or revive A");
   s.Now=12000;
   Check(s.Window==current,"auto window lasts at least twelve seconds");
   s.Now=15001;
   Check(s.Window==0&&!await s.Repeat(current)&&s.Repeats.Length==0,"expired window rejects a recording that ended too late");
  });
  s.Run();
 }
 static void Cancel(){
  var s=new Wire();
  s.Commit("A");
  s.Step(async ()=>{
   long window=s.Window;
   Check(window>0,"Zoom commit without a VAD start allows local preparation");
   using(var stop=new CancellationTokenSource()){
    var upload=s.Repeat(window,null,stop.Token);
    stop.Cancel();
    bool cancelled=false;
    try{await upload;}catch(OperationCanceledException){cancelled=true;}
    Check(cancelled,"cancellation releases a held recording before Zoom completes");
   }
  });
  s.Reply("A","SKIP");s.Run();
  Check(s.Repeats.Length==0,"cancelled recording stays local after a later SKIP");
 }
 static void LateAck(){
  var s=new Wire();
  s.Speech("A");s.Reply("A","SKIP");
  s.Step(async ()=>{Check(s.Window>0&&await s.Repeat(s.Window),"auto upload awaiting an acknowledgement");});
  s.Speech("B");s.Reply("B","TECH\nДругой вопрос\nНовый ответ.");s.Added();s.Added();s.Run();
  Check(s.Requests.Length==2&&s.Removed=="A,B,"+s.Mic&&s.Window==0,
   "an old acknowledgement after another question only deletes obsolete microphone audio once");
 }
 static void ZoomHum(){
  foreach(int hz in new[]{50,60}){
   var s=new Wire();
   s.Inspect(()=>{
    var hum=new byte[1920];
    Action<int,bool> feed=(count,clicks)=>{
    for(int i=0;i<count;i++){
     for(int j=0;j<960;j++){
      short sample=(short)(900*Math.Sin(2*Math.PI*hz*(i*960+j)/24000));
      if(clicks&&i%3==0&&j==240)sample=16384;
      hum[2*j]=(byte)sample;hum[2*j+1]=(byte)(sample>>8);
     }
     s.Now+=40;s.Api.Gate.Feed(hum);
    }
    s.Blocks(10);
    };
    feed(6,false);
    Check(s.Window==0,"Zoom mains hum alone cannot arm Auto "+hz);
    feed(16,true);
    Check(s.Window==0,"Zoom mains hum with sparse clicks cannot arm Auto "+hz);
    s.Blocks(6,1200);s.Blocks(10);
    Check(s.Window>0,"speech after Zoom mains hum can arm Auto "+hz);
   });
   s.Run();
  }
 }
 static Json[] HistoryRows(Wire s,int index){
  var input=(System.Collections.IList)s.Requests[index]["input"];
  var part=(Json)((System.Collections.IList)((Json)input[0])["content"])[0];
  string text=(string)part["text"];
  return new JavaScriptSerializer().Deserialize<Json[]>(text.Substring(text.IndexOf('\n')+1));
 }
 static void HoldAcrossTopics(){
  const string first="TECH\nИндекс\nУскоряет поиск.";
  const string second="TECH\nUDP\nНе гарантирует доставку.";
  foreach(string repeated in new[]{first,"TECH\nИндекс\nТребует обновления при записи."}){
   var s=new Wire();
   Func<byte[],long,CancellationToken,Task<bool>> release=null;
   s.Speech("A");
   s.Inspect(()=>release=s.Api.ManualSender());
   s.Reply("A",first);
   s.Speech("B");
   s.Step(async ()=>{
    long window=s.Window;
    Check(window!=0&&await release(s.Pcm,0,CancellationToken.None)&&s.Window==window,
     "F3 for A does not consume the later Auto window for B");
   });
   s.Added();s.Reply("B",second);s.Reply(null,repeated);
   s.Speech("C");s.Reply("C","SKIP");s.Run();
   var rows=HistoryRows(s,2);
   Check(rows.Length==2&&(string)rows[0]["question"]=="Индекс"&&(string)rows[1]["question"]=="UDP"&&
    rows[0].ContainsKey("repeatSource")&&(bool)rows[0]["repeatSource"]&&!rows[1].ContainsKey("repeatSource")&&
    !s.Input(3).Contains("repeatSource")&&s.Refs(2)==s.Mic,
    "F3 marks only the original pair across a newer answer and clears the hint on the next Zoom turn");
   bool duplicate=repeated==first;
   Check(s.Answers.Count==(duplicate?2:3)&&s.Answers.Last()==(duplicate?"UDP|Не гарантирует доставку.":"Индекс|Требует обновления при записи.")&&
    s.Input(3).Split(new[]{"Ускоряет поиск."},StringSplitOptions.None).Length==2,
    "F3 linked at hold preserves B and allows an additional aspect, duplicate="+duplicate);
  }
 }
 static void Local(){
  var s=new Wire();long local=0;
  s.Step(async ()=>{
   s.Blocks(8,60);s.Blocks(10,30000,true);s.Blocks(10);
   Check(s.Window==0,"quiet packets and isolated spikes are insufficient to activate auto");
   s.Blocks(10,1200);
   Check(s.Window==0,"sustained Zoom sound alone does not open a window mid-speech");
   s.Blocks(12);
   local=s.Window;
   Check(local>0,"audible Zoom speech ending locally can prepare a repeat without server VAD");
   s.Now+=1200;
   Check(s.Window==local&&await s.Repeat(local),"no VAD fallback submits one item after the network grace period");
  });
  s.Added();s.Reply(null,"SKIP");s.Run();
  Check(s.Requests.Length==1&&s.Refs(0)==s.Mic&&s.Removed==s.Mic,"no-VAD fallback leaves the Zoom input buffer alone");
 }
 static void DelayedVad(){
  var s=new Wire();long local=0;Task<bool> upload=null;
  s.Inspect(()=>{
   s.Blocks(12,1800);s.Blocks(12);
   local=s.Window;
   Check(local>0,"local Zoom speech detected before delayed VAD");
  });
  s.Start("delayed");s.Stop("delayed");s.Commit("delayed");
  s.Inspect(()=>{
   Check(s.Window==local,"delayed server start, stop and commit keep the original local recording");
   upload=s.Repeat(local);
  });
  s.Reply("delayed","TECH\nУже отвечено\nДа.");
  s.Step(async ()=>{
   Check(!await upload&&s.Window==0&&s.Repeats.Length==0,
    "a delayed Zoom TECH closes the local fallback before any upload");
   s.Blocks(8,1800);s.Blocks(10);
   Check(s.Window!=0&&s.Window!=local,"new unrecognised speech opens its own window after a prior TECH");
  });
  s.Run();
 }
 static void DelayedFallback(){
  const string answer="TECH\nIndex\nFaster lookup.";
  foreach(int peak in new[]{13,250,2000}){
   var click=Fallback();
   click.Added();click.Reply(null,answer);
   click.Inspect(()=>{click.Now+=3000;click.Blocks(1,peak,true);});
   click.Speech("late");click.Reply("late","SKIP");click.Run();
   Check(click.Window==0,"a single click cannot rearm a delayed Auto window, peak="+peak);
  }
  foreach(bool shortLoud in new[]{false,true}){
   var different=Fallback();
   different.Added();different.Reply(null,answer);
   different.Inspect(()=>{
    different.Now+=3000;
    if(shortLoud){different.Blocks(4,1800);different.Blocks(3);}
    else different.Blocks(10,250);
   });
   different.Speech("new");different.Reply("new","SKIP");different.Run();
   Check(different.Window!=0,"later actual signal can open a new server turn, short="+shortLoud);
  }
  foreach(int gap in new[]{1800,1801,3000,16000})
  foreach(string result in new[]{"SKIP",answer}){
   var s=Fallback();
   s.Added();s.Reply(null,answer);
   // Fallback has advanced 1080 ms past the end of the local window detector.
   s.Inspect(()=>s.Now+=gap-1080);
   s.Speech("late");s.Reply("late",result);
   s.Inspect(()=>Check(s.Window==0&&s.Answers.Count==1&&s.Repeats.Length==1&&s.Requests.Length==2,
    "no new Zoom sound cannot reopen Auto or duplicate a final, delay="+gap+" verdict="+(result=="SKIP"?"skip":"answer")));
   s.Inspect(()=>{s.Blocks(8,1800);s.Blocks(10);});
   s.Speech("new");s.Reply("new","SKIP");s.Run();
   Check(s.Window>0,"a fresh sound can still open Auto after late VAD delay="+gap);
  }
 }
 static void ReplayInLongSession(){
  var s=new Wire();
  for(int i=0;i<135;i++){s.Commit("q"+i);s.Reply("q"+i,"SKIP");}
  s.Commit("q0");
  s.Commit("fresh");s.Reply("fresh","TECH\nTest\nAnswer.");s.Run();
  Check(s.Requests.Length==136&&s.Refs(135)=="fresh"&&s.Answers.Count==1,
   "an older repeated commit cannot generate another answer or block a fresh question");
 }
 static void StaleAtWrite(){
  foreach(bool newSpeech in new[]{false,true}){
   var s=new Wire();
   s.Speech("A");s.Reply("A","SKIP");
   s.Step(async ()=>{
    if(!await s.Repeat(s.Window))throw new Exception("auto upload rejected");
    // The capture worker or clock may advance between selection and writing.
    s.Api.Outcome=msg=>{
     s.Api.Outcome=delegate{};
     if(newSpeech)s.Blocks(6,1800);else s.Now+=15001;
    };
   });
   s.Added();
   s.Speech("B");s.Reply("B","TECH\nNext\nAnother topic.");s.Run();
   Check(s.Requests.Length==2&&s.Refs(1)=="B"&&s.Removed=="A,"+s.Mic+",B"&&s.Answers.Count==1,
    "discard stale Auto at write without blocking Zoom, new speech="+newSpeech);
  }
 }
 static void LateTech(){
  foreach(string order in new[]{"before","skipped","after"}){
  var s=new Wire();
  s.Step(async ()=>{
   s.Blocks(12,1800);s.Blocks(12);s.Now+=1000;
   Check(s.Window>0&&await s.Repeat(s.Window),"local recording uploaded before very late Zoom result");
  });
  s.Speech("late");
  if(order!="after")s.Added();
  s.Reply("late",order=="skipped"?"SKIP":"TECH\nУже отвечено\nДа.");
  if(order=="after")s.Added();
  if(order=="skipped")s.Reply(null,"TECH\nПовтор\nДа.");
  s.Run();
  Check(s.Requests.Length==(order=="skipped"?2:1)&&s.Removed.Contains(s.Mic)&&s.Answers.Count==1,
   "an acknowledged fallback can answer only when late Zoom failed to answer, order "+order);
  }
 }
 static void CommitCancellation(){
  var s=new Wire();
  bool cancelled=false;
  using(var mode=new CancellationTokenSource()){
   s.OnSend=(message,ct)=>{
    if((string)message["type"]=="conversation.item.create"){
     mode.Cancel();
     cancelled=ct.IsCancellationRequested;
    }
    return Task.FromResult(0);
   };
   s.Step(async ()=>{Check(await s.Repeat(0,null,mode.Token),"already admitted microphone item finishes its bounded write");});
   s.Added();s.Reply(null,"SKIP");s.Commit("next");s.Reply("next","TECH\nДальше\nДа.");s.Run();
   Check(!cancelled&&s.Answers.Single()=="Дальше|Да.","mode changes cannot cancel a WebSocket write in progress or break Zoom");
  }
 }
 static void Settings(){
  var s=new Wire();
  s.Step(()=>s.Api.Configure(CancellationToken.None));s.Run();
  var session=(Json)s.Messages("session.update").Single()["session"];
  var input=(Json)((Json)session["audio"])["input"];
  var vad=(Json)input["turn_detection"];
  var silence=(int)vad["silence_duration_ms"];
  Check(silence>=400&&silence<580&&!(bool)vad["create_response"]&&!(bool)vad["interrupt_response"]&&
   (int)((Json)input["format"])["rate"]==24000,"shorter Zoom VAD still allows natural pauses and keeps manual responses with 24 kHz PCM");
 }
 static void StandardSession(){
  var s=new Wire();
  s.Step(()=>s.Api.Configure(CancellationToken.None));s.Run();
  var session=(Json)s.Messages("session.update").Single()["session"];
  object reasoning;
  Check(session.TryGetValue("reasoning",out reasoning)&&(string)((Json)reasoning)["effort"]=="low",
   "GPT Realtime 2.1 requests the standard reasoning effort");
  var vad=(Json)((Json)((Json)session["audio"])["input"])["turn_detection"];
  Check((int)vad["silence_duration_ms"]==460&&(int)session["max_output_tokens"]==450,
   "latency optimization leaves the natural pause allowance and output cap unchanged");
  var mini=new Wire();
  mini.Step(()=>mini.Api.Configure(CancellationToken.None,"gpt-realtime-2.1-mini"));mini.Run();
  Check(!((Json)mini.Messages("session.update").Single()["session"]).ContainsKey("reasoning"),
   "Mini keeps its own default reasoning setting");
 }
 static void AudioPackets(){
  foreach(int blocks in new[]{1,2,3,4,8,60}){
   var wire=new Wire();
   var expected=new byte[blocks*1920];
   for(int n=0;n<expected.Length;n++)expected[n]=(byte)(1+(n%241));
   using(var api=new Realtime(wire,()=>0,1500))
   using(var stop=new CancellationTokenSource(2000)){
    api.Gate.Feed(expected);
    var sizes=new List<int>();
    var received=new List<byte>();
    wire.OnSend=(e,token)=>{
     var pcm=Convert.FromBase64String((string)e["audio"]);
     sizes.Add(pcm.Length);received.AddRange(pcm);
     if(received.Count>=expected.Length)stop.Cancel();
     return Task.FromResult(0);
    };
    try{api.WriteLoop(stop.Token).GetAwaiter().GetResult();}
    catch(OperationCanceledException){if(!stop.IsCancellationRequested)throw;}
    Check(received.SequenceEqual(expected)&&api.Sent==blocks,
     "exact PCM and block count for queued audio: "+blocks);
    var packets=Enumerable.Range(0,(blocks+2)/3).Select(i=>Math.Min(3,blocks-i*3)*1920);
    Check(sizes.SequenceEqual(packets),"send without waiting, up to three ready blocks per packet: "+blocks);
   }
  }
  var stalled=new Wire();
  using(var api=new Realtime(stalled,()=>0,1500))
  using(var pause=new CancellationTokenSource(2000)){
   api.Gate.Feed(Enumerable.Repeat((byte)42,8*1920).ToArray());
   stalled.OnSend=(e,token)=>{pause.Cancel();return Task.Delay(System.Threading.Timeout.Infinite,token);};
   bool cancelled=false;
   try{api.WriteLoop(pause.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){cancelled=true;}
   Check(cancelled&&api.Sent==0&&stalled.Messages("input_audio_buffer.append").Length==1,
    "pause cancels the in-flight batch without counting or replaying it");
  }
 }
 static void FollowUpHistory(){
  var s=new Wire();
  s.Speech("topic");s.Reply("topic","TECH\nТаблица маршрутов\nВыбор пути.");
  s.Speech("new-topic");s.Reply("new-topic","TECH\nКеширование\nХранит результат до истечения срока.");
  s.Speech("chat");s.Reply("chat","SKIP");
  s.Speech("detail");s.Reply("detail","TECH\nСрок\nВлияет на свежесть.");
  s.Run();
  var input=(System.Collections.IList)s.Requests[3]["input"];
  var context=(Json)input[0];
  var part=(Json)((System.Collections.IList)context["content"])[0];
  string text=(string)part["text"];
  Check((string)context["role"]=="user"&&(string)part["type"]=="input_text"&&
   text.StartsWith("История (JSON, от старых к новым). question — заголовок, answer — ответ.\n"),
   "recent pairs are explicitly labelled as ordered data and generated headings");
  var rows=new JavaScriptSerializer().Deserialize<Json[]>(text.Substring(text.IndexOf('\n')+1));
  Check(rows.Length==2&&(string)rows[1]["question"]=="Кеширование"&&(string)rows[0]["question"]=="Таблица маршрутов"&&
   !((string)s.Requests[3]["instructions"]).Contains("Кеширование")&&s.Refs(3)=="detail"&&s.Requests.Length==4,
   "skipped chatter never becomes the latest topic or part of trusted instructions");
 }
 static void ResumeOrigin(){
  var s=new Wire();
  Func<byte[],long,CancellationToken,Task<bool>> release=null;
  s.Inspect(()=>{
   s.Api.RestoreHistory(new JavaScriptSerializer().Serialize(new[]{new[]{"Первый","Один."},new[]{"Второй","Два."}}));
   release=s.Api.ManualSender();
  });
  s.Speech("C");s.Reply("C","TECH\nСледующий\nТри.");
  s.Step(async ()=>{Check(await release(s.Pcm,0,CancellationToken.None),"repeat after resume");});
  s.Added();s.Reply(null,"SKIP");s.Run();
  var rows=HistoryRows(s,1);
  Check(rows.Length==3&&rows[0].Count==2&&rows[2].Count==2&&rows[1].Count==3&&
   rows[1].ContainsKey("repeatSource")&&(bool)rows[1]["repeatSource"]&&s.Refs(1)==s.Mic&&
   !s.Input(1).Contains("restored-"),"only the last restored answer is marked without local keys");
 }
 static void InterruptedFragment(){
  // A held F3 belongs to A. It must neither consume B nor extend its lifetime.
  foreach(string result in new[]{"CONTINUE","~"})
  foreach(int delay in new[]{600,1501,8001}){
   var s=new Wire();
   Func<byte[],long,CancellationToken,Task<bool>> release=null;
   s.Speech("A");s.Reply("A","TECH\nIndex\nFaster lookup.");
   s.Inspect(()=>release=s.Api.ManualSender());
   s.Start("B");s.Inspect(()=>s.Now+=1100);s.Stop("B");s.Commit("B");s.Reply("B",result);
   s.Step(async ()=>{if(!await release(s.Pcm,0,CancellationToken.None))throw new Exception("held F3 rejected");});
   s.Added();s.Reply(null,"SKIP");
   s.Inspect(()=>s.Now+=delay);
   s.Speech("suffix");s.Reply("suffix","TECH\nCache\nStored data.");s.Run();
   bool keep=delay<=(result=="~"?1500:8000);
   Check(s.Requests.Length==4&&s.Refs(2)==s.Mic&&s.Refs(3)==(keep?"B,suffix":"suffix")&&
    s.Removed=="A,"+s.Mic+",B,suffix"&&s.Answers.Count==2,
    "F3 for A preserves B only inside its original window "+result+" delay="+delay+" refs="+s.Refs(3));
  }
 }
 static void FragmentPriority(){
  foreach(string result in new[]{"CONTINUE","~"}){
   var s=new Wire();
   s.Speech("A");s.Reply("A","TECH\nЗадержка\nВремя ожидания.");
   // Fragment retention uses elapsed local time, not provider timestamps.
   s.Start("B");s.Inspect(()=>s.Now+=1100);s.Stop("B");
   s.Commit("B");s.Reply("B",result);
   s.Step(async ()=>{Check(await s.Repeat(),"manual continuation "+result);});
   s.Added();s.Reply(null,"SKIP");s.Run();
   var rows=HistoryRows(s,2);
   Check(s.Refs(2)=="B,"+s.Mic&&rows.Length==1&&!rows[0].ContainsKey("repeatSource"),
    "attached Zoom fragment takes precedence over the earlier answer "+result);
  }
 }
 static void ConsecutiveMic(){
  foreach(bool intervening in new[]{true,false}){
  var s=new Wire();
  Func<byte[],long,CancellationToken,Task<bool>> release=null;
  s.Speech("A");s.Reply("A","TECH\nТакт\nПериод сигнала.");
  s.Step(async ()=>{Check(await s.Repeat(),"first manual question");});
  s.Added();s.Reply(null,"TECH\nГлубина\nЧисло уровней.");
  s.Inspect(()=>release=s.Api.ManualSender());
  if(intervening){s.Speech("C");s.Reply("C","TECH\nСетевой порт\nНомер конечной точки.");}
  s.Step(async ()=>{Check(await release(s.Pcm,0,CancellationToken.None),"second manual question");});
  s.Added();s.Reply(null,"SKIP");s.Run();
  int index=intervening?3:2;
  var rows=HistoryRows(s,index);
  Check(rows.Length==index&&!rows[0].ContainsKey("repeatSource")&&rows[1].ContainsKey("repeatSource")&&
   (bool)rows[1]["repeatSource"]&&(!intervening||!rows[2].ContainsKey("repeatSource"))&&s.Refs(index)==s.Mic,
   "second F3 follows the last accepted microphone topic, intervening Zoom answer="+intervening);
  }
 }
 static void AfterReading(){AnsweredOrigin(true);}
 static void BeforeAck(){AnsweredOrigin(false);}
 static void AnsweredOrigin(bool expired){
  var s=new Wire();
  Func<byte[],long,CancellationToken,Task<bool>> release=null;
  s.Speech("A");s.Reply("A","TECH\nСжатие\nЭкономит место.");
  s.Inspect(()=>{
   if(expired)s.Now+=16000;
   Check(s.Window==0,"an answered turn never reopens Auto");
   release=s.Api.ManualSender();
  });
  if(expired)s.Speech("B");
  s.Step(async ()=>{Check(await release(s.Pcm,0,CancellationToken.None),"manual repeat after answer");});
  if(!expired)s.Speech("B");
  s.Inspect(()=>Check(s.Window!=0,"manual follow-up does not consume the new Auto window"));
  s.Reply("B","TECH\nБлокировка\nОграничивает доступ.");
  s.Added();s.Reply(null,"TECH\nСжатие\nЭкономит место.");s.Run();
  var rows=HistoryRows(s,2);
  Check(rows.Length==2&&rows[0].ContainsKey("repeatSource")&&(bool)rows[0]["repeatSource"]&&
   !rows[1].ContainsKey("repeatSource")&&s.Refs(2)==s.Mic&&s.Requests.Length==3&&s.Repeats.Length==1,
   "manual text origin survives reading or delayed ack without reattaching audio, expired="+expired);
  // A text hint is not permission to extend the 15-second suppression window.
  Check(s.Answers.Count==(expired?3:2)&&s.Answers.Last()==(expired?"Сжатие|Экономит место.":"Блокировка|Ограничивает доступ."),
   "an exact match uses the original suppression window, expired="+expired);
 }
 static void HistoryAnchor(){
  foreach(int newer in new[]{1,2,3}){
   var s=new Wire();
   Func<byte[],long,CancellationToken,Task<bool>> release=null;
   const string title="Срок хранения";
   const string data="Предел \"N\".\nДанные со словами repeatSource и TECH.";
   s.Inspect(()=>s.Api.AllQuestions=()=>true);
   s.Speech("origin-id");s.Inspect(()=>release=s.Api.ManualSender());
   s.Reply("origin-id","TECH\n"+title+"\n"+data);
   for(int i=1;i<=newer;i++){
    var id="later-"+i;
    s.Speech(id);s.Reply(id,"TECH\n"+title+"\n"+data);
   }
   s.Step(async ()=>{Check(await release(s.Pcm,0,CancellationToken.None),"held repeat accepted");});
   s.Added();s.Reply(null,"SKIP");s.Run();
   var rows=HistoryRows(s,newer+1);
   Check(rows.Length==Math.Min(newer+1,3)&&rows.All(row=>(string)row["answer"]==data)&&
    !s.Input(newer+1).Contains("origin-id")&&!((string)s.Requests[newer+1]["instructions"]).Contains("Предел")&&
    rows.Select((r,i)=>r.ContainsKey("repeatSource")?(bool)r["repeatSource"]&&i==0&&newer<3:i>0||newer==3).All(ok=>ok),
    "all questions F3 identifies equal pairs by item, never marks an evicted origin or leaks identifiers, newer="+newer);
  }
 }
 static void NaturalReplies(){
  foreach(bool broad in new[]{false,true}){
   var s=new Wire();
   s.Inspect(()=>s.Api.AllQuestions=()=>broad);
   s.Commit("one");s.Reply("one","TECH\nТема\nПрежнее пояснение.");
   s.Step(async ()=>{Check(await s.Repeat(),"follow-up on microphone allowed");});
   s.Added();s.Reply(null,"SKIP");s.Run();
   foreach(var request in s.Requests){
    var p=(string)request["instructions"];
    Check(p.Contains("без рубрик")&&p.Contains("только если она меняет ответ")&&
     !p.Contains("Объясни механизм и следствие")&&!p.Contains("назови решающее условие"),
     "no fixed spoken checklist or forced exceptions, broad="+broad);
    Check(p.Contains("не подтверждают опыт")&&p.Contains("не приписывай")&&p.Contains("я бы"),
     "generated hints cannot become personal claims");
    Check(p.Contains("Явная новая тема важнее истории")&&p.Contains("сразу с нового аспекта")&&
     p.Contains("ошибка")&&(!p.Contains("микрофон кандидата")||p.Contains("repeatSource")),
     "both filters distinguish a new aspect, a correction and a topic switch");
   }
  }
 }
 static bool HasCyrillic(string text){
  return text.Any(c=>c>='\u0400'&&c<='\u04ff');
 }
 static void EnglishPrompts(){
  foreach(bool broad in new[]{false,true})
  foreach(bool expanded in new[]{false,true}){
   var s=new Wire();
   s.Inspect(()=>{s.Api.English=true;s.Api.AllQuestions=()=>broad;s.Api.Expanded=()=>expanded;});
   s.Step(()=>s.Api.Configure(CancellationToken.None,broad?"gpt-realtime-2.1-mini":"gpt-realtime-2.1"));
   s.Inspect(()=>s.Api.RestoreHistory("[[\"Past topic\",\"A past answer.\"]]"));
   s.Speech("a");s.Reply("a","TECH\nDatabase indexes\nIndexes can speed up reads.");
   s.Step(async ()=>{if(!await s.Repeat())throw new Exception("English F3 rejected");});
   s.Added();s.Reply(null,"SKIP");s.Run();
   var session=(Json)s.Messages("session.update").Single()["session"];
   var initial=(string)session["instructions"];
   string mode=" broad="+broad+" expanded="+expanded;
   Check(initial.Contains("in English")&&!HasCyrillic(initial)&&initial.Contains("TECH")&&initial.Contains("CONTINUE")&&
    session.ContainsKey("reasoning")!=broad,"English session instructions and model settings"+mode);
   Check(s.Requests.Length==2&&s.Answers.Single()=="Database indexes|Indexes can speed up reads."&&s.Refs(1)==s.Mic&&
    s.StateText=="Слушаю Zoom","English responses keep the wire format and UI event keys"+mode);
   var rows=HistoryRows(s,1);
   Check(rows.Length==2&&(string)rows[0]["question"]=="Past topic"&&(bool)rows[1]["repeatSource"]&&
    s.Input(1).Contains("oldest to newest")&&!HasCyrillic(s.Input(1)),"English history and repeat source"+mode);
   for(int i=0;i<2;i++){
    bool repeat=i==1;
    var request=s.Requests[i];
    string p=(string)request["instructions"];
    Check(!HasCyrillic(p)&&p.Contains("title and answer in English")&&p.Contains("TECH")&&
     p.Contains("3–4 short sentences")!=expanded&&p.Contains("5–7 sentences")==expanded&&
     p.Contains(expanded?"130 words":"70 words")&&(int)request["max_output_tokens"]==(expanded?800:450),
     "English reply language, length and limit"+mode+" repeat="+repeat);
    Check(p.Contains("repeatSource=true")==repeat&&p.Contains("candidate's microphone")==repeat&&
     p.Contains("CONTINUE")==(!repeat&&!broad)&&p.Contains("~")==!repeat&&
     p.Contains("technical questions")==!broad&&p.Contains("any topic")==broad&&
     p.Contains("SKIP")==(repeat||!broad),"English filter and source"+mode+" repeat="+repeat);
   }
  }
  var late=Fallback();
  late.Inspect(()=>late.Api.English=true);
  late.Added();late.Speech("late");late.Reply(null,"TECH\nIndex lookup\nAn index helps.");
  late.Reply("late","SKIP");late.Run();
  var instructions=(string)late.Requests[1]["instructions"];
  Check(instructions.Contains("arrived late")&&!HasCyrillic(instructions),"late Zoom duplicate rule follows the language");
 }
 static void AnswerModes(){
  foreach(bool broad in new[]{false,true}){
   var s=new Wire();
   s.Inspect(()=>s.Api.AllQuestions=()=>broad);
   s.Commit("a");
   s.Inspect(()=>s.Api.Expanded=()=>true);
   s.Reply("a","TECH\nКеш\nХранит копии.");
   s.Commit("b");s.Reply("b","TECH\nВремя жизни\nЗависит от настроек.");
   s.Step(async ()=>{Check(await s.Repeat(),"expanded F3 ready");});
   s.Added();s.Reply(null,"SKIP");
   s.Inspect(()=>s.Api.Expanded=()=>false);
   s.Commit("c");s.Reply("c","SKIP");
   s.Step(async ()=>{Check(await s.Repeat(),"regular F3 ready");});
   s.Added();s.Reply(null,"SKIP");s.Run();
   var requests=s.Requests;
   Check(requests.Length==5&&s.Answers.Count==2&&s.Input(1).Contains("Хранит копии.")&&
    s.Input(3).Contains("Зависит от настроек."),"switch preserves replies and history without extra requests");
   for(int i=0;i<requests.Length;i++){
    string prompt=(string)requests[i]["instructions"];
    bool expanded=i==1||i==2;
    bool repeat=i==2||i==4;
    Check(requests[i].ContainsKey("max_output_tokens")&&(int)requests[i]["max_output_tokens"]==(expanded?800:450)
     &&prompt.Contains("3–4 короткие фразы до 70 слов")!=expanded&&prompt.Contains("5–7 фраз до 130 слов")==expanded,
     "one length and matching cap for request "+i+", broad="+broad);
    Check(prompt.Contains("Молча проверь")&&prompt.Contains("опровергнуть")&&prompt.Contains("единицы")&&prompt.Contains("по умолчанию")
     &&prompt.Contains("микрофон кандидата")==repeat
     &&prompt.Contains("только на технический")==(!repeat&&!broad)
     &&prompt.Contains("Отвечай на любой вопрос")==(!repeat&&broad)
     &&prompt.Contains("Помогай только с техническими")==(repeat&&!broad)
     &&prompt.Contains("Также подходят явно повторённые")==(repeat&&broad),
     "accuracy checks preserve source and filter for request "+i+", broad="+broad);
   }
  }
 }
 static void Prompts(){
  var labels=new List<string>();
  foreach(bool broad in new[]{false,true}){
   var s=new Wire();
   s.Inspect(()=>s.Api.AllQuestions=()=>broad);
   s.Commit("zoom");s.Reply("zoom","TECH\nПроцесс\nСодержит потоки.");
   s.Step(async ()=>{Check(await s.Repeat(),"F3 accepts a possible follow-up even after a Zoom answer");});
   s.Added();s.Reply(null,"SKIP");s.Commit("next");s.Reply("next","SKIP");s.Run();
   labels.Add((string)s.Requests[0]["instructions"]);labels.Add((string)s.Requests[1]["instructions"]);
   Check(s.Input(1).Contains("Содержит потоки.")&&s.Refs(1)==s.Mic&&s.Answers.Count==1&&
    (string)s.Requests[2]["instructions"]==labels[labels.Count-2],"repeat sees recent answers and preserves the next Zoom filter, broad="+broad);
  }
  Check(labels.Distinct().Count()==4,"Zoom and microphone each use distinct instructions for both filter choices");
 }
 static Wire Fallback(bool earlier=false){
  var s=new Wire();
  if(earlier)s.Speech("P");
  s.Step(async ()=>{
   s.Blocks(12,1800);s.Blocks(12);s.Now+=1000;
   Check(s.Window>0&&await s.Repeat(s.Window),"fallback upload before a late Zoom start");
  });
  return s;
 }
 static void DuringSpeech(){
  var s=Fallback();
  s.Start("A");s.Added();s.Added();
  s.Inspect(()=>Check(s.Removed==""&&s.Requests.Length==0,
   "an acknowledged microphone item waits through a delayed start of the same Zoom turn"));
  s.Stop("A");s.Commit("A");s.Reply("A","SKIP");s.Reply(null,"TECH\nПамять\nСодержит данные.");s.Run();
  Check(s.Requests.Length==2&&s.Refs(0)=="A"&&s.Refs(1)==s.Mic&&s.Removed=="A,"+s.Mic&&
   s.Answers.Single()=="Память|Содержит данные.","a delayed Zoom SKIP releases one waiting microphone item");
 }
 static void Duplicate(){
  const string mic="TECH\nИндекс\nУскоряет поиск.";
  foreach(string zoom in new[]{mic,"TECH\nИндекс\nЗамедляет запись.","TECH\nМассив\nХранит элементы."}){
   var s=Fallback();
   s.Added();s.Speech("A");s.Reply(null,mic);
   s.Frame(()=>new {type="response.created",response=new {id="a",metadata=new {audio_item_id="A"}}});
   s.Frame(()=>new {type="response.output_text.delta",response_id="a",delta=zoom.Substring(0,zoom.Length-2)});
   s.Frame(()=>new {type="response.output_text.done",response_id="a",text=zoom});
   s.Frame(()=>new {type="response.done",response=new {id="a",status="completed"}});
   s.Commit("B");s.Reply("B","TECH\nСледующий\nДругой ответ.");s.Run();
   Check(s.Answers.Count==(zoom==mic?2:3)&&s.Answers.Last()=="Следующий|Другой ответ."&&
    s.Removed==s.Mic+",A,B"&&s.Requests.Length==3&&s.StateText=="Слушаю Zoom",
    "a late Zoom response never duplicates a completed microphone answer or blocks later topics, same="+(zoom==mic));
   if(zoom==mic)Check(s.Drafts.Count==0&&s.Input(2).Split(new[]{"Ускоряет поиск."},StringSplitOptions.None).Length==2,
    "a matching draft stays hidden and the answer enters history only once");
  }
 }
 static void Queued(){
  var s=new Wire();var resume=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
  Task holding=null;Task<bool> queued=null;
  s.OnSend=(e,ct)=>(string)e["type"]=="session.update"?(Task)resume.Task:Task.FromResult(0);
  s.Commit("A");s.Reply("A","SKIP");
  s.Step(async ()=>{
   holding=s.Api.Configure(CancellationToken.None);
   using(var cancel=new CancellationTokenSource()){
    var cancelled=s.Repeat(s.Window,null,cancel.Token);
    cancel.Cancel();
    bool stopped=false;
    try{await cancelled;}catch(OperationCanceledException){stopped=true;}
    Check(stopped&&s.Window>0&&s.Repeats.Length==0,"a repeat cancelled in the writer queue sends nothing");
   }
   queued=s.Repeat(s.Window);
  });
  s.Start("B");
  s.Step(async ()=>{
   resume.SetResult(true);await holding;
   Check(!await queued&&s.Repeats.Length==0,"a different Zoom turn invalidates a repeat already waiting for the writer");
  });
  s.Run();
 }
 static void Previous(){
  const string prior="TECH\nПроцесс\nСодержит потоки.";
  foreach(bool auto in new[]{false,true}){
   foreach(string text in new[]{prior,"TECH\nПроцесс\nИмеет адресное пространство."}){
    var s=new Wire();
    s.Commit("prior");s.Reply("prior",prior);
    if(auto){s.Commit("miss");s.Reply("miss","SKIP");}
    s.Step(async ()=>{Check((!auto||s.Window!=0)&&await s.Repeat(auto?s.Window:0),"new microphone audio considered after a prior answer");});
    s.Added();
    s.Frame(()=>new {type="response.created",response=new {id="micAnswer",metadata=new {audio_item_id=s.Mic}}});
    s.Frame(()=>new {type="response.output_text.delta",response_id="micAnswer",delta=text.Substring(0,text.Length-2)});
    s.Frame(()=>new {type="response.output_text.done",response_id="micAnswer",text=text});
    s.Frame(()=>new {type="response.done",response=new {id="micAnswer",status="completed"}});
    s.Commit("later");s.Reply("later","SKIP");s.Run();
    bool duplicate=text==prior;
    Check(s.Answers.Count==(duplicate?1:2)&&s.Api.Answers==s.Answers.Count&&s.Drafts.Count==(duplicate?0:1)&&
     s.Input(s.Requests.Length-1).Split(new[]{"Содержит потоки."},StringSplitOptions.None).Length==2&&
     s.Removed.Contains(s.Mic),"repeat filters an exact prior pair, preserves new aspects and counts only visible answers, auto="+auto+" same="+duplicate);
   }
  }
 }
 static void Overlap(){
  var s=Fallback();
  s.Added();s.Speech("A");s.Speech("B");
  s.Reply(null,"TECH\nА\nПервый.");s.Reply("A","TECH\nА\nПервый.");s.Reply("B","TECH\nБ\nВторой.");s.Run();
  Check(s.Answers.Count==2&&s.Answers.Last()=="Б|Второй."&&s.Removed==s.Mic+",A,B",
   "a subsequent Zoom B queued during a microphone response cannot hide the identity of delayed A");
 }
 static void MicState(){
  var s=new Wire();
  s.Step(async ()=>{await s.Repeat();});
  s.Added();
  s.Inspect(()=>Check(s.StateText=="Обрабатываю","standalone F3 shows processing during generation"));
  s.Start("zoom");s.Reply(null,"SKIP");
  s.Inspect(()=>Check(s.StateText=="Слышу речь","finishing F3 respects ongoing Zoom speech"));
  s.Stop("zoom");s.Commit("zoom");s.Reply("zoom","SKIP");s.Run();
 }
 static void Earlier(){
  var s=Fallback(true);
  s.Added();s.Speech("A");s.Reply("P","SKIP");s.Reply("A","SKIP");s.Reply(null,"TECH\nА\nНовый ответ.");s.Run();
  Check(s.Requests.Length==3&&s.Refs(0)=="P"&&s.Refs(1)=="A"&&s.Refs(2)==s.Mic&&
   s.Answers.Single()=="А|Новый ответ."&&s.Removed=="P,A,"+s.Mic,
   "an earlier active P preserves delayed A before its acknowledged fallback");
 }
 static void ManualBeforeCommit(){
  const string first="TECH\nПроцесс\nСодержит потоки.";
  foreach(bool talking in new[]{false,true})
  foreach(string late in new[]{"TECH\nПроцесс\nИмеет адресное пространство.",first}){
   var s=new Wire();
   s.Start("A");if(!talking)s.Stop("A");
   s.Step(async ()=>{
    Check((s.Window==0)==talking&&await s.Repeat(),"F3 before commit leaves Auto closed during speech, talking="+talking);
   });
   s.Added();if(talking)s.Stop("A");
   s.Commit("A");s.Reply(null,first);s.Reply("A",late);
   s.Commit("B");s.Reply("B","SKIP");s.Run();
   bool same=first==late;
   Check(s.Answers.Count==(same?1:2)&&s.Api.Answers==s.Answers.Count&&s.Answers[0]=="Процесс|Содержит потоки."&&
    (same||s.Answers[1]=="Процесс|Имеет адресное пространство.")&&s.Removed==s.Mic+",A,B"&&
    s.Input(2).Split(new[]{"Содержит потоки."},StringSplitOptions.None).Length==2,
    "late Zoom after F3 suppresses only an identical answer and history entry, same="+same+" talking="+talking);
  }
 }
 internal static void Run(){
  EnglishPrompts();
  ZoomHum();HoldAcrossTopics();Manual();Timeout();Bounds();Pending();Stale();Cancel();LateAck();
  Local();DelayedVad();LateTech();DelayedFallback();StaleAtWrite();ReplayInLongSession();
  CommitCancellation();Settings();StandardSession();AudioPackets();FollowUpHistory();Prompts();AnswerModes();
  HistoryAnchor();NaturalReplies();AfterReading();BeforeAck();ConsecutiveMic();FragmentPriority();ResumeOrigin();
  DuringSpeech();Duplicate();Queued();
  Previous();Overlap();MicState();Earlier();ManualBeforeCommit();InterruptedFragment();
 }
}
