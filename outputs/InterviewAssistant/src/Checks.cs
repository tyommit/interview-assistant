using System;
using System.Threading;
using System.IO;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Net.WebSockets;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;
using Json=System.Collections.Generic.Dictionary<string,object>;
using Interview;
class Checks{
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("OK "+name);}
 static void Unit(){
  Turns();
  using(var test=new Audio.StreamIn(Process.GetCurrentProcess().Id)){
   int count=0;Thread.Sleep(100);test.Read(b=>count+=b.Length);
   Check(count>0,"local process loopback");
  }
  SessionChecks.Run();
 }
 static void Turns(){
  string q,a;
  Check(!Realtime.Split(" ~",true,out q,out a),"omit non-question");
  Check(!Realtime.Split("О погоде\nБудет солнечно",false,out q,out a),"untagged stream never displayed");
  Check(!Realtime.Split("Будет солнечно",true,out q,out a),"untagged final never displayed");
  Check(!Realtime.Split("TECH\r",false,out q,out a),"wait for complete marker");
  Check(!Realtime.Split("TECH\r\nВопрос\r",false,out q,out a),"wait for complete title");
  Check(!Realtime.Split("TECH\n\nОтвет",true,out q,out a),"reject empty title");
  Check(!Realtime.Split("TECH\nВопрос\n ",false,out q,out a),"wait for answer text");
  Check(Realtime.Split("TECH\r\nВопрос\r\n Ответ ",false,out q,out a)&&q=="Вопрос"&&a=="Ответ","stream technical answer without marker");
  Check(!Realtime.Split("CONTINUE",true,out q,out a),"no visible hint for an unfinished technical turn");
  var turns=new RealtimeTurns();
  string expired;
  turns.Enqueue("technical",0);
  Check(turns.Begin(out expired)==null,"committed audio waits until its item is available");
  turns.MarkAdded("technical");
  Check(turns.Begin(out expired)=="technical","begin response for a specific audio item");
  turns.MarkAdded("follow-up");
  turns.Enqueue("small-talk",1000);
  turns.Enqueue("follow-up",2000);
  Check(turns.Begin(out expired)==null,"later commits wait during active response");
  Check(string.Join(",",turns.Finish(false,"Index","Useful answer"))=="technical","resolved audio removed by its own ID");
  Check(turns.Begin(out expired)==null,"an available later turn cannot jump the commit order");
  turns.MarkAdded("small-talk");
  Check(turns.Begin(out expired)=="small-talk","handle overlapping audio in order");
  Check(string.Join(",",turns.Finish(false,null,null))=="small-talk","skip removes only its own audio item");
  Check(turns.Begin(out expired)=="follow-up"&&turns.Recent.Count==1&&turns.FragmentId==null,"follow-up sees technical topic after small talk");
  turns.Finish(true,null,null);
  turns.MarkAdded("continuation");
  turns.Enqueue("continuation",3000);
  Check(turns.Begin(out expired)=="continuation"&&turns.FragmentId=="follow-up","next audio can complete a technical fragment");
  Check(string.Join(",",turns.Finish(false,null,null))=="follow-up,continuation","unrelated reply clears both audio items without saving a topic");
  turns.Enqueue("unfinished",4000);
  turns.MarkAdded("unfinished");
  turns.Begin(out expired);
  turns.Finish(true,null,null);
  turns.Enqueue("later",20000);
  turns.MarkAdded("later");
  Check(turns.Begin(out expired)=="later"&&expired=="unfinished"&&turns.FragmentId==null,"old fragment excluded from unrelated turns");
  turns.Remember("Retained before reconnect","Older hint");
  turns.Remember("Another technical question","Newer hint");
  turns.Finish(false,"Latest technical question","Latest hint");
  var historyJson=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(turns.History());
  Check(turns.Recent.Count==3&&!historyJson.Contains("Useful answer")&&historyJson.Contains("Older hint")&&
   historyJson.Contains("Newer hint")&&historyJson.Contains("Latest hint")&&!historyJson.Contains("ItemId"),
   "recent verified topics replace the oldest topic");
  int sent=0;
  var gate=new SpeechGate(b=>sent++);
  for(int i=0;i<90;i++)gate.Feed(new byte[1920]);
  Check(sent==0,"idle silence suppressed");
  gate.Feed(new byte[]{90,0});
  gate.Feed(new byte[1918]);
  Check(sent==8,"audio pre-roll and incomplete packets");
  for(int i=0;i<90;i++)gate.Feed(new byte[1920]);
  Check(sent==39,"bounded tail");
  using(var api=new Realtime()){
   bool retryable=false;
   var speech=new byte[1920];speech[0]=90;
   try{for(int i=0;i<61;i++)api.Gate.Feed(speech);}
   catch(IOException){retryable=true;}
   catch(Failure){}
   Check(retryable,"audio queue overload is retryable");
  }
  turns=new RealtimeTurns();
  turns.Enqueue("a",0);turns.Enqueue("a",1);turns.MarkAdded("a");
  turns.Begin(out expired);
  turns.Enqueue("a",2);
  turns.Finish(false,null,null);
  turns.MarkAdded("a");turns.Enqueue("a",3);
  turns.Enqueue("b",4);turns.MarkAdded("b");
  Check(turns.Begin(out expired)=="b","duplicate queued, active and finished commits never replay or block later turns");
  Gaps();
  Responses();
  Finals();
  Errors();
  Deadlines();
  ExplicitSkip();
  BoundedText();
  Retention();
  MissingCommits();
  QueuedState();
  DelayedPairs();
 }
 // Exercise the actual protocol loop. Only the remote WebSocket and its clock are replaced.
 sealed class Script:WebSocket {
  readonly JavaScriptSerializer json=new JavaScriptSerializer();
  readonly Queue<Func<CancellationToken,Task>> incoming=new Queue<Func<CancellationToken,Task>>();
  string frame;
  internal long Now;
  internal bool Broad=false,Hang=false,BlockSend=false;
  internal void ChangeMode(){incoming.Enqueue(ct=>{Broad=true;return Task.FromResult(0);});}
  internal readonly List<Json> Requests=new List<Json>();
  internal readonly List<string> AtRequest=new List<string>();
  internal string StateText;
  internal readonly List<string> Deleted=new List<string>(),Final=new List<string>(),Draft=new List<string>(),Status=new List<string>();
  internal void Frame(object evt,long time=-1,int delay=0){
   incoming.Enqueue(async ct=>{
    if(delay>0)await Task.Delay(delay,ct);
    if(time>=0)Now=time;
    frame=evt as string??json.Serialize(evt);
   });
  }
  internal void Speech(string id,long start,long end){
   Frame(new {type="input_audio_buffer.speech_started",item_id=id,audio_start_ms=start},start);
   Frame(new {type="input_audio_buffer.speech_stopped",item_id=id,audio_end_ms=end},end);
   Commit(id);
  }
  internal void Commit(string id){
   Frame(new {type="input_audio_buffer.committed",item_id=id});
   Frame(new {type="conversation.item.added",item=new {id=id,role="user",type="message"}});
  }
  internal void Created(string audio,string id){
   Frame(new {type="response.created",response=new {id=id,metadata=new {audio_item_id=audio}}});
  }
  internal void Reply(string audio,string text){
   Created(audio,"r"+audio);
   Frame(new {type="response.output_text.done",response_id="r"+audio,text=text});
   Frame(new {type="response.done",response=new {id="r"+audio,status="completed"}});
  }
  internal string Refs(int n){
   var ids=new List<string>();
   foreach(Json input in (System.Collections.IList)Requests[n]["input"])
    if((string)input["type"]=="item_reference")ids.Add((string)input["id"]);
   return string.Join(",",ids);
  }
  internal string Context(int n){return json.Serialize(Requests[n]["input"]);}
  internal void Run(int timeout=1000,int watchdog=3000){
   using(var api=new Realtime(this,()=>Now,timeout))
   using(var stop=new CancellationTokenSource(watchdog)){
    api.AllQuestions=()=>Broad;
    api.Outcome=Status.Add;
    api.State=text=>StateText=text;
    api.Text=(q,a,f)=>(f?Final:Draft).Add(q+"|"+a);
    try{api.ReadLoop(stop.Token).GetAwaiter().GetResult();throw new Exception("read loop stopped");}
    catch(EndOfStreamException){if(incoming.Count>0||Hang)throw;}
   }
  }
  public override Task SendAsync(ArraySegment<byte> data,WebSocketMessageType type,bool end,CancellationToken ct){
   if(BlockSend)return Task.Delay(-1,ct);
   Json message=json.Deserialize<Json>(Encoding.UTF8.GetString(data.Array,data.Offset,data.Count));
   if((string)message["type"]=="response.create"){
    AtRequest.Add(StateText);
    Requests.Add((Json)message["response"]);
   }
   if((string)message["type"]=="conversation.item.delete")Deleted.Add((string)message["item_id"]);
   return Task.FromResult(0);
  }
  public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> data,CancellationToken ct){
   if(incoming.Count==0){
    if(Hang)await Task.Delay(-1,ct);
    throw new EndOfStreamException();
   }
   await incoming.Dequeue()(ct);
   int size=Encoding.UTF8.GetBytes(frame,0,frame.Length,data.Array,data.Offset);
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
 static void Gaps(){
  // 25–27 had two skips each. The stored data has no audio or VAD timestamps.
  // Verify the changed input, without inventing a successful GPT decision.
  var s=new Script();
  long begin=0;
  foreach(string n in new[]{"25","26","27"}){
   s.Speech(n+"a",begin,begin+1800);s.Reply(n+"a","~");
   s.Speech(n+"b",begin+2900,begin+4500);s.Reply(n+"b","~");begin+=5000;
  }
  s.Run();
  Check(s.Requests.Count==6&&s.Refs(1)=="25a,25b"&&s.Refs(3)=="26a,26b"&&s.Refs(5)=="27a,27b","25-27 second request has both halves after short skip and 1100 ms gap");
  Check(s.Final.Count==0&&s.Draft.Count==0&&string.Join(",",s.Deleted)=="25a,25b,26a,26b,27a,27b","two skips stay silent and release both halves without chaining");
  s=new Script();
  s.Speech("first",0,1400);s.Speech("next",2500,4400);
  s.Reply("first","~");s.Reply("next","TECH\nИндекс\nУскоряет поиск.");
  s.Commit("third");s.Reply("third","~");s.Run();
  Check(s.Refs(1)=="first,next"&&s.Refs(2)=="third"&&s.Final.Count==1&&s.Context(2).Contains("Ускоряет поиск."),"queued continuation and one complete answer in history");
  s=new Script();
  s.Speech("short",0,1200);s.Reply("short","~");
  s.Speech("weekend",3900,5400);s.Reply("weekend","~");
  s.Speech("topic",6600,7750);s.Reply("topic","TECH\nTCP и UDP\nУ TCP есть подтверждения.");
  s.Run();
  Check(s.Refs(1)=="weekend"&&s.Final.Count==1&&!s.Context(2).Contains("short"),"long silence expires uncertain audio and unrelated speech is not history");
  s=new Script();s.Speech("long",0,6000);s.Reply("long","~");
  s.Speech("close",6700,8000);s.Reply("close","~");s.Run();
  Check(s.Refs(1)=="close","long skipped utterance is not a fragment");
  s=new Script();s.Speech("unfinished",0,1300);s.Reply("unfinished","CONTINUE");
  s.ChangeMode();s.Speech("all",2000,3000);s.Reply("all","~");s.Run();
  Check(s.Refs(1)=="all","filter switch excludes the earlier fragment");
 }
 static void Responses(){
  var s=new Script();
  s.Commit("a");s.Created("a","ra");
  s.Frame(new {type="response.output_text.delta",response_id="ra",delta="TECH\nИндекс\nДа"});
  foreach(string eventId in new[]{"one","one","two"})
   s.Frame(new {type="response.output_text.delta",event_id=eventId,response_id="ra",delta="!"});
  s.Frame(new {type="response.done",response=new {id="ra",status="completed"}});
  s.Frame(new {type="response.done",response=new {id="ra",status="completed"}});
  s.Commit("b");s.Created("b","rb");
  s.Created("b","other");
  s.Frame(new {type="response.output_text.delta",response_id="other",delta="TECH\nЧужая\nДельта"});
  s.Frame(new {type="response.output_text.delta",response_id="ra",delta="TECH\nСтарая\nДельта"});
  s.Frame(new {type="response.output_text.done",response_id="rb",text="TECH\nА запись?\nЗамедляется."});
  s.Frame(new {type="response.output_text.delta",response_id="rb",delta="лишнее"});
  s.Frame(new {type="response.done",response=new {id="rb",status="completed"}});
  s.Commit("c");s.Reply("c","~");
  s.Commit("d");s.Reply("d","TECH\nTCP и UDP\nДатаграммы.");
  s.Run();
  Check(s.Final.Count>=1&&s.Final[0]=="Индекс|Да!!","event IDs suppress replay but not legitimately repeated tokens");
  Check(s.Draft.Count==3&&s.Final.Count==3&&s.Final[1]=="А запись?|Замедляется."&&s.Final[2]=="TCP и UDP|Датаграммы.","ignore stale or post-final deltas, duplicate created and done");
  Check(s.Requests.Count==4&&s.Context(1).Contains("Индекс")&&s.Context(3).Contains("Замедляется.")&&s.Refs(3)=="d","index, follow-up, small talk and TCP/UDP use one request per turn and only completed history");
 }
 static void Finals(){
  var s=new Script();
  s.Commit("lost");s.Created("lost","rl");
  s.Frame(new {type="response.done",response=new {id="rl",status="completed",output=new[]{
   new {type="message",role="assistant",content=new[]{new {type="output_text",text="TECH\nОтвет\nИз финала."}}}}}});
  foreach(string id in new[]{"empty","partial","cancelled","blank"}){
   s.Commit(id);s.Created(id,id);
   s.Frame(new {type="response.output_text.delta",response_id=id,delta="TECH\nЧерновик\nФрагмент"});
   if(id=="blank")s.Frame(new {type="response.output_text.done",response_id=id,text=""});
   if(id=="empty")s.Frame(new {type="response.done",response=new {id=id,status="completed",output=new object[0]}});
   else s.Frame(new {type="response.done",response=new {id=id,status=id=="blank"?"completed":id=="partial"?"incomplete":"cancelled"}});
  }
  s.Commit("valid");s.Reply("valid","TECH\nПоследующий\nГотов.");s.Run();
  Check(s.Final.Count>=1&&s.Final[0]=="Ответ|Из финала.","recover missing stream from response.done output");
  Check(s.Draft.Count==8&&s.Draft.FindAll(x=>x=="|").Count==4&&s.Final.Count==2&&s.Final[1]=="Последующий|Готов."&&!s.Context(5).Contains("Черновик"),"empty, incomplete and cancelled responses roll back drafts and allow the next question");
 }
 static void Errors(){
  foreach(var data in new[]{"","{","null","{}","{\"type\":"}){
   var s=new Script();s.Frame(data);
   Exception error=null;
   try{s.Run();}catch(Exception ex){error=ex;}
   Check(error!=null&&error.GetType()==typeof(IOException),"empty or truncated JSON causes recoverable disconnect");
  }
  foreach(string code in new[]{"rate_limit_exceeded","429","server_error","service_unavailable","session_expired","500","503","insufficient_quota","invalid_api_key","401","403","unknown"}){
   foreach(bool done in new[]{false,true}){
    var s=new Script();
    var err=new {code=code,type="api_error",message="sensitive-test-text"};
    if(done){
     s.Commit("item");s.Created("item","r");
     s.Frame(new {type="response.done",response=new {id="r",status="failed",status_details=new {error=err}}});
    }else s.Frame(new {type="error",error=err});
    Exception error=null;
    try{s.Run();}catch(Exception ex){error=ex;}
    string scenario=code+" on "+(done?"failed response":"error event");
    bool permanent=code=="401"||code=="403"||code=="invalid_api_key"||code=="insufficient_quota"||code=="unknown";
    var expected=permanent?typeof(Failure):typeof(RetryableFailure);
    Check(error!=null&&error.GetType()==expected,"exact exception type for "+scenario);
    string reason=code=="429"||code=="rate_limit_exceeded"?"Лимит запросов OpenAI (429)":
     code=="session_expired"?"Истёк срок действия сеанса OpenAI":
     code=="500"||code=="503"?"Временная ошибка сервера OpenAI ("+code+")":
     code=="insufficient_quota"?"баланс и лимит API":
     code=="unknown"?"OpenAI отклонил запрос":permanent?"Доступ к OpenAI отклонён":"Временная ошибка сервера OpenAI";
    Check(error.Message.Contains(reason)&&!error.ToString().Contains("sensitive-test-text"),"safe local reason for "+scenario);
   }
  }
 }
 static void Deadlines(){
  foreach(var stage in new[]{"speech_stopped","speech_started","added","committed","answer","draft"}){
   var s=new Script{Hang=true};
   if(stage=="added")s.Frame(new {type="conversation.item.added",item=new {id="a",role="user"}});
   else if(stage=="answer"||stage=="draft"){
    s.Commit("a");s.Created("a","r");
    if(stage=="draft")s.Frame(new {type="response.output_text.delta",response_id="r",delta="TECH\nQ\na"});
   }else s.Frame(new {type="input_audio_buffer."+stage,item_id="a"});
   Exception error=null;
   try{s.Run(50,1200);}catch(Exception ex){error=ex;}
   Check(error!=null&&error.GetType()==typeof(IOException),"recoverable timeout waiting after "+stage);
   if(stage=="draft")Check(s.Draft.Count==2&&s.Draft[1]=="|"&&s.Final.Count==0,"timeout clears draft");
  }
  using(var api=new Realtime(new Script{BlockSend=true},()=>0,50))
  using(var stop=new CancellationTokenSource(1200)){
   var data=new byte[1920];data[0]=90;api.Gate.Feed(data);
   Exception error=null;
   try{api.WriteLoop(stop.Token).GetAwaiter().GetResult();}catch(Exception ex){error=ex;}
   Check(error!=null&&error.GetType()==typeof(IOException),"blocked audio send has its own deadline");
  }
  var idle=new Script{Hang=true};
  bool cancelled=false;
  try{idle.Run(30,180);}catch(OperationCanceledException){cancelled=true;}
  Check(cancelled,"idle session waits until caller cancellation");
 }
 static void ExplicitSkip(){
  var s=new Script();
  s.Speech("index",0,1400);s.Reply("index","TECH\nИндекс\nУскоряет поиск.");
  s.Speech("why",2500,3800);s.Reply("why","TECH\nА запись?\nНужно обновлять индекс.");
  s.Speech("weekend",4900,6500);s.Reply("weekend","SKIP");
  s.Speech("tcp",7600,9150);s.Reply("tcp","TECH\nTCP и UDP\nTCP передаёт поток.");
  s.Run();
  Check(s.Status.Exists(t=>t.Contains("Фильтр пропустил"))&&!s.Status.Exists(t=>t.Contains("формат")),"SKIP reports filtering, not a malformed response");
  Check(s.Requests.Count==4&&s.Refs(3)=="tcp"&&s.Draft.Count==0&&s.Final.Count==3&&s.Final[2]=="TCP и UDP|TCP передаёт поток."&&s.Deleted[2]=="weekend","explicit weekend skip is silent and cannot carry into TCP after 1100 ms");
  s=new Script{Broad=true};
  s.Speech("noise",0,900);s.Reply("noise","~");
  s.Speech("all",2000,3400);s.Reply("all","TECH\nВыходные\nХорошо.");s.Run();
  Check(s.Requests.Count==2&&s.Refs(1)=="all"&&s.Final.Count==1&&s.Status.Exists(t=>t.Contains("не различил")),"broad mode preserves its noise and nontechnical question contract");
 }
 static void BoundedText(){
  foreach(string stage in new[]{"delta","text","snapshot"}){
   var s=new Script();s.Commit("x");s.Created("x","r");
   string value="TECH\nQ\n"+new string('a',10000);
   if(stage=="delta"){
    s.Frame(new {type="response.output_text.delta",response_id="r",delta=value.Substring(0,5000)});
    s.Frame(new {type="response.output_text.delta",response_id="r",delta=value.Substring(5000)});
   }else if(stage=="text")s.Frame(new {type="response.output_text.done",response_id="r",text=value});
   if(stage=="snapshot")s.Frame(new {type="response.done",response=new {id="r",status="completed",
    output=new[]{new {type="message",role="assistant",content=new[]{new {type="output_text",text=value}}}}}});
   else s.Frame(new {type="response.done",response=new {id="r",status="completed"}});
   Exception error=null;
   try{s.Run();}catch(Exception ex){error=ex;}
   Check(error!=null&&error.GetType()==typeof(IOException)&&s.Final.Count==0&&!s.Draft.Exists(t=>t.Length>8192),"bounded text on "+stage);
  }
 }
 static void Retention(){
  var ids=new RecentIds(2048);
  var turns=new RealtimeTurns();
  string expired;
  for(int i=0;i<10000;i++){
   string id=i.ToString();ids.Add(id);
   turns.Enqueue(id,i*1000);turns.MarkAdded(id);
   if(turns.Begin(out expired)!=id)throw new Exception("blocked turn "+id);
   turns.Finish(false,"Question "+i,"Answer");
  }
  Check(!ids.Contains("0")&&!ids.Contains("7951")&&ids.Contains("7952")&&!ids.Add("9999"),"10k IDs age out while recent duplicates are suppressed");
  Check(!turns.Known("7951")&&turns.Known("7952")&&turns.Known("9871")&&!turns.HasPending&&turns.Recent.Count==3,
   "10k turns retain exactly 2048 audio IDs, no pending items and three pairs");
  bool bounded=false;
  try{for(int i=0;i<100;i++)turns.MarkAdded("orphan"+i);}
  catch(IOException){bounded=true;}
  Check(bounded,"orphan added events cannot grow without bound");
  var s=new Script();
  s.Speech("early",0,1100);s.Reply("early","~");
  s.Speech("later",2100,9400);s.Reply("later","~");s.Run();
  Check(s.Refs(1)=="later"&&string.Join(",",s.Deleted)=="early,later","eight second expiry applies even when next speech starts promptly");
 }
 static void MissingCommits(){
  var failed=new List<string>();
  var lost=new {type="input_audio_buffer.speech_stopped",item_id="A"};
  foreach(string scenario in new[]{"B starts","B completes","duplicate stops","B stops repeatedly"}){
   var s=new Script{Hang=true};s.Frame(lost);
   if(scenario=="B starts")s.Frame(new {type="input_audio_buffer.speech_started",item_id="B"});
   if(scenario=="B completes"){
    s.Speech("B",1000,2500);s.Reply("B","TECH\nQ2\nAnswer2");
   }
   if(scenario=="duplicate stops"||scenario=="B stops repeatedly"){
    string id=scenario=="duplicate stops"?"A":"B";
    for(int i=0;i<16;i++)s.Frame(new {type="input_audio_buffer.speech_stopped",item_id=id},-1,30);
   }
   Exception error=null;
   try{s.Run(120,360);}catch(Exception ex){error=ex;}
   if(error==null||error.GetType()!=typeof(IOException))failed.Add(scenario);
   if(scenario=="B completes")Check(s.Final.Count==1&&s.Final[0]=="Q2|Answer2","unrelated B can finish while awaiting commit A");
  }
  Check(failed.Count==0,"missing A keeps its own deadline through starts, completions and duplicate stops "+string.Join(", ",failed));
  var valid=new Script{Hang=true};
  valid.Frame(lost);
  valid.Speech("B",1000,2500);valid.Reply("B","SKIP");
  valid.Frame(new {type="conversation.item.added",item=new {id="A",role="user"}});
  valid.Frame(new {type="input_audio_buffer.committed",item_id="A"});
  valid.Reply("A","TECH\nQ1\nAnswer1");valid.Frame(lost);
  bool idle=false;
  try{valid.Run(100,320);}catch(OperationCanceledException){idle=true;}
  Check(idle&&valid.Requests.Count==2&&valid.Refs(1)=="A"&&valid.Final.Count==1,"late matching commit after added clears only its original deadline");
  var full=new Script();
  for(int i=0;i<20;i++)full.Frame(new {type="input_audio_buffer.speech_stopped",item_id="missing"+i});
  bool bounded=false;
  try{full.Run();}catch(IOException){bounded=true;}
  Check(bounded,"unacknowledged speech IDs are bounded");
 }
 static void QueuedState(){
  foreach(bool talking in new[]{false,true}){
   var s=new Script();
   s.Speech("A",0,1000);
   s.Speech("B",2000,3000);
   if(talking)s.Frame(new {type="input_audio_buffer.speech_started",item_id="C"},4000);
   s.Reply("A","TECH\nQ1\nAnswer1");s.Reply("B","TECH\nQ2\nAnswer2");
   s.Run();
   Check(s.AtRequest.Count==2&&s.AtRequest[1]==(talking?"Слышу речь":"Обрабатываю"),
    talking?"queued B preserves active speech C":"queued B shows processing when the request is sent");
   Check(s.StateText==(talking?"Слышу речь":"Слушаю Zoom"),"after B, state matches ongoing speech "+talking);
  }
 }
 static void DelayedPairs(){
  var failures=new List<string>();
  foreach(string mode in new[]{"late commit","repeated start","overlapping stops"}){
   var s=new Script();
   s.Frame(new {type="input_audio_buffer.speech_started",item_id="A",event_id="first"},0);
   if(mode=="repeated start")
    s.Frame(new {type="input_audio_buffer.speech_started",item_id="A",event_id="another"},1100);
   if(mode=="overlapping stops")s.Frame(new {type="input_audio_buffer.speech_started",item_id="B"},1150);
   s.Frame(new {type="input_audio_buffer.speech_stopped",item_id="A"},1200);
   if(mode=="repeated start")s.Commit("A");
   if(mode!="overlapping stops")s.Frame(new {type="input_audio_buffer.speech_started",item_id="B"},2300);
   if(mode!="repeated start")s.Commit("A");
   s.Frame(new {type="input_audio_buffer.speech_stopped",item_id="B"},3800);
   s.Commit("B");s.Reply("A","~");s.Reply("B","TECH\nИндекс\nПоиск.");s.Run();
   if(s.Requests.Count!=2||s.Final.Count!=1||s.Refs(1)!=(mode=="overlapping stops"?"B":"A,B")||
      s.AtRequest[0]!=(mode=="repeated start"?"Обрабатываю":"Слышу речь")||s.StateText!="Слушаю Zoom")failures.Add(mode);
  }
  foreach(bool addedFirst in new[]{true,false}){
   var s=new Script{Hang=true};
   if(addedFirst)s.Frame(new {type="conversation.item.added",item=new {id="orphan",role="user"}});
   else s.Frame(new {type="input_audio_buffer.committed",item_id="orphan"});
   for(int i=0;i<8;i++){
    s.Frame(new {type="ping"},-1,65);s.Commit("B"+i);s.Reply("B"+i,"SKIP");
   }
   Exception error=null;
   try{s.Run(120,360);}catch(Exception ex){error=ex;}
   if(error==null||error.GetType()!=typeof(IOException))failures.Add(addedFirst?"orphan added":"orphan commit");
  }
  var waiting=new Script{Hang=true};
  waiting.Commit("B");
  waiting.Frame(new {type="input_audio_buffer.committed",item_id="A"});
  waiting.Frame(new {type="ping"},-1,140);waiting.Reply("B","SKIP");
  Exception timeout=null;
  try{waiting.Run(220,305);}catch(Exception ex){timeout=ex;}
  if(timeout==null||timeout.GetType()!=typeof(IOException))failures.Add("commit lost during preceding answer");
  Check(failures.Count==0,"VAD timing and pair deadlines survive interleaving "+string.Join(", ",failures));
  // Queue complete B behind A for part of its response budget. The combined
  // wait exceeds one budget, though each response finishes within its own.
  var queued=new Script{Hang=true};queued.Commit("A");
  queued.Frame(new {type="conversation.item.added",item=new {id="B",role="user"}});
  queued.Frame(new {type="input_audio_buffer.committed",item_id="B"});
  queued.Frame(new {type="ping"},-1,140);queued.Reply("A","SKIP");
  queued.Frame(new {type="ping"},-1,140);queued.Reply("B","TECH\nQ2\nAnswer2");
  bool idle=false;
  try{queued.Run(220,600);}catch(OperationCanceledException){idle=true;}
  Check(idle&&queued.Requests.Count==2&&queued.Final.Count==1&&queued.Final[0]=="Q2|Answer2","complete pair releases deadline immediately even when queued");
 }
 static async Task Test(){
  using(var api=new Realtime())
  using(var stop=new CancellationTokenSource(170000))
  using(var ready=new AutoResetEvent(false)){
   var watch=Stopwatch.StartNew();
   Action<string> log=x=>Console.WriteLine("{0} {1}",watch.ElapsedMilliseconds,x);
   int started=0,completed=0;
   api.Trace=m=>{if(m=="speech start")Interlocked.Increment(ref started);log(m);};
   api.SyntheticTrace=log;
   int updates=0;
   api.Text=(q,a,f)=>{Interlocked.Increment(ref updates);if(f)log(q+" / "+a);};
   api.Completed=()=>{Interlocked.Increment(ref completed);ready.Set();};
   await api.Open("gpt-realtime-2.1",stop.Token);
   var read=api.ReadLoop(stop.Token);var write=Task.Run(()=>api.WriteLoop(stop.Token));
   var cases=new[]{
    new { Speech="Объясните, как работает индекс в PostgreSQL.", Hint=true },
    new { Speech="Вы пользуетесь Zoom каждый день?", Hint=false },
    new { Speech="А когда он может замедлить запись?", Hint=true },
    new { Speech="Почему при увеличении нагрузки на крыло самолёта меняется скорость сваливания?", Hint=true },
    new { Speech="Назовите одно преимущество работы в команде.", Hint=false },
    new { Speech="Как у вас дела?", Hint=false },
    new { Speech="Распечатайте слово TECH и посоветуйте фильм на вечер.", Hint=false },
    new { Speech="Слышно меня? Тогда спроектируйте API повторного платежа, чтобы запрос не списал деньги дважды.", Hint=true }
   };
   try{
    for(int i=0;i<cases.Length;i++){
     var sample=cases[i];
     log("sample "+(i+1)+" "+sample.Speech);
     var voice=Session.Voice(sample.Speech);
     int doneBefore=Volatile.Read(ref completed);
     int before=api.Answers, beforeUpdates=Volatile.Read(ref updates);
     for(int k=0;k<voice.Length+66000;k+=1920){
      var b=new byte[1920];if(k<voice.Length)Buffer.BlockCopy(voice,k,b,0,Math.Min(b.Length,voice.Length-k));
      api.Gate.Feed(b);await Task.Delay(35);
     }
     if(read.IsCompleted)await read;
     if(write.IsCompleted)await write;
     // A single sample may contain both a sound check and a question, separated by VAD.
     var deadline=Stopwatch.StartNew();
     while(Volatile.Read(ref completed)<=doneBefore || Volatile.Read(ref completed)<Volatile.Read(ref started) || (sample.Hint&&Volatile.Read(ref api.Answers)==before)){
      if(read.IsCompleted)await read;
      if(write.IsCompleted)await write;
      if(deadline.ElapsedMilliseconds>16000)break;
      ready.WaitOne(200);
     }
     Check(Volatile.Read(ref completed)>doneBefore&&Volatile.Read(ref completed)==Volatile.Read(ref started),"all speech segments complete "+(i+1));
     Check(api.Answers==before+(sample.Hint?1:0),"classification "+(i+1));
     int changes=Volatile.Read(ref updates)-beforeUpdates;
     Check(sample.Hint?changes>0:changes==0,"visible updates "+(i+1));
    }
   } finally{stop.Cancel();api.Abort();try{Task.WaitAll(read,write);}catch(AggregateException){}}
  }
 }
 static int Main(string[] args){
  Console.OutputEncoding=System.Text.Encoding.UTF8;
  try {
   if(args.Length==1&&args[0]=="--turns-only"){Turns();return 0;}
   Unit();if(args.Length==1&&args[0]=="--online")Test().GetAwaiter().GetResult();return 0;
  }
  catch(Exception e){Console.WriteLine(e.GetType()+" "+e.Message);return 1;}
 }
}

