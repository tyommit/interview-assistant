using System;
using System.Threading;
using System.Threading.Tasks;
using Interview;
internal static class ResumeChecks {
 // Reconnect after a completed exchange. The audio only contains a pronoun.
 static async Task Verify(){
  using(var api=new Realtime())
  using(var stop=new CancellationTokenSource(40000)){
   var ready=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
   api.Trace=s=>Console.WriteLine(s);
   api.Text=(q,a,final)=>{if(final)ready.TrySetResult(q+" / "+a);};
   api.Completed=()=>ready.TrySetResult("");
   await api.Open("gpt-realtime-2.1",stop.Token,"[[\"Назначение трансформатора\",\"Трансформатор изменяет напряжение переменного тока при помощи электромагнитной индукции.\"]]");
   var read=api.ReadLoop(stop.Token);
   var write=Task.Run(()=>api.WriteLoop(stop.Token));
   try{
    var voice=Session.Voice("А почему он не работает на постоянном токе?");
    for(int k=0;k<voice.Length+66000;k+=1920){
     var b=new byte[1920];if(k<voice.Length)Buffer.BlockCopy(voice,k,b,0,Math.Min(b.Length,voice.Length-k));
     api.Gate.Feed(b);await Task.Delay(37,stop.Token);
    }
    var end=await Task.WhenAny(ready.Task,read,write,Task.Delay(12000,stop.Token));
    await end;
    if(end!=ready.Task)throw new Exception("no response after new connection");
    string text=ready.Task.Result;
    Console.WriteLine(text);
    if(text.IndexOf("трансформатор",StringComparison.OrdinalIgnoreCase)<0)throw new Exception("prior not understood");
    Console.WriteLine("OK technical follow-up after reconnect");
   }finally{stop.Cancel();api.Abort();try{Task.WaitAll(read,write);}catch(AggregateException){}}
  }
 }
 static int Main(){
  Console.OutputEncoding=System.Text.Encoding.UTF8;
  try{Verify().GetAwaiter().GetResult();return 0;}
  catch(Exception e){Console.WriteLine(e.GetType().Name+" "+e.Message);return 1;}
 }
}
